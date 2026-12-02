[CmdletBinding()]
param([string]$GameDir = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition')

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $workspace 'Shared/Tools/Paths/WorkPaths.ps1')
. (Join-Path $workspace 'Shared/Tools/ApiSharedRepository/RepositoryProcess.Common.ps1')
if (Get-Process -Name 'Stronghold Crusader Definitive Edition' -ErrorAction SilentlyContinue) {
    throw 'The game is already running.'
}
$package = Join-Path $PSScriptRoot 'BepInEx/plugins/WallDiagnose_Serp'
if (-not (Test-Path -LiteralPath (Join-Path $package 'WallDiagnose.dll'))) {
    throw 'Build WallDiagnose.csproj first.'
}
$profile = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'AppData/LocalLow/Firefly Studios/Stronghold Crusader Definitive Edition'
$map = Join-Path $profile 'Maps/4spielerkarte.map'
if ((Get-ApiRepositoryHash $map) -cne '17e118c1e809f599c824bab2eeddccfe08f0574c13e5fd1731ca671809b3e9b3') {
    throw 'The installed 4spielerkarte.map differs from the acceptance fixture.'
}
$staging = New-ShortWorkDirectory -Root $workspace -Kind t -Name 'wall-diagnose' -Identity 'WallDiagnose plugin layout' -Transient
$evidence = New-ShortWorkDirectory -Root $workspace -Kind a -Name 'wall-diagnose' -Identity 'WallDiagnose Slot 1 castle series'
$previousLaunchId = [Environment]::GetEnvironmentVariable('SCDEModManagerLaunchId', 'Process')
try {
    $layout = Join-Path $staging 'plugins'
    [void][IO.Directory]::CreateDirectory($layout)
    foreach ($name in @('000shcdese', 'APIShared_Serp')) {
        Copy-Item -LiteralPath (Join-Path $GameDir "BepInEx/plugins/$name") -Destination $staging -Recurse
    }
    Move-Item -LiteralPath (Join-Path $staging '000shcdese') -Destination $layout
    $patcher = Join-Path $staging 'APIShared.DependencyBootstrap.dll'
    Copy-Item -LiteralPath (Join-Path $GameDir 'BepInEx/patchers/APIShared.DependencyBootstrap.dll') -Destination $patcher
    $options = @{
        GameDir = $GameDir
        ModGuid = 'WallDiagnose_Serp'
        ModPackage = $package
        ApiPluginPackage = Join-Path $staging 'APIShared_Serp'
        ApiPatcherPackage = $patcher
        PluginLayout = $layout
        Scenario = 'prebuilt-wall-owner'
        OutputDirectory = $evidence
        TimeoutSeconds = 550
        HiddenDesktop = $true
    }
    Write-Host "Evidence: $evidence"
    $env:SCDEModManagerLaunchId = 'WallDiagnose-' + [Guid]::NewGuid().ToString('N')
    & (Join-Path $workspace 'Shared/Tools/Automation/Invoke-InGameTest.ps1') @options
    $savedLogs = @(Get-ChildItem -LiteralPath $evidence -Filter 'LogOutput.log' -File -Recurse)
    if ($savedLogs.Count -ne 1) { throw "Expected one test log. Evidence: $evidence" }
    $lines = Get-Content -Encoding utf8 -LiteralPath $savedLogs[0].FullName
    $reports = @($lines | Select-String 'WALL_DIAGNOSE SCAN session=\d+ phase=native-start')
    $completed = @($lines | Select-String 'WALL_DIAGNOSE COMPLETE')
    $expectedLords = @('SK_SNAKE', 'SK_SNAKE', 'SK_WOLF', 'SK_SALADIN')
    if ($reports.Count -ne $expectedLords.Count -or $completed.Count -ne $expectedLords.Count) {
        throw "Expected four starts and four completed captures. Evidence: $evidence"
    }
    for ($i = 0; $i -lt $expectedLords.Count; $i++) {
        $report = $reports[$i].Line
        $expectedPlacements = if ($i -eq 1) { 'materialized=0\b' } else { 'materialized=[1-9]\d*' }
        if ($report -notmatch " ai=$($expectedLords[$i]) " -or
            $report -notmatch $expectedPlacements -or $report -notmatch 'unpaired=0 errors=0') {
            throw "Start $($i + 1) did not meet its capture preconditions. Evidence: $evidence"
        }
    }
    $fixturePattern = 'keepPosition=\S+ aivKeep=\S+ origin=\S+ variant=\S+ rotation=\S+ scanned=\d+'
    $first = [regex]::Match($reports[0].Line, $fixturePattern)
    $second = [regex]::Match($reports[1].Line, $fixturePattern)
    if (-not $first.Success -or $first.Value -cne $second.Value) {
        throw "The two starts used different Keep positions or AIV layouts. Evidence: $evidence"
    }
    $lines | Select-String 'WALL_DIAGNOSE (FIXTURE|SCAN|AT_PLACEMENT|OWNER_MISMATCH|PLACED_WALL_MISSING|COMPLETE)'
}
finally {
    [Environment]::SetEnvironmentVariable('SCDEModManagerLaunchId', $previousLaunchId, 'Process')
    $resolved = (Resolve-Path -LiteralPath $staging).ProviderPath
    $parent = [IO.Path]::GetFullPath((Join-Path $workspace '.work/t/wall-diagnose')) + '\'
    if ($resolved.StartsWith($parent, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
