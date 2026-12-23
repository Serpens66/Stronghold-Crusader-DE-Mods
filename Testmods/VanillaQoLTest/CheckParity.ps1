$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$mod="$root/VanillaQoL"
$original="$root/BugfixesAndQoL/src"
$rows=Get-Content "$mod/Codeabgleich.md" | Where-Object {$_ -match '\| (Vorhanden|Teilweise|Offen|Entfällt) \|'}
if($rows.Count -ne 109){throw 'Reconcile the current inventory with the original list'}
foreach($row in $rows){
    foreach($link in [regex]::Matches($row,'\]\(([^ )#]+)')){
        if(!(Test-Path -LiteralPath "$mod/$($link.Groups[1].Value)")){throw "Unknown reference $link"}
    }
}
Write-Host "PASS $($rows.Count) feature entries and source links"
function Read-ComparableCode([string]$path){
    $text=Get-Content -Raw -LiteralPath $path
    return ($text -replace '(?m)//.*$|\s|using SHCDESE\.Interop;','' -replace 'VanillaQoL','BugfixesAndQoL' -replace 'Enums\.Goods','eGoods' -replace 'LocalOptions','BugfixesAndQoLViewModel')
}
$refs=Get-ChildItem $original -Recurse -Filter *.cs
$ports=0
foreach($file in Get-ChildItem "$mod/src" -Filter *.cs){
    $match=@($refs.Where({$_.Name -eq $file.Name}))
    if($match.Count -ne 1){continue}
    $left=Read-ComparableCode $match[0].FullName
    $right=Read-ComparableCode $file.FullName
    if($file.Name -eq 'RadarProjection.cs'){$left=$left.Replace('namespaceBugfixesAndQoL.MapPings','namespaceBugfixesAndQoL')}
    if($left -ceq $right){$ports++;continue}
    if($file.Name -in 'MapOriginSortPolicy.cs','MarketGoodsOrderDefinition.cs','RadarProjection.cs'){throw "Policy drift $file"}
    Write-Host "ADAPTER $($file.Name)"
}
Write-Host "PASS $ports matching normalized files"
$rf=Read-ComparableCode "$mod/src/RandomFilters.cs"
$native=Read-ComparableCode "$mod/src/BuildSprites.cs"
foreach($item in @(
    @('Lobby/SkirmishAiSelectionMemoryHook.cs','privatestaticboolIsBuiltInLordAvailable','privateintRemoveExistingRandomOpponents',$rf),
    @('Lobby/CustomLordLobbyUtility.cs','internalstaticboolIsValid','internalstaticvoidUpdateSteamMappings',$rf),
    @('Lobby/CustomLordLobbyUtility.cs','internalstaticvoidFinalizeIdentity','internalstaticvoidInitializeAivInfo',$rf),
    @('AreaConstruction/NativePlacement.cs','privatestaticintWorkshopFrame','internalboolTryResolveMapper',$native)
)){
    $source=Read-ComparableCode "$original/$($item[0])"
    $start=$source.IndexOf($item[1])
    $end=$source.IndexOf($item[2],$start)
    if($start -lt 0 -or $end -le $start -or !$item[3].Contains($source.Substring($start,$end-$start))){throw "Method drift $($item[1])"}
    Write-Host "PASS $($item[1])"
}
