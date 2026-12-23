[CmdletBinding()]
param([Parameter(Mandatory)][string]$RunDirectory)

$ErrorActionPreference = 'Stop'
$directory = (Resolve-Path -LiteralPath $RunDirectory).Path
$result = Get-Content -LiteralPath (Join-Path $directory 'result.json') -Raw | ConvertFrom-Json
if (-not $result.Pass) { throw 'The paired runner did not pass.' }

$summaryPattern = '\bACCEPT run=' + [regex]::Escape($result.Run) +
    ' step=SUMMARY PASS series=(MP-mod-drift|MP-mixed-repair) passed=[1-9][0-9]* failed=0 skipped=0$'
if ($result.HostSummary -cnotmatch $summaryPattern) { throw 'Missing host scenario result.' }
$series = $Matches[1]
if ($result.ClientSummary -cnotmatch $summaryPattern -or $Matches[1] -cne $series) {
    throw 'The client must pass the same scenario.'
}
$mixed = $series -ceq 'MP-mixed-repair'
$repairCount = if ($mixed) { 1 } else { 2 }

function Read-Markers([string[]]$Lines, [string]$Pattern) {
    foreach ($line in $Lines) {
        $match = [regex]::Match($line, $Pattern)
        if ($match.Success) { $match }
    }
}

$hostLines = Get-Content -LiteralPath (Join-Path $directory 'Player.log') -Encoding UTF8
$clientLines = Get-Content -LiteralPath (Join-Path $directory 'client-Player.log') -Encoding UTF8
$observations = @{}
foreach ($peer in @('host', 'client')) {
    $lines = if ($peer -ceq 'host') { $hostLines } else { $clientLines }
    $summary = @(Read-Markers $lines $summaryPattern)
    if ($summary.Count -ne 1 -or $summary[0].Groups[1].Value -cne $series) {
        throw "${peer}: missing or duplicate matching run summary in the archived log."
    }
    $repairs = @(Read-Markers $lines '\bMOD_DRIFT repaired=(\d+) tick=(\d+) value=(\d+)$')
    $transfers = @(Read-Markers $lines '\bRESYNC_DATA_COMPLETED repair=(\d+) records=(\d+) requestedRecords=(\d+) transferredBytes=(\d+)$')
    $finalWord = if ($mixed) { 'mixed' } else { 'final' }
    $final = @(Read-Markers $lines "\bMOD_DRIFT $finalWord tick=(\d+) repairs=(\d+) value=(\d+)$")
    if ($repairs.Count -ne $repairCount -or $transfers.Count -ne $repairCount -or $final.Count -ne 1) {
        throw "${peer}: unexpected repair, transfer or continuation count."
    }
    $ticks = @(for ($i = 0; $i -lt $repairCount; $i++) {
        $repair = $repairs[$i].Groups
        $transfer = $transfers[$i].Groups
        if ([int]$repair[1].Value -ne ($i + 1) -or [int]$transfer[1].Value -ne ($i + 1) -or
            $repair[3].Value -cne '42' -or [int]$transfer[2].Value -le 0 -or
            $transfer[3].Value -cne '1' -or $transfer[4].Value -cne '4') {
            throw "${peer}: repair did not publish the host value with exactly one four-byte record."
        }
        [int]$repair[2].Value
    })
    if ([int]$final[0].Groups[1].Value -ne $ticks[-1] + 1050 -or
        [int]$final[0].Groups[2].Value -ne $repairCount -or $final[0].Groups[3].Value -cne '42') {
        throw "${peer}: repair did not have the expected stable continuation."
    }
    $observations[$peer] = $ticks
}
if (($observations.host -join ',') -cne ($observations.client -join ',')) {
    throw 'The peers repaired at different simulation ticks.'
}

$census = @(Read-Markers $hostLines '\bMOD_DRIFT census=(\d+)$')
$confirm = @(Read-Markers $hostLines '\bRESYNC_DRIFT_CONFIRMED tick=(\d+) trigger=True$')
if ($census.Count -ne $repairCount -or $confirm.Count -ne $repairCount) {
    throw 'Unexpected native census or managed drift confirmation count.'
}
for ($i = 0; $i -lt $repairCount; $i++) {
    $sample = [int]$confirm[$i].Groups[1].Value
    $repairTick = $observations.host[$i]
    if ($repairTick -le $sample -or $repairTick -ge $sample + 200) {
        throw 'Repair lies outside its drift confirmation window.'
    }
}

if ($mixed) {
    $applied = @(Read-Markers $clientLines '\bMAKE_DESYNC_APPLIED session=\d+ mode=vanilla tick=(\d+) ')
    $hostStart = @(Read-Markers $hostLines '\bMAKE_DESYNC_RESYNC_STARTED mode=observe tick=(\d+)$')
    $clientStart = @(Read-Markers $clientLines '\bMAKE_DESYNC_RESYNC_STARTED mode=vanilla tick=(\d+)$')
    $restored = @(Read-Markers $clientLines '\bMAKE_DESYNC_RESYNC_COMPLETED mode=vanilla tick=(\d+) .* restored=True$')
    if ([int]$census[0].Groups[1].Value -eq 0 -or $applied.Count -ne 1 -or
        [int]$applied[0].Groups[1].Value -ge [int]$confirm[0].Groups[1].Value -or
        $hostStart.Count -ne 1 -or $clientStart.Count -ne 1 -or $restored.Count -ne 1 -or
        @($hostStart + $clientStart + $restored | Where-Object {
            [int]$_.Groups[1].Value -ne $observations.host[0]
        }).Count) {
        throw 'Missing single native repair and restoration while managed drift was pending.'
    }
} else {
    $persist = @(Read-Markers $hostLines '\bRESYNC_DRIFT_PERSISTS tick=(\d+) automatic retry suppressed$')
    $renewed = @(Read-Markers $clientLines '\bMOD_DRIFT stage=2 tick=(\d+) value=44$')
    $clean = @(Read-Markers $clientLines '\bMOD_DRIFT stage=3 tick=(\d+) value=42$')
    $new = @(Read-Markers $clientLines '\bMOD_DRIFT stage=4 tick=(\d+) value=45$')
    if (@($census | Where-Object { $_.Groups[1].Value -cne '0' }).Count -or
        $persist.Count -ne 1 -or $renewed.Count -ne 1 -or $clean.Count -ne 1 -or $new.Count -ne 1 -or
        [int]$renewed[0].Groups[1].Value -ne $observations.host[0] + 1 -or
        [int]$persist[0].Groups[1].Value -le [int]$renewed[0].Groups[1].Value -or
        [int]$clean[0].Groups[1].Value -le [int]$persist[0].Groups[1].Value -or
        [int]$new[0].Groups[1].Value -lt [int]$clean[0].Groups[1].Value + 400 -or
        [int]$new[0].Groups[1].Value -ge [int]$confirm[1].Groups[1].Value) {
        throw 'Missing retry suppression and a later repair after convergence.'
    }
}

Write-Output "PASS $series run=$($result.Run) repairTicks=$($observations.host -join ',') bytesPerRepair=4"
