[CmdletBinding()]
param([switch]$Execute, [switch]$BuildMap)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $root 'Shared/Tools/ApiSharedRepository/RepositoryProcess.Common.ps1')
. (Join-Path $root 'Shared/Tools/Automation/InGameTest.Transaction.ps1')
. (Join-Path $root 'Shared/Tools/Paths/WorkPaths.ps1')

$processName = 'Stronghold Crusader Definitive Edition'
$game = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition'
$bep = Join-Path $game 'BepInEx'
$player = Join-Path ([Environment]::GetFolderPath('UserProfile')) ('AppData/LocalLow/Firefly Studios/' + $processName)
$maps = Join-Path $player 'Maps'
$apiSettings = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'SHCDE/APIShared'
$mod = Join-Path $PSScriptRoot 'bin/Release/net481'
$ready = Join-Path $root '.work/a/drawbridge-ready/001'
$source = Join-Path $ready 'Drawbridge-Basis.map'
$mapPlan = Get-Content -Raw -LiteralPath (Join-Path $ready 'EDITOR-PROBE.json') | ConvertFrom-Json
$packages = (Get-Content -Raw -LiteralPath (Join-Path $root '.work/a/orange-query-load/001/inputs.json') | ConvertFrom-Json).Inputs
$selected = @{}
foreach ($name in 'CrusaderDE.dll','SHCDESE.dll','fixes.dll','APIShared.dll','APIShared.DependencyBootstrap.dll') {
    $package = @($packages | Where-Object { (Split-Path -Leaf $_.Path) -ceq $name })
    if ($package.Count -ne 1 -or (Get-ApiRepositoryHash $package[0].Path) -ine $package[0].SHA256) {
        throw "Unexpected candidate input: $name"
    }
    $selected[$name] = $package[0].Path
}
foreach ($map in $source,(Join-Path $maps $mapPlan.Basis.Name)) {
    if ((Get-ApiRepositoryHash $map) -ine $mapPlan.Basis.SHA256) { throw "Unexpected source map: $map" }
}
$modHash = Get-ApiRepositoryHash (Join-Path $mod 'DrawbridgeEditorProbe.dll')
Write-Output "PREFLIGHT map=$($mapPlan.Basis.SHA256) probe=$modHash"
if (!$Execute) { return }

$evidence = New-ShortWorkDirectory -Root $root -Kind a -Name 'drawbridge-editor' -Identity "Host editor moat persistence probe $modHash"
$backup = New-ShortWorkDirectory -Root $root -Kind t -Name 'drawbridge-editor-backup' -Identity "Host backups before editor probe $evidence"
$layout = New-ShortWorkDirectory -Root $root -Kind t -Name 'drawbridge-editor-layout' -Identity "Pinned isolated editor probe layout $evidence" -Transient
$utf8 = [Text.UTF8Encoding]::new($false)
$crlf = [string][char]13 + [char]10
$token = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$editorSource = Join-Path $maps "DrawbridgeEditorSource-$token.map"
$editorOutput = Join-Path $maps "DrawbridgeEditorResult-$token.map"
$sourceEnv = 'SHCDE_DRAWBRIDGE_EDITOR_SOURCE'
$outputEnv = 'SHCDE_DRAWBRIDGE_EDITOR_OUTPUT'
$oldSource = [Environment]::GetEnvironmentVariable($sourceEnv,'Process')
$oldOutput = [Environment]::GetEnvironmentVariable($outputEnv,'Process')
$mutex = [Threading.Mutex]::new($false,'LocalSHCDE.InGameTest.3024040')
$snapshots = [Collections.Generic.List[object]]::new()
$ownedMaps = [Collections.Generic.List[string]]::new()
$errors = [Collections.Generic.List[string]]::new()
$markers = 'SerpAutomationRollback','DrawbridgePerformanceRollback'
$backupVerified = $false
$recoveryVerified = $false
$locked = $false
$failure = $null
$savedMapHash = $null

