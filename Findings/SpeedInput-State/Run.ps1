# Offline only. Does not launch Unity or install hooks.
[CmdletBinding()]
param(
    [string]$Game = 'E:/ProgrammeE/Steam/steamapps/common/Stronghold Crusader Definitive Edition',
    [string]$SpeedDirectory
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$SpeedDirectory) { $SpeedDirectory = "$root/../Fremde Mods/CrusaderDExCara/xCara_SpeedAndInputDE/bin/Release/net481" }
$managed = "$Game/Stronghold Crusader Definitive Edition_Data/Managed"
if ((Get-FileHash -LiteralPath "$managed/Assembly-CSharp.dll").Hash -ne 'BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789') {
    throw 'Recheck the PlayState layout for this game build before running the offline comparison.'
}
Write-Output ("Speed & Input SHA256 " + (Get-FileHash -LiteralPath "$SpeedDirectory/xCara_SpeedAndInputDE.dll").Hash)
. "$root/Shared/Tools/Paths/WorkPaths.ps1"
$dir = New-ShortWorkDirectory -Root $root -Kind t -Name lean -Identity 'Offline PlayState differential'
try {
    & "$env:windir/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /unsafe /optimize+ "/reference:$managed/Assembly-CSharp.dll" "/reference:$managed/UnityEngine.CoreModule.dll" "/out:$dir\Check.exe" "$PSScriptRoot\Check.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed.' }
    '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' | Set-Content "$dir/Check.runtimeconfig.json" -Encoding ascii
    & dotnet "$dir\Check.exe" $managed $SpeedDirectory "$Game/BepInEx/core" "$root/APIShared/BepInEx/plugins/APIShared_Serp" "$Game/BepInEx/plugins/000shcdese"
    if ($LASTEXITCODE) { throw 'The observed behavior differs from the documented baseline. Inspect the results.' }
} finally {
    Assert-ShortWorkDirectory $dir
    Remove-ShortWorkDirectory -Path $dir
}
