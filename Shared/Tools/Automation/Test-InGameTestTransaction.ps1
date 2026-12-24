
try {
# Exercise the file and result boundaries without starting Steam or writing to the game.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Paths/WorkPaths.ps1')
. (Join-Path $PSScriptRoot '../ApiSharedRepository/RepositoryProcess.Common.ps1')
. (Join-Path $PSScriptRoot 'InGameTest.Transaction.ps1')
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$root = New-ShortWorkDirectory -Root $workspace -Name 'ingame-runner' -Transient
$install = Join-Path $root 'install'
$backup = Join-Path $root 'rollback'
$source = Join-Path $root 'package'
$plugin = Join-Path $install 'plugin'
$config = Join-Path $install 'config'
foreach ($path in @($plugin, $config, $source, $backup)) { $null = [IO.Directory]::CreateDirectory($path) }
$null = [IO.Directory]::CreateDirectory((Join-Path $config 'empty'))
[IO.File]::WriteAllBytes((Join-Path $config 'settings.cfg'), [byte[]]@(0,255,13,10))
[IO.File]::WriteAllText((Join-Path $plugin 'plugin.dll'), 'previous')
[IO.File]::WriteAllText((Join-Path $plugin 'previous-only.dll'), 'previous-only')
[IO.File]::WriteAllText((Join-Path $source 'plugin.dll'), 'diagnostic')
[IO.File]::WriteAllText((Join-Path $source 'new-only.dll'), 'new-only')
$patcher = Join-Path $install 'patcher.dll'
$newPatcher = Join-Path $source 'patcher.fixture'
[IO.File]::WriteAllText($newPatcher, 'diagnostic-patcher')

$snap = Save-InGameTestState $config (Join-Path $backup 'config') -Directory
$swaps = [Collections.Generic.List[object]]::new()
Set-InGameTestPackage $source $plugin (Join-Path $backup 'plugin') $swaps -Directory
Set-InGameTestPackage $newPatcher $patcher (Join-Path $backup 'patcher') $swaps
if ([IO.File]::Exists((Join-Path $plugin 'previous-only.dll')) -or -not [IO.File]::Exists($patcher)) {
    throw 'The staged files do not match the test package.'
}
$null = [IO.Directory]::CreateDirectory((Join-Path $config 'generated/child'))
[IO.File]::WriteAllText((Join-Path $config 'generated/child/value'), 'added')
[IO.Directory]::Delete((Join-Path $config 'empty'), $false)
[IO.File]::WriteAllBytes((Join-Path $config 'settings.cfg'), [byte[]]@(1,2,3))
Restore-InGameTestState $snap
Restore-InGameTestPackage $swaps[1]
Restore-InGameTestPackage $swaps[0]
if ([IO.File]::Exists($patcher) -or [IO.File]::Exists((Join-Path $plugin 'new-only.dll')) -or
    -not [IO.File]::Exists((Join-Path $plugin 'previous-only.dll')) -or
    [IO.File]::ReadAllText((Join-Path $plugin 'plugin.dll')) -cne 'previous' -or
    [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $config 'settings.cfg'))) -cne 'AP8NCg==' -or
    [IO.Directory]::Exists((Join-Path $config 'generated')) -or -not [IO.Directory]::Exists((Join-Path $config 'empty'))) {
    throw 'Restore did not recover the original tree and bytes.'
}

$plugins = Join-Path $install 'plugins'
$desktopSettings = Join-Path $install 'settings.cfg'
foreach ($edgeSetting in @('PushMapScrolling:True', 'pushmapscrolling:False', '')) {
    $newline = if ($edgeSetting) { "`r`n" } else { "`n" }
    $lines = @('||SETTINGS||', 'Name:Test player')
    if ($edgeSetting) { $lines += $edgeSetting }
    $lines += @('MasterVolume:80', 'SFXVolume:80', 'SpeechVolume:80', 'UnitSpeechVolume:80', 'MusicVolume:80', '||SETTINGS||', 'Key:Unchanged', '')
    $original = $lines -join $newline
    [IO.File]::WriteAllText($desktopSettings, $original, [Text.Encoding]::UTF8)
    $desktopSnapshot = Save-InGameTestState $desktopSettings (Join-Path $backup 'desktop-settings.cfg')
    try {
        $prepared = Get-InGameTestDesktopSettings ([IO.File]::ReadAllText($desktopSettings, [Text.Encoding]::UTF8))
        $expected = @('||SETTINGS||', 'Name:Test player', 'PushMapScrolling:False', 'MasterVolume:0',
            'SFXVolume:0', 'SpeechVolume:0', 'UnitSpeechVolume:0', 'MusicVolume:0', '||SETTINGS||', 'Key:Unchanged', '') -join $newline
        if ($prepared -cne $expected) { throw 'Unexpected hidden desktop settings.' }
        [IO.File]::WriteAllText($desktopSettings, $prepared, [Text.UTF8Encoding]::new($false))
        if ($edgeSetting -ceq 'PushMapScrolling:True') { throw 'Simulated test failure after settings were written.' }
    }
    catch {
        if ($_.Exception.Message -cne 'Simulated test failure after settings were written.') { throw }
    }
    finally { Restore-InGameTestState $desktopSnapshot }
    $bytes = [IO.File]::ReadAllBytes($desktopSettings)
    $originalBytes = [Text.Encoding]::UTF8.GetPreamble() + [Text.Encoding]::UTF8.GetBytes($original)
    if (-not [Linq.Enumerable]::SequenceEqual([byte[]]$bytes, [byte[]]$originalBytes)) {
        throw 'Hidden desktop settings were not restored byte-exactly.'
    }
    [IO.File]::Delete($desktopSnapshot.Backup)
}

