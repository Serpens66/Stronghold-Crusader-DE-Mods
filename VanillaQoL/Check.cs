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

    static void Run() {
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
        Expect((bool)Call("Deliveries","StockAllows",50,80,30),"reserve threshold");
        Expect(!(bool)Call("Deliveries","StockAllows",50,79,30),"protect reserve");
        Expect(!(bool)Call("Deliveries","StockAllows",int.MaxValue,1,1),"stock limit");
        object[] plan = { "{\"frames\":[{\"itemType\":60,\"tilePositionOfsets\":[5050]},{\"itemType\":25,\"tilePositionOfsets\":[6070,6071]},{\"itemType\":0,\"tilePositionOfsets\":[6070]}]}",0 };
        var tiles = (System.Collections.IDictionary)Call("Blueprint","Parse",plan);
        Expect((int)plan[1] == 5050 && tiles.Contains(6071) && !tiles.Contains(6070),"blueprint origin and clear");
        int[] order = (int[])Call("MarketGoodsOrderDefinition","CreateHdOrder");
        Expect((bool)Call("MarketGoodsOrderDefinition","IsValid",order),"HD order");
        order[0] = order[1];
        Expect(!(bool)Call("MarketGoodsOrderDefinition","IsValid",order),"reject duplicates");
        Expect(Game("MainViewModel","set_TradeGoodsAmountText").IsPublic &&
            Game("MainViewModel","SetSpriteWidth3").IsPublic && Game("MainViewModel","SetSpriteWidth4").IsPublic,
            "market icons");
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