function Write-Record([string]$name,$value) {
    $json = ($value | ConvertTo-Json -Depth 10) -replace '\r?\n', $crlf
    [IO.File]::WriteAllText((Join-Path $evidence $name),$json + $crlf,$utf8)
}
function Assert-IdleHost {
    if (Get-Process -Name $processName -ErrorAction SilentlyContinue) { throw 'The host game is already running.' }
    foreach ($name in $markers) {
        if (Test-Path -LiteralPath (Join-Path $bep $name)) { throw "Pending rollback: $name." }
    }
}
function Backup([string]$path,[string]$label,[switch]$Directory) {
    $snapshot = Save-InGameTestState $path (Join-Path $backup $label) -Directory:$Directory
    $snapshots.Add($snapshot)
    Write-Record 'restore-manifest.json' ($snapshots.ToArray())
    return $snapshot
}
try {
    try { $locked = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another test owns the host mutex.' }
    . (Join-Path $PSScriptRoot '../../Shared/Tools/Automation/Reservation.ps1')
    Assert-TestReservation
    Assert-IdleHost
    if (!(Get-Process -Name steam -ErrorAction SilentlyContinue)) { throw 'Steam must already be running.' }
    foreach ($path in $editorSource,$editorOutput) {
        if (Test-Path -LiteralPath $path) { throw "Test map path unexpectedly exists: $path" }
    }
    $savedSaves = Backup (Join-Path $player 'Saves') 'Saves' -Directory
    $savedMaps = Backup $maps 'Maps' -Directory
    $savedPlugins = Backup (Join-Path $bep 'plugins') 'plugins' -Directory
    $savedPatchers = Backup (Join-Path $bep 'patchers') 'patchers' -Directory
    $null = Backup (Join-Path $bep 'config') 'config' -Directory
    $null = Backup $apiSettings 'api-settings' -Directory
    foreach ($file in Get-ChildItem -LiteralPath $player -File | Where-Object Extension -CEQ '.cfg') {
        $null = Backup $file.FullName ('user-' + $file.Name)
    }
    foreach ($file in 'Player.log','Player-prev.log') { $null = Backup (Join-Path $player $file) $file }
    $null = Backup (Join-Path $bep 'LogOutput.log') 'LogOutput.log'
    $null = Backup (Join-Path $game 'steam_appid.txt') 'steam_appid.txt'
    $backupVerified = $true
    Write-Output "BACKUPS VERIFIED saves=$($savedSaves.Inventory.Files.Count) maps=$($savedMaps.Inventory.Files.Count) plugins=$($savedPlugins.Inventory.Files.Count) patchers=$($savedPatchers.Inventory.Files.Count)"

    [IO.File]::Copy($source,$editorSource,$false)
    $ownedMaps.Add($editorSource)
    $ownedMaps.Add($editorOutput)
    if ((Get-ApiRepositoryHash $editorSource) -ine $mapPlan.Basis.SHA256) { throw 'Staged copy hash differs.' }
    foreach ($dll in 'SHCDESE.dll','fixes.dll') {
        $sourceDir = Split-Path -Parent $selected[$dll]
        $destination = Join-Path $layout (Split-Path -Leaf $sourceDir)
        Copy-InGameTestTree $sourceDir $destination (Get-InGameTestTree $sourceDir)
    }
    [Environment]::SetEnvironmentVariable($sourceEnv,$editorSource,'Process')
    [Environment]::SetEnvironmentVariable($outputEnv,$editorOutput,'Process')
    $runnerArgs = @{
        GameDir = $game
        ModGuid = 'DrawbridgeEditorProbe_Serp'
        ModPackage = $mod
        PluginLayout = $layout
        ApiPluginPackage = Split-Path -Parent $selected['APIShared.dll']
        ApiPatcherPackage = $selected['APIShared.DependencyBootstrap.dll']
        Scenario = if ($BuildMap) { 'editor-map' } else { 'editor-moat' }
        OutputDirectory = $evidence
        TimeoutSeconds = 260
        HiddenDesktop = $true
    }
    & (Join-Path $root 'Shared/Tools/Automation/Invoke-InGameTest.ps1') @runnerArgs
} catch {
    $failure = $_.Exception.Message
    Write-Output "STOP $failure"
} finally {
    try {
        if ($backupVerified) {
            try {
                Assert-IdleHost
                if ([IO.File]::Exists($editorOutput)) {
                    $archivedName = if ($BuildMap) { 'Drawbridge-Regular-Portals.map' } else { 'Drawbridge-Brush-Probe.map' }
                    $archive = Join-Path $evidence $archivedName
                    [IO.File]::Copy($editorOutput,$archive,$false)
                    $savedMapHash = Get-ApiRepositoryHash $archive
                    if ($savedMapHash -ine (Get-ApiRepositoryHash $editorOutput)) { throw 'Archived test map hash differs.' }
                }
                foreach ($path in $ownedMaps) { [IO.File]::Delete($path) }
                foreach ($snap in $snapshots) {
                    if ($snap.Directory) {
                        Assert-InGameTestTree $snap.Path $snap.Inventory
                    } else {
                        Restore-InGameTestState $snap
                    }
                }
                $recoveryVerified = $true
            } catch { $errors.Add($_.Exception.Message) }
        }
        Write-Record 'host-return.json' ([ordered]@{
            HostOnly = $true
            BackupsVerified = $backupVerified
            OriginalFileDigestsVerified = $recoveryVerified
            GameStopped = !(Get-Process -Name $processName -ErrorAction SilentlyContinue)
            RollbackMarkersAbsent = @($markers | Where-Object { Test-Path -LiteralPath (Join-Path $bep $_) }).Count -eq 0
            Saves = if ($backupVerified) { $savedSaves.Inventory.Files.Count } else { 0 }
            Autosaves = if ($backupVerified) { @($savedSaves.Inventory.Files.Keys | Where-Object { $_ -match '^Autosave.*\.sav$' }) } else { @() }
            Maps = if ($backupVerified) { $savedMaps.Inventory.Files.Count } else { 0 }
            PluginFiles = if ($backupVerified) { $savedPlugins.Inventory.Files.Count } else { 0 }
            PatcherFiles = if ($backupVerified) { $savedPatchers.Inventory.Files.Count } else { 0 }
            MapSHA256 = $savedMapHash
            ModSHA256 = $modHash
            Backups = $backup
            Failure = $failure
            VerificationErrors = $errors.ToArray()
            CompletedUtc = [DateTime]::UtcNow.ToString('o')
        })
    } finally {
        [Environment]::SetEnvironmentVariable($sourceEnv,$oldSource,'Process')
        [Environment]::SetEnvironmentVariable($outputEnv,$oldOutput,'Process')
        Complete-TransientWorkDirectories -Owner $PSCommandPath
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
    Write-Output "HOST HASHES VERIFIED=$recoveryVerified EVIDENCE=$evidence"
}
if ($failure -or !$recoveryVerified -or $errors.Count) { exit 1 }
