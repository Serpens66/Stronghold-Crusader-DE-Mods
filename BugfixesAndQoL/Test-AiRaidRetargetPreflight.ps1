$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$workspace = (Resolve-Path -LiteralPath (Join-Path $project '..')).Path
$runtime = [IO.File]::ReadAllText((Join-Path $project 'src\AI\Raid\AiRaidRetargetFixRuntime.cs'))
$viewModel = [IO.File]::ReadAllText((Join-Path $project 'src\Settings\BugfixesAndQoLViewModel.cs'))
$owner = [IO.File]::ReadAllText((Join-Path $project 'src\Core\Bootstrap\BugfixesAndQoLRuntime.cs'))
# Source guards supplement the isolated consumer tests. APIShared owns the native search contract.
if ($runtime -notmatch 'MeleeAttackPointEvents\.TryRegister' -or
    $runtime -match 'RaidSearchObserver|OnTribeIssueOrderWithTarget|GetPathfindingContextView') {
    throw 'Raid correction must consume the shared effective-order observation.'
}
if ($runtime -match 'OnUnitMoveHere|OnBuildingDamage|OnBuildingDelete|RAID_DIAG_|RAID_DIAG_CONTROL_ATTACK|\b(?:OnDestroy|OnDisable|OnApplicationQuit|Update|LateUpdate|FixedUpdate|StartCoroutine)\s*\(') { throw 'Diagnostic spam or lifecycle callback in raid runtime.' }
if ($runtime -notmatch 'APIShared.Simulation.SimulationTickEvents.TryRegister' -or
    $owner -notmatch 'static AiRaidRetargetFixRuntime processAiRaidRetargetFixRuntime' -or
    $owner -notmatch 'settings.EnableMod && settings.EnableAiRaidRetargetFix' -or
    $runtime -notmatch 'if \(wasActive != active\) ClearObservations\(\)' -or
    $runtime -notmatch 'activation.SessionAllowed = !session.IsEditor && \(!session.Mode.IsRealMultiplayer \|\| multiplayerAgreed\);' -or
    $runtime -match 'IsHost|session.IsReplay;') { throw 'Persistent publisher / all-peer logical activation changed.' }
if (!$viewModel.Contains('private bool enableAiRaidRetargetFix = true;') -or
    !$viewModel.Contains('[SyncHostOnly]' + [Environment]::NewLine + '        public bool EnableAiRaidRetargetFix') -or
    !$viewModel.Contains('EnableAiRaidRetargetFix = true;')) { throw 'Host default or reset changed.' }
$retryBegin=$runtime.IndexOf('private void ProcessRaidRetries()')
$retryEnd=$runtime.IndexOf('private static bool IsLiveBuildingIdentity',$retryBegin)
$retry=$runtime.Substring($retryBegin,$retryEnd-$retryBegin)
if ($retry -notmatch '(?s)if \(!commandIssued \|\| fallbackResult == MeleeAttackPointResult.Unknown\).*?finished = true;.*?break;' -or
    $retry.IndexOf('if (finished) continue;') -gt $retry.IndexOf('TargetBuildingIdOffset) = 0;') -or
    $retry -notmatch 'issued < MaximumRetryCommandsPerTick' -or
    $runtime -notmatch 'count < 1 \|\| count > NativeRaidCandidateCapacity' -or
    $runtime -notmatch 'nativeTargetPlayerMismatch' -or
    $runtime -notmatch 'extenderNativeCandidateAddressMismatch' -or
    $runtime -notmatch 'TribeGlobalId == other.TribeGlobalId' -or
    $runtime -notmatch 'private const int RaidGroupCount = 6;') { throw 'Bounded replacement / role identity safety changed.' }
if ($runtime -notmatch 'observation.SessionId != sessionId' -or
    $runtime -notmatch 'raidGlobalId != observation.TribeGlobalId' -or
    $retry -notmatch 'if \(retryEpoch != observationEpoch\) return;') {
    throw 'Raid consumer must retain session and group identity across callbacks.'
}
$manifest=[IO.File]::ReadAllText((Join-Path $project 'info.json')) | ConvertFrom-Json
$pluginVersionSource=[IO.File]::ReadAllText((Join-Path $project 'src\BugfixesAndQoLPlugin.cs'))
$expectedVersion=[regex]::Match($pluginVersionSource,'PluginVersion\s*=\s*"([^"]+)"').Groups[1].Value
if(!$expectedVersion -or $manifest.Version -cne $expectedVersion) { throw 'Manifest version mismatch' }
$version = [version]$expectedVersion
$assemblyVersion = '{0}.{1}.{2}.{3}' -f $version.Major, $version.Minor, [Math]::Max(0,$version.Build), [Math]::Max(0,$version.Revision)
$assemblyInfo = [IO.File]::ReadAllText((Join-Path $project 'src\Properties\AssemblyInfo.cs'))
$versionReference = [regex]::Escape('BugfixesAndQoL.BugfixesAndQoLPlugin.PluginVersion')
foreach ($attribute in @('AssemblyVersion','AssemblyFileVersion','AssemblyInformationalVersion')) {
 $matches = [regex]::Matches($assemblyInfo, '\[assembly:\s*' + $attribute + '\s*\(\s*([^\r\n)]+)\s*\)\]')
 $required = if ($attribute -eq 'AssemblyInformationalVersion') { $versionReference } else { $versionReference + '\s*\+\s*"\.0"' }
 if ($matches.Count -ne 1 -or $matches[0].Groups[1].Value.Trim() -cnotmatch ('^' + $required + '$')) {
     throw "Active $attribute must use the shared plugin version."
 }
}
[xml]$projectXml = [IO.File]::ReadAllText((Join-Path $project 'BugfixesAndQoL.csproj'))
foreach ($name in @('AssemblyVersion','FileVersion')) {
 $values = @($projectXml.SelectNodes('//*[local-name()="PropertyGroup"]/*[local-name()="' + $name + '"]'))
 if ($values.Count -ne 1 -or $values[0].InnerText -cne $assemblyVersion) { throw "Active project $name mismatch" }
}
$files=@(Get-ChildItem -LiteralPath $project -File -Recurse | Where-Object {
 $_.FullName -notmatch '\\(?:obj|bin|BepInEx)\\' -and $_.Extension -in '.cs','.csproj','.ps1','.bat','.json','.xaml','.txt','.md','.config'
})
foreach($file in $files) {
 $text=[IO.File]::ReadAllText($file.FullName)
 if($text -match '(?<!\r)\n|\r(?!\n)') { throw "Non-CRLF: $($file.FullName)" }
}
Write-Host 'PASS: AI raid host setting, lifecycle, shared observation, bounded retry, versions and CRLF.'
