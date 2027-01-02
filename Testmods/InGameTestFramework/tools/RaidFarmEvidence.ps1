function Assert-RaidFarmPairEvidence([string[]]$HostLines, [string[]]$ClientLines, [string[]]$Arguments) {
    $ai, $x, $y, $attacker = $Arguments
    $site = [regex]::Escape("ai=$ai tile=$x,$y")
    $kind = [regex]::Escape($attacker)
    $slot = if ($attacker -eq 'tunneler') { '184' } else { '18[0-5]' }
    $pattern = "RAID_FARM_HIT attacker=$kind tick=\d+ $site" +
        ' building=\d+/\d+ group=\d+/\d+ slot=' + $slot + ' hp=(\d+)->(-?\d+)\s*$'
    $hits = @(foreach ($side in 'host','client') {
        $lines = if ($side -eq 'host') { $HostLines } else { $ClientLines }
        $found = @($lines | Select-String -Pattern $pattern)
        if ($found.Count -ne 1 -or [int]$found[0].Matches[0].Groups[1].Value -le [int]$found[0].Matches[0].Groups[2].Value) {
            throw "Expected one confirmed $attacker raid hit at ($x,$y) on $side."
        }
        $found[0].Matches[0].Value.Trim()
    })
    if ($hits[0] -cne $hits[1]) { throw 'Raid farm damage differs between peers.' }
    $hits[0]
}

function Assert-RaidReplacement([string[]]$HostLines, [string[]]$ClientLines, [string]$Hit) {
    $hitMatch = [regex]::Match($Hit, 'tick=(\d+) .* building=(\d+/\d+) group=(\d+/\d+) slot=(\d+) ')
    if (!$hitMatch.Success) { throw 'No paired raid farm hit for replacement.' }
    $pattern = 'RAID_REPLACED tick=(\d+) group=(\d+/\d+) slot=(\d+) blocked=(\d+/\d+) open=(\d+/\d+)\s*$'
    $records = @(foreach ($side in 'host','client') {
        $lines = if ($side -eq 'host') { $HostLines } else { $ClientLines }
        $events = @($lines | Select-String -Pattern $pattern)
        if ($events.Count -ne 1) { throw "Expected one confirmed replacement on $side." }
        $eventMatch = $events[0].Matches[0]
        $g = $eventMatch.Groups
        if ([int]$g[1].Value -ge [int]$hitMatch.Groups[1].Value -or
            $g[2].Value -ne $hitMatch.Groups[3].Value -or $g[3].Value -ne $hitMatch.Groups[4].Value -or
            $g[4].Value -eq $g[5].Value -or $g[5].Value -ne $hitMatch.Groups[2].Value) {
            throw "Raid replacement does not match subsequent hit on $side."
        }
        $eventMatch.Value.Trim()
    })
    if ($records[0] -cne $records[1]) { throw 'Different raid replacements on host and client.' }
    $records[0]
}
