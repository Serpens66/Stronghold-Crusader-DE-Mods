param([Parameter(Mandatory)][string]$GameDir, [Parameter(Mandatory)][string]$ExtenderDir)

$ErrorActionPreference='Stop'
# Read the installed bytes without changing download-zone metadata on the game installation.
[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $GameDir 'BepInEx\core\Mono.Cecil.dll'))) | Out-Null
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $ExtenderDir 'SHCDESE.dll'))
$contracts=@{
 'GameTribeManagerAPI'=@('get_Instance','TryGetTribeById','GetUnits','TryGetAITribeStorageRole','TryResolveAITribeStorageRole','IsValidId','AttackBuildingEx');
 'GameBuildingManagerAPI'=@('get_Instance','TryGetBuildingById','IsValidId');
 'GameUnitManagerAPI'=@('get_Instance','TryGetUnitById','IsValidId');
 'GamePlayerManagerAPI'=@('get_Instance','TryGetPlayerResourcesById','IsAIPlayer')
}
foreach($name in $contracts.Keys) {
 $type=@($assembly.MainModule.Types | Where-Object Name -eq $name)
 foreach($method in $contracts[$name]) {
  $members=@($type.Methods | Where-Object { $_.Name -eq $method -and $_.IsPublic })
  if($members.Count -eq 0) { throw "Nonpublic/missing API: $name.$method" }
 }
}
$source=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\AI\Raid\AiRaidRetargetFixRuntime.cs'))
$fields=@([regex]::Matches($source,'->(r_[A-Za-z0-9_]+)') | ForEach-Object {$_.Groups[1].Value} | Sort-Object -Unique)
foreach($name in $fields) {
 $members=@($assembly.MainModule.Types | Where-Object Name -in 'GameTribe','GameBuilding','GameUnit' | ForEach-Object {$_.Fields} | Where-Object { $_.Name -eq $name -and $_.IsPublic })
 if($members.Count -eq 0) { throw "Nonpublic/missing interop field $name" }
}
$assembly.Dispose()
Write-Host "PASS: installed public API signatures and $($fields.Count) interop fields; no new private game accesses."
