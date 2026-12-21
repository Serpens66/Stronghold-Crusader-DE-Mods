[CmdletBinding()]
param(
    [string]$GameDir = $env:SHCDE_GAME_DIR,
    [string]$MSBuild = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
)
$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $workspace 'Shared\Tools\ScriptExtenderUpdate\ScriptExtenderUpdate.Common.ps1')

$mods = Get-Content -Raw -LiteralPath (Join-Path $workspace 'Shared\Tools\ScriptExtenderUpdate\mods.json') | ConvertFrom-Json
# Windows PowerShell 5.1 preserves a top-level JSON array as one pipeline object,
# while newer PowerShell versions enumerate it. A foreach statement handles both forms.
$mod = @(foreach ($entry in $mods) {
    if ([string]$entry.Name -ceq 'APIShared') {
        $entry
    }
})
if ($mod.Count -ne 1) {
    throw "Expected exactly one APIShared Script Extender inventory entry; found $($mod.Count)."
}

Assert-SERuntimeModPreflight $mod[0] $workspace
& (Join-Path $workspace 'APIShared\tests\Trails\Test-Integration.ps1') -GameDir $GameDir -MSBuild $MSBuild
$dir = Join-Path $PSScriptRoot 'Activation.Tests'
& $MSBuild (Join-Path $dir 'Activation.Tests.csproj') /nologo /v:q /p:Configuration=Debug /p:OutputPath=bin/Debug
if ($LASTEXITCODE -ne 0) { throw 'Activation build failed.' }
& (Join-Path $dir 'bin\Debug\SettingsActivationTests.exe') $workspace
if ($LASTEXITCODE -ne 0) { throw 'Activation tests failed.' }
& dotnet run --project (Join-Path $PSScriptRoot 'PersonalReset') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Personal reset tests failed.' }
Write-Host 'PASS Personal reset with SerpsModsHost'
