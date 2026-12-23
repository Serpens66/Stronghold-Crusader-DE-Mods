param([string]$Package="$PSScriptRoot/../../VanillaQoL/obj/VanillaQoL.candidate.zip",
      [string]$GameDir='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition')
$ErrorActionPreference='Stop'
Add-Type -Path "$GameDir/BepInEx/core/Mono.Cecil.dll"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$cp="$root/CastlePlanner/BepInEx/plugins/CastlePlanner_Serp"
$qol="$root/BugfixesAndQoL"
$folder='BepInEx/plugins/VanillaQoL_Serp'
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path $Package))
function Confirm-Bytes($source,$stream){
    try{
        if((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -InputStream $stream).Hash){throw "Mismatch $source"}
    }finally{$stream.Dispose()}
}
function Confirm-Bindings($node,$type){
    $properties=$mod.MainModule.GetType($type).Properties.Where({$_.GetMethod.IsPublic}).Name
    foreach($binding in [regex]::Matches($node.OuterXml,'\{Binding\s+([A-Za-z0-9_]+)(?=[, }])')){
        $name=$binding.Groups[1].Value
        if($name -eq 'GlobalTextFlowAL2R' -and $node.OuterXml.Contains('{Binding GlobalTextFlowAL2R, Source={x:Static local:MainViewModel.Instance}}')){
            if(!$game.MainModule.GetType('CrusaderDE.MainViewModel').Properties.Where({$_.Name -eq $name -and $_.GetMethod.IsPublic})){throw 'Invalid flow direction source'}
            continue
        }
        if($name -eq 'ActualWidth'){continue}
        if($name -in 'Name','Saved','DisplayText','Icon','OriginHelp'){
            $row=if($name -in 'Name','Saved'){'VanillaQoL.LordChoices/Row'}else{'VanillaQoL.AicDropdownEntry'}
            if($name -cnotin $mod.MainModule.GetType($row).Properties.Where({$_.GetMethod.IsPublic}).Name){throw "Missing row property $row.$name"}
            continue
        }
        if($name -cnotin $properties){throw "Missing binding $type.$name"}
    }
}
$buf=[IO.MemoryStream]::new()
try{
    $stream=$zip.GetEntry("$folder/VanillaQoL.dll").Open()
    try{$stream.CopyTo($buf)}finally{$stream.Dispose()}
    $buf.Position=0
    $game=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$GameDir/Stronghold Crusader Definitive Edition_Data/Managed/Assembly-CSharp.dll")
    $mod=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($buf)
    $resources=@{}
    foreach($r in $mod.MainModule.Resources){$resources[$r.Name]=$r}
    $files=@{'Original.AI.xaml'="$qol/Patches/Assets/GUI/XAMLResources/FRONT_Multiplayer_AISettings.xaml"
        'Original.Planner.xaml'="$cp/Patches/Assets/GUI/XAML/IngameUIScreens.xaml"}
    $files['Original.Lobby.xaml']="$qol/Patches/Assets/GUI/XAMLResources/FRONT_Multiplayer.xaml"
    $files['Original.Side.xaml']="$root/APIShared/Patches/Assets/GUI/XAML/IngameUIScreens.xaml"
    $files['Original.Score.xaml']="$qol/Patches/Assets/GUI/XAMLResources/HUD_MissionOver.xaml"
    $files['Original.Ping.xaml']="$qol/Patches/Assets/GUI/XAML/MainHUD.xaml"
    $files['Original.Goods.xaml']="$root/APIShared/Patches/Assets/GUI/XAMLResources/HUD_AlliesPanel.xaml"
    $files['Original.Categories.xaml']="$root/APIShared/Patches/Assets/GUI/XAMLResources/HUD_Troops.xaml"
    $files['Original.Health.xaml']="$qol/Patches/Assets/GUI/XAMLResources/HUD_Troops.xaml"
    $files['Original.Troops.xaml']="$qol/Patches/Assets/GUI/XAML/IngameUIScreens.xaml"
    $files['Original.Lords.png']="$qol/Override/Assets/GUI/Sprites/BugfixesAndQoL-Lord.png"
    foreach($part in 'QoL','Planner','UI'){
        $dir=if($part -eq 'UI'){"$root/APIShared"}elseif($part -eq 'QoL'){$qol}else{$cp}
        foreach($file in Get-ChildItem "$dir/Locales" -Filter *.txt){$files["Original.$part.$($file.Name)"]=$file.FullName}
    }
    foreach($key in $files.Keys){Confirm-Bytes $files[$key] $resources[$key].GetResourceStream()}
    $images=(Resolve-Path "$cp/BlueprintImages").Path
    $count=0
    foreach($file in Get-ChildItem $images -File -Recurse){
        if($file.Extension -notin '.tsv','.png'){continue}
        $name=[IO.Path]::GetRelativePath($images,$file.FullName).Replace('\','/')
        Confirm-Bytes $file.FullName $zip.GetEntry("$folder/BlueprintImages/$name").Open()
        $count++
    }
    if(!$count){throw 'Empty image library'}
    Write-Host "PASS $count images and catalogs, $($files.Count) embedded resources"
    foreach($key in 'AI','Planner','Lobby'){
        [xml]$doc=Get-Content -Raw -LiteralPath $files["Original.$key.xaml"]
        $ns=[Xml.XmlNamespaceManager]::new($doc.NameTable)
        $ns.AddNamespace('x','http://schemas.microsoft.com/winfx/2006/xaml')
        $ids=if($key -eq 'Lobby'){'CustomLordHeaderPanel','CustomLordSearchPanel','CustomLordSortHelpPanel','RandomLordFiltersSimple','RandomLordFiltersAdvanced'}elseif($key -eq 'Planner'){'CastlePlannerBlueprintHud'}else{
            'AicDropdownHost','AivHeaderPanel','AicHeaderPanel','AivSearchPanel','AicSearchPanel','AivPresetDialog','AivPresetButtonHost' | ForEach-Object {"BugfixesAndQoL$_"}
        }
        $vm=if($key -eq 'Lobby'){'VanillaQoL.CustomLordListEnhancementHook'}elseif($key -eq 'Planner'){'CastlePlanner.BlueprintHudViewModel'}else{'VanillaQoL.LordChoices/Presets'}
        foreach($id in $ids){
            $nodes=$doc.SelectNodes("//*[@x:Name='$id']",$ns)
            if($nodes.Count -ne 1){throw "Missing or ambiguous $id"}
            if($id -like 'RandomLordFilters*'){Confirm-Bindings $nodes[0] 'VanillaQoL.LordChoices/RandomFilters'}
            else{Confirm-Bindings $nodes[0] $vm}
            Write-Host "PASS $id bindings"
        }
    }
    [xml]$health=Get-Content -Raw -LiteralPath $files['Original.Health.xaml']
    $hostNode=$health.SelectSingleNode("//*[@x:Name='BugfixesAndQoLSelectedUnitHealthHost']",$ns)
    $model=$mod.MainModule.GetType('BugfixesAndQoL.SelectedUnitHealthViewModel')
    if(!$hostNode -or 'HealthVisibility' -cnotin $model.Properties.Name){throw 'Missing health host'}
    foreach($slot in 1..8){
        $member=$model.Properties.Where({$_.Name -ceq "Slot$slot" -and $_.GetMethod.IsPublic})[0]
        if(!$member){throw "Missing Slot$slot"}
        foreach($key in 'CurrentText','CurrentForeground','MaximumText'){
            if($key -cnotin $member.PropertyType.Resolve().Properties.Where({$_.GetMethod.IsPublic}).Name -or
                !$hostNode.OuterXml.Contains("Slot$slot.$key")){throw "Missing Slot$slot.$key"}
        }
    }
    Write-Host 'PASS 8 selected troop slots with nested bindings'
    [xml]$troops=Get-Content -Raw -LiteralPath $files['Original.Troops.xaml']
    foreach($prefix in 'Slot','Image','Type','Owner','Count','CurrentHealth','MaxHealth'){
        foreach($slot in 1..8){
            if($troops.SelectNodes("//*[@x:Name='ForeignTroop$prefix$slot']",$ns).Count -ne 1){throw "Missing troop control $prefix$slot"}
        }
    }
    Write-Host 'PASS 8 foreign troop slots'
    [xml]$bad='<TextBlock Text="{Binding MissingUiProperty}"/>'
    try{Confirm-Bindings $bad.DocumentElement $vm;throw 'Negative control failed'}
    catch{if($_.Exception.Message -notlike 'Missing binding *MissingUiProperty'){throw}}
    Write-Host 'PASS invalid property rejected'
}finally{if($game){$game.Dispose()};if($mod){$mod.Dispose()};$buf.Dispose();$zip.Dispose()}
