# Regression harness for the former ExtendedData plugin. Runtime sources live in APIShared.
[CmdletBinding()]
param(
    [string]$GameDir = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition',
    [string]$MSBuild = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$api = Join-Path $root 'APIShared\BepInEx\plugins\APIShared_Serp'
$extender = Join-Path $GameDir 'BepInEx\plugins\000shcdese'
& (Join-Path $PSScriptRoot 'Test-RuntimePreflight.ps1') -GameDir $GameDir
& dotnet run --project (Join-Path $PSScriptRoot 'ExtendedData.Tests') -c Release "-p:GameDir=$GameDir" "-p:ExtenderDir=$extender" "-p:ApiSharedDir=$api" -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw "Trail regression tests failed ($LASTEXITCODE)." }
foreach ($name in 'ExtendedData.Upload.Tests','ExtendedData.JsonUpload.Tests','tests\Activation.Tests') {
    $dir = Join-Path $PSScriptRoot $name
    $project = Join-Path $dir ((Split-Path $dir -Leaf) + '.csproj')
    & $MSBuild $project /nologo /v:q /p:Configuration=Debug /p:OutputPath=bin/Debug "-p:GameDir=$GameDir" "-p:ApiSharedDir=$api"
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $name ($LASTEXITCODE)." }
    if ($name -eq 'tests\Activation.Tests') {
        & (Join-Path $dir 'bin\Debug\SettingsActivationTests.exe') $root
    } else {
        & (Join-Path $dir "bin\Debug\$name.exe")
    }
    if ($LASTEXITCODE -ne 0) { throw "Tests failed for $name ($LASTEXITCODE)." }
}
