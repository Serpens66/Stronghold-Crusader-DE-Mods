$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$workspace = [IO.Path]::GetFullPath((Join-Path $project '../..'))
$sdk = $env:SHCDE_API_SHARED_DIR
if (!$sdk) { $sdk = Join-Path $workspace 'APIShared/BepInEx/plugins/APIShared_Serp' }
$sdk = (Resolve-Path -LiteralPath $sdk).Path
$assembly = Join-Path $sdk 'APIShared.dll'
if ([Reflection.AssemblyName]::GetAssemblyName($assembly).Version -lt [version]'0.82.0') {
    throw 'Select a compiled APIShared 0.82.0+ SDK with SHCDE_API_SHARED_DIR.'
}
. (Join-Path $workspace 'Shared/Tools/ApiSharedRepository/RepositoryProcess.Common.ps1')
$sdkHash = Get-ApiRepositoryHash $assembly
& dotnet run --project (Join-Path $project 'tests/PingTest.Tests.csproj') --configuration Release -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'PingTest regression tests failed.' }
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $workspace 'Shared/Tools/Validation/Test-SharedBoundaries.ps1') -Workspace $workspace -ModDirectory 'Testmods/PingTest' -ConsumerOnly
if ($LASTEXITCODE) { throw 'Scoped validation failed.' }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (!$msbuild) { throw 'MSBuild was not found.' }
& $msbuild (Join-Path $project 'PingTest.csproj') /t:Rebuild /nologo /v:minimal /p:Configuration=Release /p:ImportDirectoryBuildTargets=false "/p:ApiSharedDir=$sdk"
if ($LASTEXITCODE) { throw 'PingTest compilation failed.' }
if ((Get-ApiRepositoryHash $assembly) -ne $sdkHash) { throw 'Selected SDK changed during the build.' }
$packageDirectory = Join-Path $project '.local'
[void][IO.Directory]::CreateDirectory($packageDirectory)
$package = Join-Path $packageDirectory 'PingTest.zip'
Compress-Archive -LiteralPath (Join-Path $project 'BepInEx') -DestinationPath $package -Force
Write-Host "PASS: $package (no installation)"
