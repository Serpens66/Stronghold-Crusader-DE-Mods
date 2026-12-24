[CmdletBinding()]
param(
    [string]$GameDir = $env:SHCDE_GAME_DIR,
    [string]$Compiler = '',
    [string]$Destination = (Join-Path $PSScriptRoot '../Tombstones/ExtendedData_Serp/ExtendedData.dll')
)
$ErrorActionPreference = 'Stop'
if (!$GameDir) { $GameDir = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition' }
if (!$Compiler) {
    $finder = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $Compiler = & $finder -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
}
if (!$Compiler -or !(Test-Path -LiteralPath $Compiler -PathType Leaf)) { throw 'Roslyn csc.exe required.' }
$managed = Join-Path $GameDir 'Stronghold Crusader Definitive Edition_Data/Managed'
& $Compiler /nologo /target:library /deterministic+ /optimize+ /debug- "/out:$Destination" `
    "/reference:$GameDir\BepInEx\core\BepInEx.dll" "/reference:$managed\UnityEngine.CoreModule.dll" `
    "/reference:$managed\UnityEngine.dll" (Join-Path $PSScriptRoot 'ExtendedDataRetirement.cs')
if ($LASTEXITCODE) { throw 'ExtendedData retirement compilation failed.' }
