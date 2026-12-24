[CmdletBinding()]
param([string]$GameDir = $env:SHCDE_GAME_DIR, [switch]$Compatibility, [string]$PluginLayout)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
. (Join-Path $root 'Shared/Tools/Paths/WorkPaths.ps1')
$package = Join-Path $root 'APIShared/BepInEx/plugins/APIShared_Serp'
$patcher = Join-Path $root 'APIShared/BepInEx/patchers/APIShared.DependencyBootstrap.dll'
$mod = Join-Path $PSScriptRoot 'BepInEx/plugins/SharedDetourAcceptance_Serp'
$player = Join-Path $env:USERPROFILE 'AppData/LocalLow/Firefly Studios/Stronghold Crusader Definitive Edition'
foreach ($file in @('Saves/test_dustynoattack2.sav', 'Maps/test_assassinkeep.map')) {
    if (!(Test-Path -LiteralPath (Join-Path $player $file) -PathType Leaf)) { throw "Missing $file" }
}
& dotnet msbuild (Join-Path $PSScriptRoot 'SharedDetourAcceptance.csproj') /t:Rebuild /p:Configuration=Release "/p:GameDir=$GameDir" "/p:ApiSharedDir=$package" /v:q
if ($LASTEXITCODE) { throw 'Test mod build failed.' }
$expected = @('DetourPeer.dll','info.json','SharedDetourAcceptance.dll')
if (Compare-Object $expected @(Get-ChildItem -LiteralPath $mod -Name)) { throw 'Unexpected test package contents.' }
$evidence = New-ShortWorkDirectory -Root $root -Name shared-hook -Kind a -Identity "Save and editor compatibility=$Compatibility"
if ($Compatibility) {
    $options = @{}
    if ($PluginLayout) { $options.PluginLayout = $PluginLayout }
    & (Join-Path $root 'Shared/Tools/Automation/Invoke-InGameTest.ps1') -GameDir $GameDir `
        -ModGuid SharedDetourAcceptance_Serp -Scenario compatibility -ModPackage $mod @options `
        -ApiPluginPackage $package -ApiPatcherPackage $patcher -OutputDirectory $evidence -HiddenDesktop -TimeoutSeconds 300
    return
}
if ($PluginLayout) { throw 'A custom layout requires -Compatibility.' }
$fixture = New-ShortWorkDirectory -Root $root -Name shared-hook -Kind t -Identity 'Script Extender only'
try {
    $layout = Join-Path $fixture 'layout'
    [void][IO.Directory]::CreateDirectory($layout)
    Copy-Item -LiteralPath (Join-Path $GameDir 'BepInEx/plugins/000shcdese') -Destination (Join-Path $layout '000shcdese') -Recurse
    & (Join-Path $root 'Shared/Tools/Automation/Invoke-InGameTest.ps1') -GameDir $GameDir `
        -ModGuid SharedDetourAcceptance_Serp -Scenario shared -ModPackage $mod -PluginLayout $layout `
        -ApiPluginPackage $package -ApiPatcherPackage $patcher -OutputDirectory $evidence -HiddenDesktop -TimeoutSeconds 230
} finally {
    Remove-ShortWorkDirectory -Path $fixture
}
