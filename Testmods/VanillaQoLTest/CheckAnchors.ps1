$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$base="$root/_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/resources/xaml/Assets/GUI"
$files=@(
    @('CastlePlanner/BepInEx/plugins/CastlePlanner_Serp','XAML/IngameUIScreens'),
    @('APIShared','XAML/IngameUIScreens'),
    @('APIShared','XAML/MainHUD'),
    @('APIShared','XAMLResources/HUD_AlliesPanel'),
    @('BugfixesAndQoL','XAML/IngameUIScreens'),
    @('BugfixesAndQoL','XAML/MainHUD'),
    @('BugfixesAndQoL','XAMLResources/HUD_MissionOver'),
    @('BugfixesAndQoL','XAMLResources/FRONT_Multiplayer'),
    @('BugfixesAndQoL','XAMLResources/FRONT_Multiplayer_AISettings'),
    @('BugfixesAndQoL','XAMLResources/HUD_Troops'))
$tested=0
foreach($file in $files){
    $path=$file[1]+'.xaml'
    [xml]$doc=Get-Content -Raw -LiteralPath "$base/$path"
    [xml]$patch=Get-Content -Raw -LiteralPath "$root/$($file[0])/Patches/Assets/GUI/$path"
    $ns=[Xml.XmlNamespaceManager]::new($doc.NameTable)
    $ns.AddNamespace('n',$doc.DocumentElement.NamespaceURI)
    $ns.AddNamespace('x','http://schemas.microsoft.com/winfx/2006/xaml')
    $ns.AddNamespace('b','http://schemas.microsoft.com/xaml/behaviors')
    foreach($op in $patch.Patch.Operation){
        if(!$op.XPath){continue}
        $nodes=$doc.SelectNodes($op.XPath,$ns)
        if(!$nodes.Count){throw "Missing anchor $path $($op.XPath)"}
        if($nodes.Count -gt 1 -and $op.XPath -notmatch 'LeftClickSelectedTroopCommand'){throw "Ambiguous anchor $path $($op.XPath)"}
        $tested++
    }
    if($path -eq 'XAMLResources/FRONT_Multiplayer.xaml'){
        if(!$doc.SelectSingleNode("//n:ListView[@Name='MapList']//n:GridViewColumnHeader[@Tag='Type']",$ns)){throw 'Missing Type header'}
    }
    if($path -eq 'XAMLResources/FRONT_Multiplayer_AISettings.xaml'){
        foreach($q in "//n:Button[@Name='MP_Clear']/parent::n:Viewbox/parent::n:Grid",
            "//n:Button[@Name='MP_OKSettings']/parent::n:Grid[@Width='880' and @Height='630']",
            "//n:RadioButton[@Name='No_Rotation']/parent::n:Grid[n:TextBlock and n:StackPanel[count(n:RadioButton)=4]]"){
            if(!$doc.SelectSingleNode($q,$ns)){throw "AI dialog layout changed $q"}
        }
    }
}
Write-Host "PASS $tested source patch anchors against Vanilla XAML, map Type header and AI host structure"
