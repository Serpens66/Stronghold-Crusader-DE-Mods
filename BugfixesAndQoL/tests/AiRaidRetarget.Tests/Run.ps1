param([Parameter(Mandatory)][string]$GameDir, [Parameter(Mandatory)][string]$ExtenderDir, [Parameter(Mandatory)][string]$ApiSharedDir)

$ErrorActionPreference = 'Stop'
$testDir = $PSScriptRoot
$workspace = (Resolve-Path -LiteralPath (Join-Path $testDir '..\..\..')).Path
. (Join-Path $workspace 'Shared/Tools/Paths/WorkPaths.ps1')
$work = New-ShortWorkDirectory -Root $workspace -Kind t -Name 'raid-retarget'
$compiler = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$executable = Join-Path $work 'RaidRetargetEvaluationTests.exe'
$env:RAID_TEST_GAME_DIR = (Resolve-Path -LiteralPath $GameDir).Path
$env:RAID_TEST_EXTENDER_DIR = (Resolve-Path -LiteralPath $ExtenderDir).Path
$env:RAID_TEST_API_SHARED_DIR = (Resolve-Path -LiteralPath $ApiSharedDir).Path
$references = @('SHCDESE','R3','System.Memory','Microsoft.Extensions.Logging.Abstractions') |
    ForEach-Object { '/reference:' + (Join-Path $env:RAID_TEST_EXTENDER_DIR ($_ + '.dll')) }
$references += '/reference:' + (Join-Path $env:RAID_TEST_API_SHARED_DIR 'APIShared.dll')
$references += '/reference:' + (Join-Path $env:RAID_TEST_GAME_DIR 'BepInEx\core\BepInEx.dll')
$references += '/reference:' + (Join-Path $env:RAID_TEST_GAME_DIR 'Stronghold Crusader Definitive Edition_Data\Managed\UnityEngine.dll')
$references += '/reference:' + (Join-Path $env:RAID_TEST_GAME_DIR 'Stronghold Crusader Definitive Edition_Data\Managed\UnityEngine.CoreModule.dll')
$references += '/reference:' + (Join-Path $env:RAID_TEST_GAME_DIR 'Stronghold Crusader Definitive Edition_Data\Managed\Assembly-CSharp.dll')
$references += '/reference:C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8.1\Facades\netstandard.dll'
$testSources = @((Join-Path $testDir 'Program.cs'),
    (Join-Path $workspace 'Shared\Runtime\Persistence\DependencyFreeJson.cs'),
    (Join-Path $workspace 'Shared\Runtime\Persistence\PersonalDataIO.cs'),
    (Join-Path $workspace 'BugfixesAndQoL\src\AI\Raid\RaidFocusImport.cs'),
    (Join-Path $workspace 'Shared\Runtime\Diagnostics\DebugLogHelper.cs'),
    (Join-Path $workspace 'BugfixesAndQoL\src\AI\Raid\AiRaidRetargetFixRuntime.cs'),
    (Join-Path $workspace 'BugfixesAndQoL\src\AI\Raid\RaidFocusProfiles.cs'),
    (Join-Path $workspace 'BugfixesAndQoL\src\AI\Raid\RaidActivationState.cs'),
    (Join-Path $testDir 'RuntimeTestStubs.cs'), (Join-Path $testDir 'ActivationTests.cs'), (Join-Path $testDir 'HardeningTests.cs'))
try {
    & $compiler /nologo /unsafe /langversion:latest /target:exe "/out:$executable" @references @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Raid retarget regression test compilation failed.' }
    Copy-Item -LiteralPath (Join-Path $testDir 'RaidRetargetEvaluationTests.exe.config') -Destination ($executable + '.config')
    & $executable
    if ($LASTEXITCODE -ne 0) { throw 'Raid retarget regression test failed.' }
} finally {
    Remove-ShortWorkDirectory -Path $work
}