$layout = Join-Path $root 'layout'
$oldPlugin = Join-Path $plugins 'original'
$layoutExtender = Join-Path $layout '000shcdese'
foreach ($path in @($oldPlugin, $layoutExtender)) { $null = [IO.Directory]::CreateDirectory($path) }
[IO.File]::WriteAllText((Join-Path $oldPlugin 'old.dll'), 'original installation')
[IO.File]::WriteAllText((Join-Path $layoutExtender 'se.dll'), 'extender')
$installedExtender = Join-Path $plugins '000shcdese'
Copy-InGameTestTree $layoutExtender $installedExtender (Get-InGameTestTree $layoutExtender)
$installedPlugins = Get-InGameTestTree $plugins
$layoutSwaps = [Collections.Generic.List[object]]::new()
Set-InGameTestPluginLayout $layout $plugins (Join-Path $backup 'layout') $layoutSwaps @('consumer')
if ($layoutSwaps.Count -ne 1 -or $layoutSwaps[0].Target -ne $oldPlugin) {
    throw 'The unchanged Script Extender should not be moved during layout installation.'
}
Set-InGameTestPackage $source (Join-Path $plugins 'consumer') (Join-Path $backup 'consumer') $layoutSwaps -Directory
if ([IO.Directory]::Exists($oldPlugin) -or ![IO.File]::Exists((Join-Path $plugins 'consumer/plugin.dll'))) {
    throw 'Explicit plugin layout was not isolated from the installed plugins.'
}
for ($i = $layoutSwaps.Count - 1; $i -ge 0; $i--) {
    Restore-InGameTestPackage $layoutSwaps[$i]
}
Assert-InGameTestTree $plugins $installedPlugins

$log = Join-Path $root 'fixture.log'
$run = [Guid]::NewGuid().ToString('N')
$old = [Guid]::NewGuid().ToString('N')
[IO.File]::WriteAllLines($log, [string[]]@("INGAME_TEST run=$old result=PASS", "INGAME_TEST run=$run result=PASS step=last"))
if ((Get-InGameTestResult $log $run) -cne 'PASS') { throw 'The current run PASS was not found.' }
[IO.File]::AppendAllLines($log, [string[]]@("INGAME_TEST run=$run result=PASS"))
$rejected = $false
try { $null = Get-InGameTestResult $log $run }
catch { if ($_.Exception.Message -notlike 'INVALID_RESULT:*') { throw }; $rejected = $true }
if (-not $rejected) { throw 'Duplicate terminal markers were accepted.' }

