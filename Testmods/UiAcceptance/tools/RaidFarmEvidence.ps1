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
