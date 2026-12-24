# Host side of the on-demand client start watcher (ClientStart\Watch-ClientStartRequests.ps1).
# The user starts the watcher on the client before paired tests; these helpers only exchange
# files in <client game share>\_Automation and never change anything else on the client.

function Get-ClientStartFolder([string]$ClientRoot) { Join-Path $ClientRoot '_Automation' }

function Install-ClientStartWatcher([string]$ClientRoot) {
    $source = Join-Path $PSScriptRoot 'ClientStart'
    $target = Get-ClientStartFolder $ClientRoot
    [void][IO.Directory]::CreateDirectory($target)
    foreach ($name in 'GameProcessHandles.cs', 'Watch-ClientStartRequests.ps1', 'Start-ClientStartWatcher.bat') {
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination (Join-Path $target $name) -Force
    }
    $target
}

function Test-ClientStartWatcher([string]$ClientRoot, [int]$MaximumAgeSeconds = 20, [switch]$RequireSteamStatus) {
    $alive = Join-Path (Get-ClientStartFolder $ClientRoot) 'watcher.alive'
    try {
        $stamp = [DateTime]::Parse([IO.File]::ReadAllText($alive, [Text.Encoding]::UTF8).Trim(), [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)
        if (([DateTime]::UtcNow - $stamp.ToUniversalTime()).TotalSeconds -gt $MaximumAgeSeconds) { return $false }
        if (-not $RequireSteamStatus) { return $true }
        # The two files are replaced in sequence, so allow a brief mismatch at a heartbeat boundary.
        for ($i = 0; $i -lt 3; $i++) {
            if ((Get-ClientSteamGameState $ClientRoot).Fresh) { return $true }
            Start-Sleep -Milliseconds 100
        }
        return $false
    } catch { return $false }
}

function Get-ClientSteamGameState([string]$ClientRoot) {
    $folder = Get-ClientStartFolder $ClientRoot
    $stamp = [DateTime]::MinValue
    try {
        $heartbeat = [IO.File]::ReadAllText((Join-Path $folder 'watcher.alive'), [Text.Encoding]::UTF8).Trim()
        $raw = [IO.File]::ReadAllText((Join-Path $folder 'watcher.steam-state'), [Text.Encoding]::UTF8).Trim()
        $state = [regex]::Match($raw, '^v2 (\S+) (Stopped|Running|Unknown)$')
        if (-not $state.Success) { return [pscustomobject]@{ State = 'Unsupported'; Stamp = $stamp; Fresh = $false } }
        $sample = $state.Groups[1].Value
        if ($sample -ceq $heartbeat -and [DateTime]::TryParseExact($sample, 'o', [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind, [ref]$stamp) -and $stamp.Kind -eq [DateTimeKind]::Utc -and
            [Math]::Abs(([DateTime]::UtcNow - $stamp).TotalSeconds) -le 20) {
            return [pscustomobject]@{ State = $state.Groups[2].Value; Stamp = $stamp; Fresh = $true }
        }
    } catch [IO.FileNotFoundException] {
        if (Test-ClientStartWatcher $ClientRoot) { return [pscustomobject]@{ State = 'Unsupported'; Stamp = $stamp; Fresh = $false } }
    } catch { }
    [pscustomobject]@{ State = 'Unknown'; Stamp = $stamp; Fresh = $false }
}

function Invoke-ClientGameRequest([string]$ClientRoot, [string]$Label, [string]$Command, [int]$TimeoutSeconds,
    [string]$RequestText = $Label) {
    if ($Label -notmatch '^[A-Za-z0-9-]{1,64}$') { throw 'Client request labels use 1-64 letters, digits or hyphens.' }
    if (-not (Test-ClientStartWatcher $ClientRoot)) {
        return 'watcher not running on the client'
    }
    $folder = Get-ClientStartFolder $ClientRoot
    $request = Join-Path $folder ($Command + '.request')
    $result = Join-Path $folder ($Command + '.result')
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    Remove-Item -LiteralPath $result -Force -ErrorAction SilentlyContinue
    $temporary = $request + '.tmp'
    [IO.File]::WriteAllText($temporary, $RequestText, $utf8)
    Move-Item -LiteralPath $temporary -Destination $request -Force
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        try {
            $line = [IO.File]::ReadAllText($result, $utf8).Trim()
            if ($line.StartsWith($Label + ' ', [StringComparison]::Ordinal)) {
                return $line.Substring($Label.Length + 1)
            }
        } catch { }
        Start-Sleep -Milliseconds 500
    }
    Remove-Item -LiteralPath $request -Force -ErrorAction SilentlyContinue
    'no watcher answer within ' + $TimeoutSeconds + ' s'
}

# STARTED confirms submission to Steam. The watcher identifies the game process separately.
function Request-ClientGameStart([string]$ClientRoot, [string]$Label, [int]$TimeoutSeconds = 15, [int]$SteamTimeoutSeconds = 75) {
    $wait = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (-not (Test-ClientStartWatcher $ClientRoot)) {
            return [pscustomobject]@{ Started = $false; Detail = 'watcher not running on the client' }
        }
        $steam = Get-ClientSteamGameState $ClientRoot
        if ($steam.State -ceq 'Unsupported') {
            return [pscustomobject]@{ Started = $false; Detail = 'client watcher must be restarted with the updated script (missing or unsupported Steam state protocol)' }
        }
        if ($steam.State -ceq 'Stopped') {
            # Use the client clock sample so the request expires there within the host's reply budget.
            $expires = $steam.Stamp.AddSeconds($TimeoutSeconds - 1).ToString('o', [Globalization.CultureInfo]::InvariantCulture)
            $detail = Invoke-ClientGameRequest $ClientRoot $Label 'start' $TimeoutSeconds "v1 $Label $expires"
            return [pscustomobject]@{ Started = $detail -ceq 'STARTED'; Detail = $detail }
        }
        if ($wait.Elapsed.TotalSeconds -ge $SteamTimeoutSeconds) { break }
        Start-Sleep -Milliseconds 500
    } while ($true)
    [pscustomobject]@{ Started = $false; Detail = "Steam did not confirm the client app stopped within $SteamTimeoutSeconds s (last state: $($steam.State))" }
}

# Paired runners use the default run-scoped stop. An operator can explicitly
# request a close of the installed game regardless of its start path or run.
function Request-ClientGameStop([string]$ClientRoot, [string]$Label, [int]$TimeoutSeconds = 75, [switch]$AnyInstance) {
    $command = if ($AnyInstance) { 'close' } else { 'stop' }
    $detail = Invoke-ClientGameRequest $ClientRoot $Label $command $TimeoutSeconds
    [pscustomobject]@{ Stopped = $detail -cin @('CLOSED', 'TERMINATED', 'ALREADY-EXITED'); Detail = $detail }
}
