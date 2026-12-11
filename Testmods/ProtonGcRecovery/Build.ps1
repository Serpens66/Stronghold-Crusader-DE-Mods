$ErrorActionPreference = 'Stop'
if ($env:SHCDE_DEVDIAG -ne '1') { throw 'Use build.bat /devdiag.' }

$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$msbuild = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
$verifier = Join-Path $workspace 'Shared/Tools/Validation/Test-SharedBoundaries.ps1'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $verifier -Workspace $workspace -ModDirectory 'Testmods/ProtonGcRecovery' -ConsumerOnly
if ($LASTEXITCODE) { throw 'Scoped validation failed.' }

& $msbuild (Join-Path $PSScriptRoot 'ProtonGcRecovery.csproj') /t:Rebuild /nologo /verbosity:minimal
if ($LASTEXITCODE) { throw 'Diagnostic build failed.' }
& $msbuild (Join-Path $PSScriptRoot 'tests/ProtonGcRecovery.Tests.csproj') /t:Rebuild /nologo /verbosity:minimal
if ($LASTEXITCODE) { throw 'Test build failed.' }
& (Join-Path $PSScriptRoot 'tests/bin/ProtonGcRecovery.Tests.exe')
if ($LASTEXITCODE) { throw 'Recovery tests failed.' }

$info = Join-Path $PSScriptRoot 'info.json'
$manifest = Get-Content -Encoding utf8 -Raw -LiteralPath $info | ConvertFrom-Json
$dll = Join-Path $PSScriptRoot 'bin/Release/ProtonGcRecovery.dll'
$gameDir = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition'
$null = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $gameDir 'BepInEx/core/Mono.Cecil.dll')))
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
try {
    if ($assembly.Name.Version.ToString(3) -ne $manifest.Version) { throw 'Assembly and package versions differ.' }
    $pluginType = $assembly.MainModule.GetType('ProtonGcRecovery.Plugin')
    $plugin = $pluginType.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'BepInEx.BepInPlugin' }
    if (-not $plugin -or $plugin.ConstructorArguments[0].Value -ne $manifest.GUID -or
        $plugin.ConstructorArguments[2].Value -ne $manifest.Version -or
        $manifest.NetworkMode -ne 0 -or $manifest.Manifest -ne 1) {
        throw 'Client-only package metadata differs from plugin metadata.'
    }
    if (-not ($assembly.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'System.Reflection.AssemblyMetadataAttribute' -and
        $_.ConstructorArguments[0].Value -eq 'SerpDevDiagnostics' -and $_.ConstructorArguments[1].Value -eq 'true' })) {
        throw 'Development-only marker missing.'
    }
} finally { $assembly.Dispose() }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath = Join-Path $PSScriptRoot "ProtonGcRecovery-$($manifest.Version).zip"
$pending = Join-Path $PSScriptRoot 'obj/ProtonGcRecovery-package.zip'
if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
$zip = [IO.Compression.ZipFile]::Open($pending, [IO.Compression.ZipArchiveMode]::Create)
try {
    $prefix = "BepInEx/plugins/$($manifest.GUID)"
    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $dll, "$prefix/ProtonGcRecovery.dll")
    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $info, "$prefix/info.json")
    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip, (Join-Path $PSScriptRoot 'Installation.txt'), 'Startanleitung.txt')
} finally { $zip.Dispose() }
if ([IO.File]::Exists($zipPath)) { [IO.File]::Replace($pending, $zipPath, $null) }
else { [IO.File]::Move($pending, $zipPath) }
Write-Host "Linux diagnostic package: $zipPath"