$apiPackage = Join-Path $root 'api'
$null = [IO.Directory]::CreateDirectory($apiPackage)
$apiRuntime = Join-Path $apiPackage 'APIShared.dll'
$apiContent = Join-Path $apiPackage 'APIShared.Content.dll'
[IO.File]::WriteAllText($apiRuntime, 'runtime')
[IO.File]::WriteAllText($apiContent, 'content')
[IO.File]::WriteAllText((Join-Path $apiPackage 'info.json'), '{"GUID":"APIShared_Serp","Version":"1.0.0"}')
$pair = @{
    Schema = 1; Guid = 'APIShared_Serp'; Version = '1.0.0'
    RuntimeSHA256 = (Get-ApiRepositoryHash $apiRuntime)
    ContentSHA256 = (Get-ApiRepositoryHash $apiContent)
    BootstrapSHA256 = (Get-ApiRepositoryHash $newPatcher)
}
[IO.File]::WriteAllText((Join-Path $apiPackage 'dependency-bootstrap-pair.json'), ($pair | ConvertTo-Json))
Assert-InGameTestApiPair $apiPackage $newPatcher
[IO.File]::WriteAllText($newPatcher, 'different build')
$rejected = $false
try { Assert-InGameTestApiPair $apiPackage $newPatcher }
catch { if ($_.Exception.Message -notlike '*digest mismatch: BootstrapSHA256') { throw }; $rejected = $true }
if (-not $rejected) { throw 'Mixed runtime and patcher were accepted.' }
$saves = Join-Path $install 'Saves'
$null = [IO.Directory]::CreateDirectory($saves)
$personalSave = Join-Path $saves 'personal.sav'
[IO.File]::WriteAllText($personalSave, 'personal')
$saveSnapshot = Save-InGameTestState $saves (Join-Path $backup 'saves') -Directory
$testSaveName = "SerpAcceptance-$run.sav"
$testSave = Join-Path $saves $testSaveName
[IO.File]::WriteAllText($testSave, 'test result')
[IO.File]::WriteAllText($personalSave, 'unexpected change')
$rejected = $false
try { Complete-InGameTestSaves $saveSnapshot $run $root }
catch { if ($_.Exception.Message -notlike 'Existing save changed:*') { throw }; $rejected = $true }
if (!$rejected -or ![IO.File]::Exists($testSave) -or
    [IO.File]::ReadAllText((Join-Path $saveSnapshot.Backup 'personal.sav')) -cne 'personal') {
    throw 'An unexpected save change did not retain the evidence and recovery copy.'
}
[IO.File]::WriteAllText($personalSave, 'personal')
$production = @("ProductionAcceptance-$run-12345678.sav", "ProductionAcceptance-$run-deadbeef.sav")
foreach ($file in $production) { [IO.File]::WriteAllText((Join-Path $saves $file), $file) }
$foreign = Join-Path $saves ("ProductionAcceptance-" + [guid]::NewGuid().ToString('N') + "-12345678.sav")
[IO.File]::WriteAllText($foreign, 'different run')
$rejected = $false
try { Complete-InGameTestSaves $saveSnapshot $run $root }
catch { if ($_.Exception.Message -notlike 'Unexpected save inventory*') { throw }; $rejected = $true }
if (!$rejected -or ![IO.File]::Exists($foreign) -or ![IO.File]::Exists($testSave)) { throw 'Foreign run isolation failed.' }
[IO.File]::Delete($foreign)
Complete-InGameTestSaves $saveSnapshot $run $root
foreach ($file in $production) {
    if ([IO.File]::Exists((Join-Path $saves $file)) -or [IO.File]::ReadAllText((Join-Path $root $file)) -cne $file) {
        throw 'Production save was not archived and removed.'
    }
}
if ([IO.File]::Exists($testSave) -or [IO.File]::ReadAllText((Join-Path $root $testSaveName)) -cne 'test result') {
    throw 'The named test save was not archived and removed.'
}
$gameExe = Join-Path $install 'Game.exe'
if ((Select-InGameTestProcess @() $gameExe).State -cne 'None') { throw 'No game process was not reported as None.' }
$starting = [pscustomobject]@{ Id = 1; Path = $null }
if ((Select-InGameTestProcess @($starting) $gameExe).State -cne 'Pending') {
    throw 'A starting game process without a readable path was not reported as Pending.'
}
$ready = [pscustomobject]@{ Id = 1; Path = $gameExe.ToUpperInvariant() }
$selection = Select-InGameTestProcess @($ready) $gameExe
if ($selection.State -cne 'Identified' -or -not [object]::ReferenceEquals($selection.Process, $ready)) {
    throw 'The selected game process was not identified.'
}
foreach ($case in @(@([pscustomobject]@{ Id = 2; Path = (Join-Path $root 'Other.exe') }), @($ready, $ready))) {
    $rejected = $false
    try { $null = Select-InGameTestProcess $case $gameExe }
    catch { if ($_.Exception.Message -notlike 'A game process could not be identified*') { throw }; $rejected = $true }
    if (-not $rejected) { throw 'A foreign or ambiguous game process was accepted.' }
}
Remove-InGameTestTree $backup $root
Write-Host "PASS: package swap, APIShared pair, settings restoration, save preservation, game process identification and terminal marker isolation. Fixture: $root"

} finally {
    if (Get-Command Complete-TransientWorkDirectories -ErrorAction SilentlyContinue) { Complete-TransientWorkDirectories -Owner $PSCommandPath }
}
