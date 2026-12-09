param(
    [Parameter(Mandatory)]
    [ValidateSet('Guild','NoGuild','HostControl','HostDisabled','PeerControl','PeerMissing')]
    [string]$Case
)
$ErrorActionPreference = 'Stop'
$guild = $Case -ne 'NoGuild'
$lord = if ($guild) { 'RaidTunnelersGuild' } else { 'RaidTunnelersNoGuild' }
$variant = if ($guild) { 'guild' } else { 'no-guild' }
$hostEnabled = $Case -in @('Guild','NoGuild','HostControl')
$contribution = switch ($Case) { PeerControl { 'both' } PeerMissing { 'host-only' } }
$outcome = switch ($Case) {
    NoGuild { 'fallback' }
    HostDisabled { 'outside-raid' }
    PeerMissing { 'outside-raid' }
    default { 'raid-tunneler' }
}
$settings = 'BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings'
function Step([string]$Id,[string]$Action,[string[]]$Arguments=@(),[int]$Timeout=30000,[switch]$AllowErrors) {
    [ordered]@{ id=$Id; do=$Action; args=$Arguments; timeoutMs=$Timeout; stopOnFail=$true; allowErrors=[bool]$AllowErrors }
}
$common = @(
    Step 'menu' 'WaitMainMenu' @() 180000 -AllowErrors
    Step 'api' 'ExpectPlugin' @('APIShared_Serp','0.87.4')
    Step 'bugfixes' 'ExpectPlugin' @('BugfixesAndQoL_Serp','1.0.257')
    Step 'observe' 'Observe.Arm' @('25','3')
)
if ($contribution) { $common += Step 'contribution' 'Raid.Contribution' @($contribution) }

$hostSteps = @(
    Step 'enable-mod' 'SetModSetting' @($settings,'EnableMod','true')
    Step 'raid-option' 'SetModSetting' @($settings,'EnableAiRaidTunnelers',([string]$hostEnabled))
    Step 'retarget-off' 'SetModSetting' @($settings,'EnableAiRaidRetargetFix','false')
    Step 'host' 'Mp.Host' @('DoHostDefault','private') 70000
    Step 'map' 'Lobby.SelectMap' @('4spielerkarte.map')
    Step 'members' 'Mp.WaitMembers' @('2') 300000
    Step 'lord' 'Lobby.AddCustomAi' @($lord)
    Step 'teams' 'Lobby.AllyHumans'
    Step 'positions' 'Lobby.StartPositions' @('0','1','2')

    Step 'prebuild' 'Lobby.Prebuild' @('mp')
    Step 'ready' 'Mp.Ready' @('after-peers') 180000 -AllowErrors
    Step 'play' 'Lobby.Play' @() 240000
)
$clientSteps = @(
    Step 'join' 'Mp.Follow' @('lobby') 300000
    Step 'setup-complete' 'Paired.WaitCheckpoint' @('raid-setup-complete') 180000
    Step 'ready' 'Mp.Ready' @() 180000 -AllowErrors
    Step 'play' 'Mp.Follow' @('mission') 240000
)
$expectedAdmission = if ($Case -in @('HostDisabled','PeerMissing')) { 'off' } else { 'on' }
$world = @(
    Step 'real-mp' 'Mp.ExpectRealMultiplayer'
    Step 'mission' 'Observe.Mission'
    Step 'simulation' 'WaitTicks' @('25') 50000
)
$worldChecks = @(
    Step 'raid-value' 'WaitModSetting' @($settings,'EnableAiRaidTunnelers',([string]$hostEnabled))
    Step 'admission' 'Raid.Admission' @('3',$expectedAdmission)
    Step 'world' 'Raid.World' @('3',$variant) 30000
)
$watch = if ($contribution -or $Case -eq 'HostControl') {
    @(Step 'recruit-late' 'WaitTicks' @('250') 60000)
} else { @(
    Step 'recruit' 'Raid.ExpectRecruit' @('3',$outcome) 240000
    Step 'sample-window' 'WaitTicks' @('3000') 240000
    Step 'recruit-late' 'Raid.ExpectRecruit' @('3',$outcome) 60000
)
}
$hostEnd = @(
    Step 'client-evidence' 'Paired.WaitCheckpoint' @('client-raid-observed') 300000
    Step 'leave' 'QuitToMenu' @() 50000
)
$clientEnd = @(
    Step 'host-left' 'Paired.WaitCheckpoint' @('host-left') 300000
    Step 'leave' 'QuitToMenu' @() 50000
)
$testRoot = Split-Path -Parent $PSScriptRoot
$scenarioRoot = Join-Path $testRoot ('obj/RaidAutoScenarios/' + $Case)
$null = [IO.Directory]::CreateDirectory($scenarioRoot)
$utf8 = [Text.UTF8Encoding]::new($false)
foreach ($role in 'host','client') {
    if ($role -eq 'host') {
        $steps = $common + $hostSteps + $world + @(Step 'peer-simulation' 'Paired.WaitCheckpoint' @('client-raid-simulation') 50000) + $worldChecks + @(Step 'build' 'Raid.BuildTarget' @('3') 60000) + $watch + $hostEnd
        $relay = @(
            @{ from='client'; step='simulation'; checkpoint='client-raid-simulation' }
            @{ from='client'; step='recruit-late'; checkpoint='client-raid-observed' }
        )
    } else {
        $steps = $common + $clientSteps + $world + @(Step 'peer-simulation' 'Paired.WaitCheckpoint' @('host-raid-simulation') 50000) + $worldChecks + $watch + $clientEnd
        $relay = @(
            @{ from='host'; step='prebuild'; checkpoint='raid-setup-complete' }
            @{ from='host'; step='simulation'; checkpoint='host-raid-simulation' }
            @{ from='host'; step='leave'; checkpoint='host-left' }
        )
    }
    $scenario = [ordered]@{ enabled=$true; quitWhenDone=$true; series="MP-raid-$Case"; role=$role; relay=$relay; steps=$steps }
    $path = Join-Path $scenarioRoot "$role.json"
    $json = $scenario | ConvertTo-Json -Depth 10
    [IO.File]::WriteAllText($path, ($json -replace '\r?\n', [Environment]::NewLine) + [Environment]::NewLine, $utf8)
}
[pscustomobject]@{ HostScenario=(Join-Path $scenarioRoot 'host.json'); ClientScenario=(Join-Path $scenarioRoot 'client.json'); RaidLordFixture=$lord }
