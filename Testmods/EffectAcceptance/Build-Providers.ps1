# Run from the workspace. Each layout is a fresh disposable test fixture.
param(
    [Parameter(Mandatory)][ValidateSet('Alpha','Beta')][string]$First,
    [Parameter(Mandatory)][string]$GameDir,
    [Parameter(Mandatory)][string]$Compiler
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../Shared/Tools/Paths/WorkPaths.ps1"
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$layout = New-ShortWorkDirectory -Root $root -Name effects52 -Kind t
$managed = Join-Path $GameDir 'Stronghold Crusader Definitive Edition_Data/Managed'
Copy-Item -LiteralPath "$GameDir/BepInEx/plugins/000shcdese" -Destination $layout -Recurse
foreach ($name in 'Alpha','Beta') {
    $id = "Effect$name"
    $dir = [IO.Directory]::CreateDirectory((Join-Path $layout $id)).FullName
    $flags = @()
    if ($name -eq 'Alpha') { $flags += '/define:FIRST_FACTOR' }
    if ($name -ne $First) { $flags += '/define:SECOND' }
    & $Compiler /nologo /target:library /langversion:latest @flags "/out:$dir/$id.dll" "/reference:$GameDir/BepInEx/core/BepInEx.dll" "/reference:$managed/UnityEngine.dll" "/reference:$managed/UnityEngine.CoreModule.dll" "/reference:$layout/000shcdese/SHCDESE.dll" "/reference:$root/APIShared/BepInEx/plugins/APIShared_Serp/APIShared.dll" "$PSScriptRoot/Provider.cs"
    if ($LASTEXITCODE) { throw "Failed to compile $id in $layout" }
    $info = Get-Content -Raw -LiteralPath "$PSScriptRoot/info.json" | ConvertFrom-Json
    $info.GUID = $id
    $info.Name = $id
    $info.Description = 'Temporary independent effect provider for local acceptance.'
    [IO.File]::WriteAllText("$dir/info.json", ($info | ConvertTo-Json -Depth 8))
}
$layout
