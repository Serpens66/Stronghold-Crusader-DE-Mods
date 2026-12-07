$ErrorActionPreference = 'Stop'
if ($env:WINDOWS_MEMORY_DIAG -ne '1' -or $env:SHCDE_DEVDIAG -ne '1') {
    throw 'Use build.bat /devdiag.'
}
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$msbuild = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
$verifier = Join-Path $workspace 'Shared/Tools/Validation/Test-SharedBoundaries.ps1'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $verifier -Workspace $workspace -ModDirectory 'Testmods/WindowsMemoryDiagnostics' -ConsumerOnly
if ($LASTEXITCODE) { throw 'Scoped validation failed.' }
& $msbuild (Join-Path $PSScriptRoot 'WindowsMemoryDiagnostics.csproj') /t:Rebuild /nologo /verbosity:minimal
if ($LASTEXITCODE) { throw 'Windows memory diagnostic build failed.' }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$plugin = Join-Path $PSScriptRoot 'BepInEx/plugins/WindowsMemoryDiagnostics_Serp'
$version = (Get-Content -Encoding utf8 -Raw -LiteralPath (Join-Path $plugin 'info.json') | ConvertFrom-Json).Version
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $plugin 'WindowsMemoryDiagnostics.dll'))
if ($assembly.Version.ToString(3) -ne $version) { throw 'Assembly and package versions differ.' }
$zipPath = Join-Path $PSScriptRoot "WindowsMemoryDiagnostics-$version.zip"
$pending = Join-Path $PSScriptRoot 'obj/WindowsMemoryDiagnostics-package.zip'
if (Test-Path -LiteralPath $pending) { [IO.File]::Delete($pending) }
$zip = [IO.Compression.ZipFile]::Open($pending, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in @('WindowsMemoryDiagnostics.dll','info.json')) {
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, (Join-Path $plugin $file), "BepInEx/plugins/WindowsMemoryDiagnostics_Serp/$file")
    }
    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip, (Join-Path $PSScriptRoot 'Installation.txt'), 'Startanleitung.txt')
} finally { $zip.Dispose() }
if (Test-Path -LiteralPath $zipPath) { [IO.File]::Replace($pending, $zipPath, $null) }
else { [IO.File]::Move($pending, $zipPath) }
Write-Host "Windows diagnostic package: $zipPath"
