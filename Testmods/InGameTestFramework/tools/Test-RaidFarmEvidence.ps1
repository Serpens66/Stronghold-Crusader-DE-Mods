$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'RaidFarmEvidence.ps1')

$replacement = 'RAID_REPLACED tick=100 group=4/55 slot=180 blocked=21/321 open=20/320'
$hit = 'RAID_FARM_HIT attacker=knight tick=200 ai=3 tile=390,367 building=20/320 group=4/55 slot=180 hp=100->30'
$pair = Assert-RaidFarmPairEvidence @($hit) @($hit) @('3','390','367','knight')
if ((Assert-RaidReplacement @($replacement) @($replacement) $pair) -cne $replacement) {
    throw 'Matching evidence rejected.'
}

function Expect-Rejection([string[]]$HostRecords, [string[]]$ClientRecords, [string]$Damage) {
    try { $null = Assert-RaidReplacement $HostRecords $ClientRecords $Damage }
    catch { return }
    throw "Invalid evidence accepted: $HostRecords / $ClientRecords / $Damage"
}
Expect-Rejection @() @($replacement) $hit
Expect-Rejection @($replacement) @($replacement, $replacement) $hit
Expect-Rejection @($replacement) @($replacement.Replace('tick=100','tick=101')) $hit
Expect-Rejection @($replacement) @($replacement.Replace('21/321','21/322')) $hit
$same = $replacement.Replace('21/321','20/320')
Expect-Rejection @($same) @($same) $hit
foreach ($invalid in @($hit.Replace('4/55','4/56'), $hit.Replace('20/320','20/400'),
    $hit.Replace('180','181'), $hit.Replace('tick=200','tick=100'), $hit.Replace('tick=200','tick=90'))) {
    Expect-Rejection @($replacement) @($replacement) $invalid
}
Write-Output 'PASS: paired raid replacement and ten contradictory or missing observations.'
