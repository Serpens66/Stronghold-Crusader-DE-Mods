using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.Serialization;
using MonoMod.Utils;
using MonoMod.Cil;
using HarmonyLib;

class Check
{
    static Assembly mod, game;
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static Type Mod(string name) { return mod.GetType("VanillaQoL." + name, true); }
    static MethodInfo Method(string name, string method) { return Mod(name).GetMethod(method, All); }
    static object Call(string name, string method, params object[] args) { return Method(name,method).Invoke(null,args); }
    static MethodInfo Game(string type, string name) {
        return (game.GetType(type) ?? game.GetType("CrusaderDE." + type,true)).GetMethod(name, All);
    }

    static void Expect(bool ok, string name) {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static void Edit(string type, string method, string owner, string change) {
        using (var d = new DynamicMethodDefinition(Game(type,method)))
        using (var il = new ILContext(d.Definition)) {
            var edit = Method(owner, change);
            object target = edit.IsStatic ? null : FormatterServices.GetUninitializedObject(edit.DeclaringType);
            var p = edit.GetParameters();
            il.ReferenceBag = RuntimeILReferenceBag.Instance;
            il.Invoke(ctx => {
                if (p.Length == 1) edit.Invoke(target, new object[]{ctx});
                else {
                    Type callback = p[1].ParameterType;
                    var handler = owner == "CompactLobbyChatIl" ? Method("CompactLobbyChatFeature","OnRebuilt") :
                        owner == "LobbySaveLoadingIl" ? Method("LobbySaveLoadingFeature","ResolveSoloLoad") :
                        Method("WorkshopUploadLordSelectionFix","ResolveSelection");
                    Delegate instance = handler.IsStatic ? Delegate.CreateDelegate(callback,handler) :
                        Delegate.CreateDelegate(callback,FormatterServices.GetUninitializedObject(handler.DeclaringType),handler);
                    edit.Invoke(target, new object[]{ctx, instance});
                }
            });
            // Unity Mono has string.Split(string, options), desktop .NET Framework lacks it.
            bool unityOnly = d.Definition.Body.Instructions.Any(i => i.Operand != null &&
                i.Operand.ToString().Contains("System.String::Split(System.String,System.StringSplitOptions)"));
            Expect(unityOnly ? d.Definition.Body.Instructions.Count > 0 : d.Generate() != null,
                owner + (unityOnly ? " (IL only)" : ""));
        }
    }

    static void Transform(string type, string method, string owner, string change) {
        var code = PatchProcessor.GetOriginalInstructions(Game(type,method));
        var result = (IEnumerable<CodeInstruction>)Call(owner, change, code);
        Expect(result.Any(), change);
    }

    static void Match(string host,string owner,string handler) {
        var type = game.GetType(host) ?? game.GetType("CrusaderDE."+host,true);
        foreach (var arg in Method(owner,handler).GetParameters()) {
            if (!arg.Name.StartsWith("___")) continue;
            var field = type.GetField(arg.Name.Substring(3),All);
            if(field == null || field.FieldType != (arg.ParameterType.IsByRef ? arg.ParameterType.GetElementType() : arg.ParameterType))
                throw new Exception(host+"."+arg.Name);
        }
        Expect(true,owner+"."+handler+" injection fields");
    }

    static void SameMarkup(System.Xml.XmlNode model,System.Xml.XmlNode actual,int h) {
        if(model.LocalName!=actual.LocalName)throw new Exception("Element changed "+model.Name);
        Func<System.Xml.XmlNode,IEnumerable<System.Xml.XmlAttribute>> properties=
            n=>n.Attributes.Cast<System.Xml.XmlAttribute>().Where(attribute=>attribute.NamespaceURI!="http://www.w3.org/2000/xmlns/");
        if(properties(model).Count()!=properties(actual).Count())throw new Exception("Attributes changed "+model.Name);
        foreach(var attr in properties(model)){
            string ns=attr.NamespaceURI.Replace("assembly=APIShared","assembly=VanillaQoL").Replace("assembly=BugfixesAndQoL","assembly=VanillaQoL");
            string expected=attr.Value;
            if(expected.Contains(":ToolTipPresentation.AutomaticFontSize}"))expected=h==1080?"23":h==1440?"30":"45";
            if(expected.Contains(":ToolTipPresentation.AutomaticMaximumWidth}"))expected=h==1080?"780":h==1440?"1020":"1380";
            if(actual.Attributes[attr.LocalName,ns]==null || actual.Attributes[attr.LocalName,ns].Value!=expected)
                throw new Exception("Attribute changed "+model.Name+"."+attr.Name+" "+expected);
        }
        var a=model.SelectNodes("*");var b=actual.SelectNodes("*");
        if(a.Count!=b.Count || model.InnerText!=actual.InnerText)throw new Exception("Children changed "+model.Name);
        for(int i=0;i<a.Count;i++)SameMarkup(a[i],b[i],h);
    }
    static void MarkupTests() {
        var roots=new Dictionary<string,string[]> {
            {"AI",new[]{"BugfixesAndQoLAivPresetButtonHost","BugfixesAndQoLAivPresetDialog","BugfixesAndQoLAicDropdownHost",
                "BugfixesAndQoLAivSelectionListHost","BugfixesAndQoLAivHeaderPanel","BugfixesAndQoLAicHeaderPanel","BugfixesAndQoLAivSearchPanel","BugfixesAndQoLAicSearchPanel"}},
            {"Planner",new[]{"CastlePlannerBlueprintHud"}},{"Side",new[]{"APISharedHudExtrasButtonsHost"}},
            {"Saves",new[]{"BugfixesAndQoLSaveMapName","BugfixesAndQoLDeleteSaveHost"}},
            {"Lobby",new[]{"CustomLordHeaderPanel","CustomLordSearchPanel","CustomLordSortHelpPanel","CustomLordColumns","RandomLordFiltersSimple","RandomLordFiltersAdvanced"}},
            {"Score",Enumerable.Range(0,16).Select(i=>"BugfixesAndQoLTeamBadgePage"+(1+i/8)+"Row"+(1+i%8)).ToArray()},{"Ping",new[]{"SerpSendMapPing"}},{"Goods",new[]{"APISharedAllyGoodsExtensionsHost"}},{"Categories",new[]{"APISharedUnitHudCategoryHost"}},{"Troops",new[]{"ForeignTroopHudPanel"}},{"Health",new[]{"BugfixesAndQoLSelectedUnitHealthHost"}}
        };
        foreach(var file in roots)foreach(var id in file.Value)foreach(int h in new[]{1080,1440,2160}) {
            var xml=(string)Call("OriginalUi","Markup",file.Key,id,h);
            var dom=new System.Xml.XmlDocument();
            dom.LoadXml(xml);
            var original=new System.Xml.XmlDocument();
            using(var input=mod.GetManifestResourceStream("Original."+file.Key+".xaml"))original.Load(input);
            var expected=original.SelectSingleNode(id=="CustomLordColumns"?"//GridView":"//*[@*[local-name()='Name' and .='"+id+"']]");
            SameMarkup(expected,dom.DocumentElement,h);
            if(dom.DocumentElement.NamespaceURI!="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ||
               xml.Contains("assembly=APIShared") || xml.Contains("assembly=BugfixesAndQoL") || xml.Contains("apiui:ToolTipPresentation.") ||
               (id!="CustomLordColumns" && dom.DocumentElement.GetAttribute("Name","http://schemas.microsoft.com/winfx/2006/xaml")!=id))
                throw new Exception("Invalid standalone root "+id);
        }
        var originalSort=Mod("MapOriginSortKey").GetConstructors(All).Single();
        var built=originalSort.Invoke(new object[]{true,false,false,"z"});
        var local=originalSort.Invoke(new object[]{false,true,false,"a"});
        var workshop=originalSort.Invoke(new object[]{false,false,true,"b"});
        var unknown=originalSort.Invoke(new object[]{false,false,false,"A"});
        foreach(bool up in new[]{true,false}){
            Func<object,object,int> cmp=(l,r)=>(int)Call("MapOriginSortPolicy","Compare",l,r,up);
            Expect(cmp(built,local)*(up?1:-1)<0 && cmp(local,workshop)*(up?1:-1)<0 &&
                cmp(workshop,unknown)<0 && cmp(unknown,built)>0,"map origin order "+up);
        }
        Expect(true,"standalone XAML at 1080/1440/2160");
        try { Call("OriginalUi","Markup","Planner","MissingRoot",1080);throw new Exception("Missing root accepted"); }
        catch(TargetInvocationException ex){if(!(ex.InnerException is InvalidOperationException))throw;}
        Expect(true,"missing root rejected");
        var normalize=mod.GetType("CastlePlanner.CastlePlannerSettingsViewModel",true).GetMethod("Normalize",All);
        Func<double,bool,float> norm=(v,size)=>(float)normalize.Invoke(null,new object[]{v,size});
        Expect(norm(.125,true)==.13f && norm(-1,true)==.05f && norm(-1,false)==0 && norm(3,false)==1 &&
            norm(double.NaN,false)==.3f && norm(double.PositiveInfinity,true)==1,"blueprint slider limits and rounding");
    }

    static void Run() {
        MarkupTests();
        var pingType=mod.GetType("BugfixesAndQoL.MapPings.PingInput",true);
        var mouseCode=PatchProcessor.GetOriginalInstructions(Game("EditorDirector","Update"));
        var rewritten=(IEnumerable<CodeInstruction>)pingType.GetMethod("Edit",All).Invoke(null,new object[]{mouseCode});
        Expect(rewritten.Count(i=>i.operand is MethodInfo && ((MethodInfo)i.operand).DeclaringType==pingType)==10,"map ping mouse boundaries");
        var policy=mod.GetType("BugfixesAndQoL.RandomOpponentLobbyPolicy",true);
        var capacity=policy.GetMethod("TryGetMaximumAiCount",BindingFlags.Static|BindingFlags.NonPublic);
        for(int humans=1;humans<=8;humans++)for(int size=1;size<=8;size++)foreach(bool solo in new[]{true,false}){
            object[] args={8,8,size,false,solo,false,humans,0};
            bool valid=(bool)capacity.Invoke(null,args);
            if(valid!=(humans<=size) || valid && (int)args[7]!=Math.Max(0,size-humans-(!solo && humans==1?1:0)))
                throw new Exception("Invalid host capacity");
        }
        Expect(true,"128 random lobby capacity cases");
        Expect((bool)Call("BuildingOrders","MissingGround",81,81,49,1) &&
            !(bool)Call("BuildingOrders","MissingGround",81,81,49,2) &&
            (bool)Call("BuildingOrders","MissingGround",8,7,0,0) &&
            !(bool)Call("BuildingOrders","MissingGround",4,4,0,0),"ground warning thresholds");
        var render=new short[21];render[7]=62;
        Call("MapGraphics","Change",render,7,(short)60);
        Expect(render[7]==60,"brown ground token");
        Call("MapGraphics","Restore",render,true);
        Expect(render[7]==62,"render buffer restored");
        Match("HUD_Main","BuildingOrders","UpdateTooltip");
        Match("SFXManager","RadarTools","AllowVideo");
        Match("MyAudioManager","RadarTools","FilterSpeech");
        var folders = new System.Collections.Generic.Dictionary<string,string> { {"abbot_angry.webm","Lords"}, {"intro.webm","Intro"} };
        Expect((bool)Call("RadarTools","IsLordClip","ABBOT_ANGRY.bik",folders),"lord clip");
        Expect(!(bool)Call("RadarTools","IsLordClip","intro.webm",folders),"retain intro");
        Match("HUD_AlliesPanel","Deliveries","Click");
        Match("HUD_AlliesPanel","LocalControls","Amount");
        Match("GameMap","RadarTools","Refresh");
        Match("GameMap","Trails","Draw");
        Match("HUD_MissionOver","Statistics","Show");
        Match("KeyManager","LocalControls","ShiftSpeed");
        Match("FrontendMenus","Plugin","Menu");
        Match("MyAudioManager","RadarTools","Speech");
        foreach (var name in new[]{"HUD_Troops","MainHUD","FRONT_ManageTrail"})
            Expect(game.GetType("CrusaderDE."+name,true).GetConstructor(All & ~BindingFlags.Static,null,Type.EmptyTypes,null) != null,name+" constructor");
        var attributes = Mod("Plugin").GetCustomAttributesData();
        var blocked = attributes.Where(a=>a.AttributeType.Name=="BepInIncompatibility")
            .Select(a=>a.ConstructorArguments[0].Value.ToString()).ToArray();
        foreach(var name in new[]{"000shcdese","APIShared_Serp","SerpsMods_Serp"})
            Expect(blocked.Contains(name),"metadata conflict "+name);
        var preset = Activator.CreateInstance(mod.GetType("BugfixesAndQoL.AivAicPresetDefinition",true),true);
        var list = (System.Collections.IList)preset.GetType().GetProperty("Aivs").GetValue(preset,null);
        for(int count=0;count<=10;count++) {
            foreach(int limit in new[]{1,8})
                Expect((bool)Call("LordChoices+Presets","Protected",preset,limit)==(count>limit),"protect "+count+"/"+limit);
            list.Add(Activator.CreateInstance(mod.GetType("BugfixesAndQoL.AivAicAssetReference",true),true));
        }
        Expect(!attributes.Any(a=>a.AttributeType.Name=="BepInDependency"),"no required plugins");
        Expect((int)Call("LocalControls","Adjust", -1, 25, false, false, true) == 5, "ctrl");
        Expect((int)Call("LocalControls","Adjust", 10, 100, false, true, false) == 510, "shift");
        Expect((int)Call("LocalControls","Adjust", 3, 5, true, true, false) == 0, "floor");
        Expect((int)Call("LocalControls","Adjust", int.MaxValue, 500, false, true, false) == int.MaxValue, "limit");
        Expect((string)Call("TimerCountdownPolicy","FormatTicks",2401L) == "1:01", "clock");
        Expect((float)Call("ResolutionAwareZoomPolicy","GetResolutionScale",2160)==2f,"4K");
        Expect(!(bool)Call("LobbySaveLoadingPolicy","IsNormalMultiplayer",false,true,false),"coop excluded");
        Expect((int)Call("TeamRows","ResolveStatisticsTeamShield",1,new int[]{0,3,0,0,0,0,0,0,0}) == 3,"shield");
        foreach (var name in new[]{"MapOriginSortHook","AutoTradeSellZeroHook","VanillaMapEditorHook","MinimapInputFeature","ResolutionAwareZoomHook"}) {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(Mod(name).TypeHandle);
            Expect(true, name+" field contracts");
        }
        foreach (int value in new[]{39,40,59,60}) {
            object[] popup = {41,129,value};
            Call("Presentation","Mask",popup);
            Expect((int)popup[1] == (value==39 ? 130 : value==60 ? 128 : 129),"popularity "+value);
        }
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string original = Path.Combine(root,"builtIn","Example.map");
        Expect((string)Call("VanillaMapEditorPolicy","ResolveProtectedSavePath",original,
            Path.Combine(root,"builtIn"),Path.Combine(root,"personal"),true,true) ==
            Path.Combine(root,"personal","Example.map"),"redirect original");
        Expect(!(bool)Call("TrailDeletionPolicy","TryResolve","..",root,false,root,null),"reject parent");
        Expect(!(bool)Call("SaveDeletionPolicy","TryResolveDeletableSavePath",Path.Combine(root,"a.sav"),
            Path.Combine(root,"other"),false,new Func<string,bool>(File.Exists),null),"reject foreign save");
        Expect((bool)Call("Deliveries","StockAllows",32767,50000,0) &&
            !(bool)Call("Deliveries","StockAllows",32768,50000,0),"gift text short boundary");
        Expect((bool)Call("Deliveries","StockAllows",50,80,30),"reserve threshold");
        Expect(!(bool)Call("Deliveries","StockAllows",50,79,30),"protect reserve");
        Expect(!(bool)Call("Deliveries","StockAllows",int.MaxValue,1,1),"stock limit");
        object[] plan = { "{\"frames\":[{\"itemType\":60,\"tilePositionOfsets\":[5050]},{\"itemType\":25,\"tilePositionOfsets\":[6070,6071]},{\"itemType\":0,\"tilePositionOfsets\":[6070]}]}",0 };
        var tiles = (System.Collections.IDictionary)Call("Blueprint","Parse",plan);
        Expect((int)plan[1] == 5050 && tiles.Contains(6071) && !tiles.Contains(6070),"blueprint origin and clear");
        foreach(string name in new[]{"clip.webm","clip.webm*","clip.webm**","file:///D:/Video/clip.webm"})
        {
            var uri=new Uri(name,UriKind.RelativeOrAbsolute);
            var fixedUri=(Uri)Call("RadarTools","NonLooping",uri);
            Expect(fixedUri.IsAbsoluteUri==uri.IsAbsoluteUri && fixedUri.OriginalString==(name.EndsWith("*")?name:name+"**"),"movie "+name);
        }
        var append=mod.GetType("BugfixesAndQoL.MapPings.PingRuntime",true).GetMethod("AppendCoordinates",All);
        Expect((string)append.Invoke(null,new object[]{"Here",15,799,0})=="Here [799, 0]","ping draft");
        Expect((string)append.Invoke(null,new object[]{"Here",7,799,0})=="Here","do not truncate chat");
        Expect((string)append.Invoke(null,new object[]{"Here",0,800,0})=="Here","invalid chat coordinate");
        var rankingCode=PatchProcessor.GetOriginalInstructions(Game("HUD_MeritPanel","populateList"));
        var emitter=new System.Reflection.Emit.DynamicMethod("ranking",typeof(void),Type.EmptyTypes).GetILGenerator();
        var changedRanking=(IEnumerable<CodeInstruction>)Call("AlliesPip","Ranking",rankingCode,emitter);
        Expect(changedRanking.Count(x=>x.Calls(Method("AlliesPip","ReadRanking")))==1,"one ranking sample");
        try { Call("AlliesPip","Ranking",changedRanking,emitter); throw new Exception("accepted modified ranking"); }
        catch(TargetInvocationException ex){Expect(ex.InnerException is InvalidOperationException,"ranking mismatch");}
        foreach(bool reduced in new[]{true,false})
        {
            int radius=reduced?15:30;
            var near=(Func<int,int,bool,bool>)Delegate.CreateDelegate(typeof(Func<int,int,bool,bool>),Method("WorldView","Near"));
            for(int dx=-32;dx<=32;dx++)for(int dy=-32;dy<=32;dy++)
                if(near(dx,dy,reduced)!=(Math.Sqrt(dx*dx+dy*dy)<radius))throw new Exception("enemy range");
            Expect(true,"enemy radius "+radius);
        }
        var mapperType=game.GetType("Enums+eMappers",true);
        var frame=mod.GetType("BugfixesAndQoL.AreaConstruction.NativePlacement",true).GetMethod("Frame",All);
        var supported=new HashSet<int>();
        foreach(object tool in Enum.GetValues(mapperType))
            if((bool)Call("BuildingOrders","Supported",tool) && supported.Add(Convert.ToInt32(tool)) && tool.ToString()!="MAPPER_HOVEL")
                Expect((int)frame.Invoke(null,new object[]{tool,1})>0,"ghost "+tool);
        Console.WriteLine("Supported mappers "+supported.Count);
        foreach(string value in new[]{"MAPPER_GARDEN12","MAPPER_CHURCH3","MAPPER_QUARRY"})
            Expect((bool)Call("BuildingOrders","Supported",Enum.Parse(mapperType,value))==(value!="MAPPER_QUARRY"),value);
        Expect((bool)Call("RadarTools","LordSection",221) && !(bool)Call("RadarTools","LordSection",222),"speech scope");
        var refusal=mod.GetType("BugfixesAndQoL.SpriteSheetMergePolicy",true).GetMethod("Refusal");
        foreach(int mb in new[]{8191,8192})
            Expect((refusal.Invoke(null,new object[]{Enum.Parse(refusal.GetParameters()[0].ParameterType,"Automatic"),mb})==null)==(mb>=8192),"atlas threshold "+mb);
        int[] order = (int[])Call("MarketGoodsOrderDefinition","CreateHdOrder");
        Expect((bool)Call("MarketGoodsOrderDefinition","IsValid",order),"HD order");
        order[0] = order[1];
        Expect(!(bool)Call("MarketGoodsOrderDefinition","IsValid",order),"reject duplicates");
        Expect(Game("MainViewModel","set_TradeGoodsAmountText").IsPublic &&
            Game("MainViewModel","SetSpriteWidth3").IsPublic && Game("MainViewModel","SetSpriteWidth4").IsPublic,
            "market icons");
        Transform("FatControler","NoesisGUIUpdateChecksInGame","Market","Icons");
        Transform("MainViewModel","ButtonCycleTradeGoodsType","Market","Clicks");
        Call("StartupUiReadinessGuardHook","ValidateUiMemberContracts");
        Call("StartupUiReadinessGuardIlContract","ValidateVulnerableRadarScrollMap",Call("StartupUiReadinessGuardHook","FindRadarScrollMapMethod"));
        Edit("FatControler","Update","StartupUiReadinessGuardHook","PatchUiUpdateReadinessBranch");
        Edit("EditorDirector","Update","PlacementCancelMoveSuppressionFeature","PatchRightClickBranch");
        Edit("FRONT_Multiplayer","Update","LobbySaveLoadingIl","Patch");
        Edit("FRONT_Multiplayer","refreshLobbyChat","CompactLobbyChatIl","Patch");
        Edit("FRONT_EditorSetup","ButtonClicked","WorkshopUploadLordSelectionIl","Patch");
        Transform("Director","SetEngineFrameRate","LocalControls","SpeedLimits");
        Transform("HUD_Troops","SetupSelectedTroops","TroopPanelPageCountFix","TransformPageMarkers");
    }

    static void PresetRoundTrip() {
        var dir=Path.Combine(Path.GetTempPath(),"VQ-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try {
            var path=Path.Combine(dir,"AivAicPresets.json");
            var type=mod.GetType("BugfixesAndQoL.AivAicPresetStore",true);
            var log=Activator.CreateInstance(type.GetConstructors()[0].GetParameters()[0].ParameterType,"PresetCheck");
            Func<object> read=()=>Activator.CreateInstance(type,new object[]{log,path,null});
            var source=read();
            var slot=game.GetType("CrusaderDE.FRONT_Multiplayer+MPAIVInfo",true);
            var castle=game.GetType("CustomisationFileManager+CustomAIV",true);
            var brain=game.GetType("CustomisationFileManager+CustomLordConfig",true);
            var ai=Activator.CreateInstance(brain);
            brain.GetField("name").SetValue(ai,"owner");
            brain.GetField("checksum").SetValue(ai,250UL);
            brain.GetField("path").SetValue(ai,dir);
            var item=Activator.CreateInstance(slot);
            slot.GetField("lordName").SetValue(item,"owner");
            slot.GetField("lordType").SetValue(item,29);
            slot.GetField("rotation").SetValue(item,2);
            slot.GetField("builtInLord").SetValue(item,false);
            slot.GetField("lordConfig").SetValue(item,ai);
            var all=(System.Collections.IList)Activator.CreateInstance(slot.GetField("aivs").FieldType);
            for(int i=1;i<=10;i++){
                var a=Activator.CreateInstance(castle);
                castle.GetField("AIVName").SetValue(a,"Keep "+i);
                castle.GetField("path").SetValue(a,dir);
                castle.GetField("checksum").SetValue(a,(ulong)i);
                var data=castle.GetField("data");
                data.SetValue(a,Array.CreateInstance(data.FieldType.GetElementType(),1));
                all.Add(a);
            }
            slot.GetField("aivs").SetValue(item,all);
            var key="custom:owner";
            type.GetMethod("Save").Invoke(source,new object[]{key,"Wide",item});
            foreach(var limit in new[]{1,8}){
                object store=Call("LordChoices+Presets","ReadLibrary",log,path);
                var wide=type.GetMethod("Find").Invoke(store,new object[]{key," wide "});
                var dest=Activator.CreateInstance(slot);
                slot.GetField("lordName").SetValue(dest,"owner");
                slot.GetField("lordType").SetValue(dest,29);
                slot.GetField("aivs").SetValue(dest,Activator.CreateInstance(all.GetType()));
                type.GetMethod("Apply").Invoke(store,new object[]{wide,dest,all,TypedArray(brain,ai),limit});
                var result=(System.Collections.IList)slot.GetField("aivs").GetValue(dest);
                Expect(result.Count==limit && result[limit-1]==all[limit-1] && slot.GetField("lordConfig").GetValue(dest)==ai,"preset apply "+limit);
                var missing=Activator.CreateInstance(slot);
                slot.GetField("lordName").SetValue(missing,"owner");
                slot.GetField("lordType").SetValue(missing,29);
                slot.GetField("aivs").SetValue(missing,Activator.CreateInstance(all.GetType()));
                var partial=(System.Collections.IList)Activator.CreateInstance(all.GetType());
                for(int j=1;j<all.Count;j++)partial.Add(all[j]);
                try{
                    type.GetMethod("Apply").Invoke(store,new object[]{wide,dest,partial,Array.CreateInstance(brain,0),limit});
                    throw new Exception("Invalid custom lord accepted without any AIC");
                }catch(System.Reflection.TargetInvocationException ex){
                    Expect(ex.InnerException is InvalidOperationException &&
                        slot.GetField("lordConfig").GetValue(dest)==ai &&
                        ((System.Collections.IList)slot.GetField("aivs").GetValue(dest))[0]==all[0],
                        "no valid package AI leaves selection intact "+limit);
                }
                var replacement=Activator.CreateInstance(brain);
                brain.GetField("name").SetValue(replacement,"otherAI");
                brain.GetField("checksum").SetValue(replacement,251UL);
                brain.GetField("path").SetValue(replacement,dir);
                var report=type.GetMethod("Apply").Invoke(store,new object[]{wide,missing,partial,TypedArray(brain,replacement),limit});
                var available=(System.Collections.IList)slot.GetField("aivs").GetValue(missing);
                Expect(available.Count==limit && Enumerable.Range(0,limit).All(j=>available[j]==all[j+1]) &&
                    (int)report.GetType().GetProperty("MissingAivs").GetValue(report,null)==1 &&
                    (int)report.GetType().GetProperty("TruncatedAivs").GetValue(report,null)==9-limit &&
                    (bool)report.GetType().GetProperty("MissingAic").GetValue(report,null) &&
                    !(bool)slot.GetField("builtInLord").GetValue(missing) && slot.GetField("lordConfig").GetValue(missing)==replacement,
                    "first available castles and package fallback for missing AI "+limit);
                var before=File.ReadAllBytes(path);
                Expect(!(bool)Call("LordChoices+Presets","SaveLimited",store,key,"WIDE",dest,limit,wide) &&
                    before.SequenceEqual(File.ReadAllBytes(path)),"no overwrite even confirmed "+limit);
                Expect((bool)Call("LordChoices+Presets","SaveLimited",store,key,"Copy "+limit,dest,limit,null),"save under new name "+limit);
                var stale=type.GetMethod("Find").Invoke(read(),new object[]{key,"Copy "+limit});
                stale.GetType().GetProperty("Rotation").SetValue(stale,99,null);
                var saved=File.ReadAllBytes(path);
                Expect(!(bool)Call("LordChoices+Presets","SaveLimited",read(),key,"Copy "+limit,dest,limit,stale) &&
                    saved.SequenceEqual(File.ReadAllBytes(path)),"stale confirmation with same timestamp "+limit);
                slot.GetField("lordName").SetValue(dest,"other");
                Expect(!(bool)Call("LordChoices+Presets","SaveLimited",read(),key,"Wrong lord",dest,limit,null),"reject wrong lord "+limit);
                wide=type.GetMethod("Find").Invoke(read(),new object[]{key,"Wide"});
                var rows=(System.Collections.IList)wide.GetType().GetProperty("Aivs").GetValue(wide,null);
                Expect(rows.Count==10 && Enumerable.Range(0,10).All(i=>(string)rows[i].GetType().GetProperty("Name").GetValue(rows[i],null)=="Keep "+(i+1)) &&
                    (int)wide.GetType().GetProperty("Rotation").GetValue(wide,null)==2 && wide.GetType().GetProperty("Aic").GetValue(wide,null)!=null,"original intact "+limit);
            }
            var invalid=Path.Combine(dir,"invalid.json");
            foreach(string contents in new[]{"{","{}", "{\"version\":2,\"lords\":{}}",
                "{\"version\":1,\"lords\":{\"custom:owner\":[{\"aivs\":["+string.Join(",",Enumerable.Repeat("{}",51))+"]}]}}"}){
                File.WriteAllText(invalid,contents);
                try{Call("LordChoices+Presets","ReadLibrary",log,invalid);throw new Exception("Invalid library accepted");}
                catch(TargetInvocationException ex){if(!(ex.InnerException is InvalidDataException || ex.InnerException is FormatException || ex.InnerException is ArgumentException))throw;}
                Expect(File.ReadAllText(invalid)==contents,"invalid library untouched");
            }
        }finally{
            foreach(var file in Directory.GetFiles(dir))File.Delete(file);
            Directory.Delete(dir);
        }
    }
    static Array TypedArray(Type element,object item) {
        var array=Array.CreateInstance(element,1);array.SetValue(item,0);return array;
    }
    static int Main(string[] args) {
        AppDomain.CurrentDomain.AssemblyResolve += (s,e) => {
            string name = new AssemblyName(e.Name).Name + ".dll";
            foreach (var dir in args.Skip(1).Take(2)) {
                string file = Path.Combine(dir,name);
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        try {
            mod = Assembly.LoadFrom(args[0]);
            game = Assembly.LoadFrom(Path.Combine(args[1],"Assembly-CSharp.dll"));
            Run();
            PresetRoundTrip();
            if (args.Length == 4) {
                int count = 0;
                foreach (var path in Directory.GetFiles(args[3],"*.aivjson", SearchOption.AllDirectories)) {
                    if (!(bool)Call("Blueprint","IsPlanFile",path)) { Console.WriteLine("Excluded non-plan file"); continue; }
                    object[] sample = { File.ReadAllText(path),0 };
                    try {
                        var cells = (System.Collections.IDictionary)Call("Blueprint","Parse",sample);
                        if (cells.Count > 0) count++;
                    } catch(Exception e) { Console.WriteLine("Skipped: " + e.GetBaseException().Message); }
                }
                Console.WriteLine("Parsed custom AIVs: " + count);
            }
            return 0;
        } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
