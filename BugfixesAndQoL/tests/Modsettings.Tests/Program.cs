using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using System.Xml;

// Executes real production predicates from the built DLL. Unity/Noesis constructors and
// hook installation are external boundaries and are intentionally not invoked here.
internal static partial class Program
{
    private static Assembly mod;
    private static Type modelType;
    private static int checks;
    private const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    private static void Check(bool value,string label) { checks++;if(!value)throw new Exception(label); }
    private static object Model(bool h,bool c,string option,bool value)
    {
        object vm=FormatterServices.GetUninitializedObject(modelType);
        Set(vm,"EnableMod",h);Set(vm,"EnableClientFeatures",c);if(option!=null)Set(vm,option,value);return vm;
    }
    private static void Set(object vm,string property,object value)
    {
        string field=char.ToLowerInvariant(property[0])+property.Substring(1);
        FieldInfo f=modelType.GetField(field,All);Check(f!=null,"production backing field exists: "+property);
        if(f.FieldType==typeof(bool)||f.FieldType==typeof(int))f.SetValue(vm,value);
        else f.SetValue(vm,Activator.CreateInstance(f.FieldType,All,null,new object[]{value,null},null));
    }
    private static object Feature(string name,object vm)
    {
        Type type=mod.GetType("BugfixesAndQoL."+name,true);
        object feature=FormatterServices.GetUninitializedObject(type);
        type.GetField("settings",All).SetValue(feature,vm);return feature;
    }
    private static bool Bool(object feature,string member)
    {
        PropertyInfo p=feature.GetType().GetProperty(member,All);
        return p!=null?(bool)p.GetValue(feature,null):(bool)feature.GetType().GetMethod(member,All).Invoke(feature,null);
    }
    private static void Matrix(string feature,string member,string option,bool host)
    {
        // Explicit product truth tables, ordered H/C/O. They expose the original H=false,C=true defect.
        bool[] client={false,false,false,true,false,false,false,true};
        bool[] server={false,false,false,false,false,true,false,true};
        int index=0;
        foreach(bool h in new[]{false,true})foreach(bool c in new[]{false,true})foreach(bool o in new[]{false,true})
        {
            object vm=Model(h,c,option,o);
            Check(Bool(Feature(feature,vm),member)==(host?server:client)[index++],feature+" "+member+" H="+h+",C="+c+",O="+o);
        }
    }

    private static void LocalAutosaveFileTests()
    {
        MethodInfo write = mod.GetType("BugfixesAndQoL.LocalAutosaveRuntime", true)
            .GetMethod("WriteSaveFile", All);
        string directory = Path.Combine(Path.GetTempPath(), "shcde-autosave-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string local = Path.Combine(directory, "Autosave - Singleplayer.sav");
        string multiplayer = Path.Combine(directory, "autosave.msv");

        byte[] SaveFrame(byte value, bool archive = false)
        {
            using (var bytes = new MemoryStream())
            using (var writer = new BinaryWriter(bytes))
            {
                writer.Write(0xFFFFFFFEu);
                for (int block = 0; block < 6; block++) writer.Write(0);
                writer.Write(4036);
                writer.Write(1); // Declared native payload length.
                writer.Write(1); // One section.
                writer.Write(new byte[4036 - 3 * sizeof(int)]);
                writer.Write(value);
                if (archive)
                {
                    writer.Write(0x06054B50u);
                    writer.Write(new byte[18]); // Valid empty ZIP, with no comment.
                }
                return bytes.ToArray();
            }
        }

        void Save(byte[] contents, bool complete)
        {
            write.Invoke(null, new object[] { directory, (Func<string, bool>)(path =>
            {
                Check(Path.GetDirectoryName(path) != directory && Path.GetExtension(path) == ".sav",
                    "game writes a staged save outside the visible save listing");
                File.WriteAllBytes(path, contents);
                return complete;
            }) });
        }

        try
        {
            File.WriteAllText(multiplayer, "online");
            byte[] first = SaveFrame(1);
            byte[] second = SaveFrame(2, archive: true);
            Save(first, true);
            Check(File.ReadAllBytes(local).SequenceEqual(first), "first autosave is published");
            bool published = (bool)write.Invoke(null, new object[] { directory, (Func<string, bool>)(_ => false) });
            Check(!published && File.ReadAllBytes(local).SequenceEqual(first),
                "a refusal before writing can be retried without changing the previous save");

            foreach (var failure in new[]
            {
                (Contents: new byte[] { 1 }, Complete: false),
                (Contents: Array.Empty<byte>(), Complete: true),
                (Contents: first.Take(first.Length - 1).ToArray(), Complete: true),
                (Contents: second.Where((_, index) => index != first.Length - 1).ToArray(), Complete: true),
                (Contents: second.Take(second.Length - 1).ToArray(), Complete: true),
            })
            {
                try
                {
                    Save(failure.Contents, failure.Complete);
                    throw new Exception("incomplete save was accepted");
                }
                catch (TargetInvocationException error) when (error.InnerException is IOException)
                {
                    Check(File.ReadAllBytes(local).SequenceEqual(first), "failed writer preserves previous autosave");
                }
            }

            Save(second, true);
            Check(File.ReadAllBytes(local).SequenceEqual(second), "successful writer replaces previous autosave");
            Check(File.ReadAllText(multiplayer) == "online", "separate multiplayer autosave is preserved");
            Check(Directory.GetFiles(directory, "*.sav", SearchOption.AllDirectories).Length == 1,
                "only the completed local autosave remains");
            Check(Directory.GetDirectories(directory).Length == 0, "staging directories are removed");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void PeaceTimeWildlifeRuleTests()
    {
        var type = mod.GetType("BugfixesAndQoL.VanillaPeaceTimeGameplayPatch", true);
        var rules = (Array)type.GetField("WildlifeRules", All).GetValue(null);
        var actual = new HashSet<(string Species, int Player)>();
        foreach (object rule in rules)
        {
            Type ruleType = rule.GetType();
            object attacker = ruleType.GetProperty("Attacker").GetValue(rule);
            object target = ruleType.GetProperty("Target").GetValue(rule);
            Type selectorType = attacker.GetType();
            PropertyInfo playerId = selectorType.GetProperty("PlayerId");
            PropertyInfo unitType = selectorType.GetProperty("UnitType");
            PropertyInfo globalId = selectorType.GetProperty("GlobalId");
            Check(!(bool)ruleType.GetProperty("Bidirectional").GetValue(rule) &&
                ruleType.GetProperty("Condition").GetValue(rule).ToString() == "WhilePeaceTimeActive" &&
                playerId.GetValue(attacker) == null && globalId.GetValue(attacker) == null &&
                unitType.GetValue(target) == null && globalId.GetValue(target) == null,
                "wildlife rule has the original direction, native condition and selector scope");
            Check(actual.Add((unitType.GetValue(attacker).ToString(), (int)playerId.GetValue(target))),
                "wildlife rule covers a unique species and player slot");
        }
        string[] predators = { "CHIMP_TYPE_LION", "CHIMP_TYPE_HYENA", "CHIMP_TYPE_CROCODILE" };
        Check(actual.SetEquals(predators.SelectMany(predator => Enumerable.Range(1, 8)
            .Select(player => (predator, player)))), "wildlife rule covers all and only the audited predators and slots 1..8");
    }

    private static void SiegeCoordinationTests()
    {
        Type logistics = mod.GetType("BugfixesAndQoL.AiCastleLogistics", true);
        var affinity = (Func<uint,uint,uint>)Delegate.CreateDelegate(typeof(Func<uint,uint,uint>),
            logistics.GetMethod("Affinity", All));
        var distance = (Func<int,int,int>)Delegate.CreateDelegate(typeof(Func<int,int,int>),
            logistics.GetMethod("RangeDistance", All));
        Check(distance(0,0)==0 && distance(-73,0)==73 && distance(0,74)==74, "siege range boundary");
        Check(distance(50,-50)==70 && distance(-20,60)==distance(60,20), "siege diagonal");
        uint[] targets = { 101, 202, 303, 404 };
        var hits = new HashSet<uint>();
        for (uint engine=1; engine<=256; engine++)
        {
            uint current=engine;
            Func<uint,uint> rank = roof => affinity(current,roof);
            uint first = targets.OrderByDescending(rank).First();
            hits.Add(first);
            foreach (uint lost in targets)
            {
                uint next = targets.Where(t => t!=lost).OrderByDescending(rank).First();
                Check(next!=lost && (lost==first || first==next), "only affected engine retargets");
            }
        }
        Check(hits.Count==targets.Length, "siege fire distributed");
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--peace-policy-only")
            {
                PeaceTimeCivilianPolicyTests();
                PeaceTimeCivilianRuntimeTests();
                Console.WriteLine("PASS: peace-time civilian policy checks: " + checks);
                return 0;
            }
            string workspace=Path.GetFullPath(args[0]), dll=Path.GetFullPath(args[1]);
            string game=@"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";
            string api=args.Length>2?args[2]:Environment.GetEnvironmentVariable("API_SHARED_DIR");
            string[] dirs={Path.GetDirectoryName(dll),api,Path.Combine(workspace,"APIShared/BepInEx/plugins/APIShared_Serp"),Path.Combine(game,"BepInEx/plugins/000shcdese"),Path.Combine(game,"BepInEx/core"),Path.Combine(game,"Stronghold Crusader Definitive Edition_Data/Managed")};
            var byteLoaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
            AppDomain.CurrentDomain.AssemblyResolve+=(_,e)=>
            {
                string name=new AssemblyName(e.Name).Name+".dll";
                // The explicit BepInEx reference can retain Windows download-zone metadata.
                // Keep game/Noesis load-context identity; do not change installed files.
                foreach (string dir in dirs)
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    string path = Path.Combine(dir, name);
                    if (!File.Exists(path)) continue;
                    if (name != "BepInEx.dll" && name != "0Harmony.dll" && !name.StartsWith("Mono.", StringComparison.Ordinal) &&
                        !name.StartsWith("MonoMod.", StringComparison.Ordinal)) return Assembly.LoadFrom(path);
                    // The test runner and production DLL must share the exact Cecil/MonoMod type identities.
                    if (!byteLoaded.TryGetValue(path, out Assembly loaded))
                        byteLoaded.Add(path, loaded = Assembly.Load(File.ReadAllBytes(path)));
                    return loaded;
                }
                return null;
            };
            mod=Assembly.LoadFrom(dll);modelType=mod.GetType("BugfixesAndQoL.BugfixesAndQoLViewModel",true);
            SiegeCoordinationTests();
            if (args.Length > 3 && args[3] == "--map-ping-routing-only")
            {
                MapPingRoutingTests();
                Console.WriteLine("PASS: map ping recipient resolution and pre-Steam routing: " + checks);
                return 0;
            }
            if (args.Length > 3 && args[3] == "--ai-market-only")
            {
                AiMarketSettingsTests(workspace);
                Console.WriteLine("PASS: production AI market settings, authority, reset, UI and activation matrix: " + checks);
                return 0;
            }
            if (args.Length > 3 && args[3] == "--settings-metadata-only")
            {
                Metadata(workspace);
                SettingsPresentationTests(workspace);
                Snake2AivSelectionTests(game);
                Console.WriteLine("PASS: production settings metadata, defaults, reset, report slots and UI: " + checks);
                return 0;
            }
            if (args.Length > 3 && args[3] == "--preplaced-economy")
            {
                PreplacedEconomyTests();
                Console.WriteLine("PASS: preplaced economy record checks: " + checks);
                return 0;
            }
            LocalAutosaveFileTests();
            LocalAutosaveSchedulingTests();
            LocalAutosaveLobbyChoiceTests();
            if (args.Length > 3 && args[3] == "--local-autosave-only")
            {
                Console.WriteLine("PASS: local autosave file checks: " + checks);
                return 0;
            }
            PreplacedEconomyTests();
            FixesSuppressMessagesSyncTests(game);
            object presetModel = FormatterServices.GetUninitializedObject(modelType);
            var retired = modelType.GetMethod("IsRetiredPresetProperty", All);
            foreach (string key in new[] { "EnableSpectatorPerspective", "EnableEliminatedPlayersBecomeSpectators" })
                Check((bool)retired.Invoke(presetModel, new object[] { key }), "known removed spectator preference is retired: " + key);
            Check(!(bool)retired.Invoke(presetModel, new object[] { "UnknownSpectatorPreference" }), "unknown properties still fail preset validation");
            string manifest=File.ReadAllText(Path.Combine(workspace,"BugfixesAndQoL/info.json"));
            string version=System.Text.RegularExpressions.Regex.Match(manifest,"\"Version\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            Check(mod.GetName().Version.ToString()==version+".0","built assembly version matches manifest");
            var versionInfo=System.Diagnostics.FileVersionInfo.GetVersionInfo(dll);
            Check(versionInfo.FileVersion==version+".0" && versionInfo.ProductVersion==version,"built file/informational versions match manifest");
            AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve+=(_,e)=>
            {
                string name=new AssemblyName(e.Name).Name+".dll";
                foreach(string dir in dirs){if(string.IsNullOrWhiteSpace(dir))continue;string path=Path.Combine(dir,name);if(File.Exists(path))return Assembly.ReflectionOnlyLoad(File.ReadAllBytes(path));}
                return Assembly.ReflectionOnlyLoad(e.Name);
            };
            // Read plugin metadata without loading its Unity/BepInEx base class for execution.
            var metadata=Assembly.ReflectionOnlyLoad(File.ReadAllBytes(dll));
            Check((string)metadata.GetType("BugfixesAndQoL.BugfixesAndQoLPlugin").GetField("PluginVersion",All).GetRawConstantValue()==version,"plugin version matches package manifest");
            foreach(var test in new[]{
                new[]{"CompactLobbyChatFeature","IsActive","EnableCompactLobbyChat"},
                new[]{"LobbyYellowContrastFeature","IsActive","ImproveYellowLobbyContrast"},
                new[]{"DamagedHealthBarsRuntime","FeatureEnabled","EnableDamagedHealthBars"},
                new[]{"NotificationSkipFeature","Enabled","EnableCompleteNotificationSkipOnClick"},
                new[]{"NotificationLastFrameFeature","Enabled","EnableNotificationLastFrame"},
                new[]{"VanillaMapEditorHook","FeatureEnabled","ShowLoadSaveDialogControls"},
                new[]{"TrailDeletionViewModel","Enabled","ShowLoadSaveDialogControls"},
                new[]{"CustomLordListEnhancementHook","IsActive","EnableLordAndMapListEnhancements"},
                new[]{"MapOriginSortHook","IsActive","EnableLordAndMapListEnhancements"},
                new[]{"AiCastleSettingsListEnhancementHook","PresentationEnabled","EnableLordAndMapListEnhancements"},
                new[]{"BugfixesAndQoLRuntime","MissingMapRecoveryEnabled","EnableMissingMapSaveRecovery"}})
                Matrix(test[0],test[1],test[2],false);
            foreach(var test in new[]{
                new[]{"AiCastleSettingsListEnhancementHook","HostEnhancementsEnabled","EnableCustomLordListEnhancements"},
                new[]{"CoopCustomLordSelectionFeature","EnhancementsEnabled","EnableCustomLordListEnhancements"},
                new[]{"MultiplayerAivSyncRuntime","IsFeatureActive","EnableCustomLordListEnhancements"},
                new[]{"SkirmishGameOptionsRuntime","Enabled","ShowMpAdvancedSettingsInSingleplayer"},
                new[]{"NoDogsNativePatch","DesiredEnabled","ShowMpAdvancedSettingsInSingleplayer"},
                new[]{"VanillaPeaceTimeGameplayPatch","DesiredEnabled","EnablePeaceTimeGameplayFixes"},
                new[]{"PeaceTimeCivilianProximityFeature","DesiredEnabled","EnablePeaceTimeCivilianProximityReduction"},
                new[]{"AbruptHostMigrationFix","StartupStateFixEnabled","EnableMultiplayerStartupStateFix"}})
                Matrix(test[0],test[1],test[2],true);
            PeaceTimeWildlifeRuleTests();
            Matrix("SkirmishAiSelectionMemoryHook","RandomEnhancementsEnabled","EnableRandomOpponentSelectionEnhancements",true);
            foreach(bool h in new[]{false,true})foreach(bool c in new[]{false,true})foreach(bool option in new[]{false,true})
            {
                object runtime=Feature("SkirmishGameOptionsRuntime",Model(h,c,"EnablePeaceTimeGameplayFixes",option));
                runtime.GetType().GetField("peaceTimeNativeAvailable",All).SetValue(runtime,true);
                Check(Bool(runtime,"PeaceAvailable")== (h&&option),"actual dialog capability follows independent peace option");
                runtime.GetType().GetField("peaceTimeNativeAvailable",All).SetValue(runtime,false);
                Check(!Bool(runtime,"PeaceAvailable"),"failed native capability never exposes a usable peace setting");
            }
            foreach(bool h in new[]{false,true})foreach(bool c in new[]{false,true})
                Check(Bool(Feature("StatisticsTeamBadges",Model(h,c,null,false)),"StatisticsTeamBadgesEnabled")==c,"real independent badge snapshot gate");
            foreach(bool h in new[]{false,true})foreach(bool c in new[]{false,true})foreach(bool selection in new[]{false,true})foreach(bool presentation in new[]{false,true})
            {
                object vm=Model(h,c,"EnableCustomLordListEnhancements",selection);Set(vm,"EnableLordAndMapListEnhancements",presentation);
                object dialog=Feature("AiCastleSettingsListEnhancementHook",vm);
                Check(Bool(dialog,"IsActive")==((h&&selection)||(c&&presentation)),"both independent AI-settings consumers remain operable");
                if(h&&selection)
                    Check((int)dialog.GetType().GetMethod("GetActiveAivLimit",All).Invoke(dialog,new object[]{null})==50,"personal display off preserves the allowed host candidate capacity");
            }
            Type treeRuntime = mod.GetType("BugfixesAndQoL.TreeBlightDecay.FixRuntime", true);
            treeRuntime.GetMethod("ValidateLayout", All).Invoke(null, null);
            var treeGate = treeRuntime.GetMethod("IsEnabled", All);
            foreach(bool host in new[]{false,true}) foreach(bool option in new[]{false,true})
                Check((bool)treeGate.Invoke(null,new object[]{host,option}) == (host && option), "tree decay uses host activation and synchronized option");
            IntPtr treeState = System.Runtime.InteropServices.Marshal.AllocHGlobal(32);
            try
            {
                object tree = FormatterServices.GetUninitializedObject(treeRuntime);
                treeRuntime.GetField("state", All).SetValue(tree, treeState);
                foreach(bool ready in new[]{false,true}) foreach(bool host in new[]{false,true}) foreach(bool option in new[]{false,true})
                {
                    treeRuntime.GetField("ready", All).SetValue(tree, ready);
                    treeRuntime.GetMethod("SetEnabled", All).Invoke(tree, new object[]{host,option});
                    Check(System.Runtime.InteropServices.Marshal.ReadInt32(treeState) == (ready && host && option ? 1 : 0),
                        "tree decay native flag cannot activate after failed validation");
                }
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(treeState); }
            Type lordRuntime = mod.GetType("BugfixesAndQoL.LordTeleportGuard.LordTeleportGuardRuntime", true);
            // Construct the real SDK policy handle against private fixture memory, without installing
            // a native game hook. This observes the production BQoL gate's publication boundary.
            FieldInfo lordPolicyField = lordRuntime.GetField("policy", All);
            Assembly relocationApi = lordPolicyField.FieldType.Assembly;
            Type registryType = relocationApi.GetType("APIShared.Units.UnitRelocationPolicies", true);
            Type contextType = relocationApi.GetType("APIShared.Units.UnitRelocationContext", true);
            IntPtr lordInterest = System.Runtime.InteropServices.Marshal.AllocHGlobal(ushort.MaxValue + 1);
            try
            {
                object registry = Activator.CreateInstance(registryType, All, null,
                    new object[]{lordInterest, new Action<Exception>(error => { throw new Exception("Unexpected policy fixture fault", error); })}, null);
                MethodInfo register = registryType.GetMethod("Register", All);
                Type unitType = Nullable.GetUnderlyingType(register.GetParameters()[2].ParameterType);
                Type cancelType = typeof(Func<,>).MakeGenericType(contextType, typeof(bool));
                var cancelMethod = new DynamicMethod("LordSettingsNeverCancel", typeof(bool), new[]{contextType}, typeof(Program), true);
                ILGenerator cancelIl = cancelMethod.GetILGenerator(); cancelIl.Emit(OpCodes.Ldc_I4_0); cancelIl.Emit(OpCodes.Ret);
                object[] registration = {"bqol-lord-settings-fixture", "lord", Enum.Parse(unitType,"CHIMP_TYPE_LORD"),
                    cancelMethod.CreateDelegate(cancelType), 0, null, null};
                Check((bool)register.Invoke(registry,registration), "isolated real SDK Lord policy registers");
                object handle = registration[5];
                object policyState = handle.GetType().GetField("Policy",All).GetValue(handle);
                FieldInfo logicalEnabled = policyState.GetType().GetField("Enabled",All);
                Check((int)logicalEnabled.GetValue(policyState)==0,"SDK Lord registration starts disabled");
                object lord = FormatterServices.GetUninitializedObject(lordRuntime);
                lordPolicyField.SetValue(lord, handle);
                foreach(bool main in new[]{false,true}) foreach(bool option in new[]{false,true})
                {
                    lordRuntime.GetMethod("SetEnabled", All).Invoke(lord,new object[]{main,option});
                    Check((int)logicalEnabled.GetValue(policyState)==(main && option ? 1 : 0),
                        "integrated Lord policy follows main/host option through real SDK handle");
                }
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(lordInterest); }
            Policies();
            object protectedMap=Feature("VanillaMapEditorHook",Model(false,false,"ShowLoadSaveDialogControls",false));
            Check(!Bool(protectedMap,"OriginalMapProtectionEnabled"),"unused map protection has no hidden feature activation");
            protectedMap.GetType().GetField("preserveOriginalMapProtection",All).SetValue(protectedMap,true);
            Check(Bool(protectedMap,"OriginalMapProtectionEnabled") && !Bool(protectedMap,"FeatureEnabled"),"already exposed original stays protected while optional dialogs are off");
            PeaceTimeCivilianPolicyTests();
            PeaceTimeCivilianRuntimeTests();
            PeaceTimeCivilianCompiledTests(workspace);
            Metadata(workspace);
            SettingsPresentationTests(workspace);
            Snake2AivSelectionTests(game);
            CompactLobbyChatTests(workspace, game);
            WorkshopOriginalBranchTests();
            CallerGates();
            TentSupplyRules();
            SiegeCrewActivationMatrix();
            Console.WriteLine("PASS: built production DLL settings matrices, independent AI-list capacity, callers, classifications/defaults/XAML: "+checks+" checks.");return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }

    private sealed class UnrelatedSettings
    {
        public bool SuppressMessages { get; set; }
    }

    private static void FixesSuppressMessagesSyncTests(string game)
    {
        string path = Path.Combine(game, "BepInEx/plugins/fixes/fixes.dll");
        if (!File.Exists(path)) return;

        var feature = mod.GetType("BugfixesAndQoL.FixesSuppressMessagesSync", true);
        var findProperty = feature.GetMethod("FindLocalProperty", All);
        Check(findProperty.Invoke(null, new object[] { typeof(Program).Assembly }) == null,
            "a different mod cannot opt into the Fixes compatibility filter by using the same property name");
        var property = (PropertyInfo)findProperty.Invoke(null, new object[] { Assembly.LoadFrom(path) });
        if (property == null) return; // A newer Fixes build can correct the missing companion itself.

        var allowSend = (Func<PropertyInfo, bool, bool>)Delegate.CreateDelegate(typeof(Func<PropertyInfo, bool, bool>),
            feature.GetMethod("AllowSend", All));
        var isLocal = (Func<PropertyInfo, bool>)Delegate.CreateDelegate(typeof(Func<PropertyInfo, bool>),
            feature.GetMethod("IsLocal", All));
        var active = feature.GetField("localProperty", All);
        Check(allowSend(property, true) && !isLocal(property), "unpublished compatibility hooks pass through original routing");
        try
        {
            active.SetValue(null, property);
            var other = property.DeclaringType.GetProperty("PlayerKeepRotation");
            var namesake = typeof(UnrelatedSettings).GetProperty(nameof(UnrelatedSettings.SuppressMessages));
            Check(!allowSend(property, true) && isLocal(property), "Fixes suppression stays local in both directions");
            var setEnabled = feature.GetMethod("SetEnabled", All);
            setEnabled.Invoke(null, new object[] { false });
            try
            {
                Check(allowSend(property, true) && !isLocal(property),
                    "disabling the correction restores both original send routing and receive handling");
            }
            finally { setEnabled.Invoke(null, new object[] { true }); }
            Check(!allowSend(property, true) && isLocal(property), "re-enabling the correction filters both directions");
            Check(other != null && allowSend(other, true) && !isLocal(other), "Fixes keep rotation still synchronizes");
            Check(allowSend(namesake, true) && !isLocal(namesake) && !allowSend(namesake, false),
                "other mods and Extender routing decisions are preserved");
        }
        finally { active.SetValue(null, null); }

        // Transform and compile the real installed Extender bodies, without patching the game or opening a lobby.
        var manager = Type.GetType("SHCDESE.API.GameXAMLManagerAPI, SHCDESE", true);
        var change = (MethodInfo)feature.GetMethod("FindChangeHandler", All).Invoke(null, new object[] { manager });
        var probe = feature.GetMethod("Probe", All);
        var patchSend = feature.GetMethod("PatchSend", All);
        MonoMod.Cil.ILContext.Manipulator changePatch = il => patchSend.Invoke(null, new object[] { il, "BroadcastSettingChange" });
        MonoMod.Cil.ILContext.Manipulator joinPatch = il => patchSend.Invoke(null, new object[] { il, "SendPacketToSteamId" });
        var receivePatch = (MonoMod.Cil.ILContext.Manipulator)Delegate.CreateDelegate(typeof(MonoMod.Cil.ILContext.Manipulator),
            feature.GetMethod("PatchReceive", All));
        var receive = manager.GetMethod("ApplyPerPlayerUpdate", All);
        probe.Invoke(null, new object[] { change, changePatch });
        probe.Invoke(null, new object[] { manager.GetMethod("SyncSettingsToNewPlayer", All), joinPatch });
        using (var definition = new MonoMod.Utils.DynamicMethodDefinition(receive))
        using (var context = new MonoMod.Cil.ILContext(definition.Definition))
        {
            context.ReferenceBag = MonoMod.Cil.RuntimeILReferenceBag.Instance;
            context.Invoke(il =>
            {
                var original = il.Body.Instructions[0];
                receivePatch(il);
                var guardReturn = original.Previous;
                Check(guardReturn.OpCode == Mono.Cecil.Cil.OpCodes.Ret &&
                    guardReturn.Previous.Operand is MonoMod.Cil.ILLabel continueOriginal && continueOriginal.Target == original,
                    "the legacy receive guard returns before the original body and other properties branch to it");
            });
            var patchedReceive = definition.Generate();
            try
            {
                active.SetValue(null, property);
                patchedReceive.Invoke(null, new object[] { null, property, null, null, null });
                Check(true, "the transformed Extender body executes for a legacy Fixes property");
            }
            finally { active.SetValue(null, null); }
        }
    }

    private static void Policies()
    {
        foreach(string name in new[]{"LobbyYellowContrastPolicy","BriefingNoStartingGoldFixPolicy"})
        {
            MethodInfo m=mod.GetType("BugfixesAndQoL."+name).GetMethod("IsEnabled",All);
            Check(m.GetParameters().Length==2,"local production policy has no Host input: "+name);
            Check((bool)m.Invoke(null,new object[]{true,true}),"local policy active independently of Host");
            Check(!(bool)m.Invoke(null,new object[]{false,true})&&!(bool)m.Invoke(null,new object[]{true,false}),"both local disabled paths");
        }
        Type click=mod.GetType("BugfixesAndQoL.PlacementCancelRightClickPolicy");
        MethodInfo down=click.GetMethod("BeginRightClickGesture",All),up=click.GetMethod("CompleteRightClickGesture",All);
        object[] parameters={true,true,5,false,false};
        Check(!(bool)down.Invoke(null,parameters),"placement Down suppressed");
        object[] pending={parameters[4]};Check(!(bool)up.Invoke(null,pending),"matching Up suppressed even if settings change between events");
        Check((bool)up.Invoke(null,pending),"only one Up suppressed");
    }
    private static void Snake2AivSelectionTests(string game)
    {
        var loader = Assembly.LoadFrom(Path.Combine(game,
            "Stronghold Crusader Definitive Edition_Data/Managed/Assembly-CSharp.dll"))
            .GetType("AIVLoader", true);
        var bank = (short[][])loader.GetField("snake", All).GetValue(null);
        var original = bank[1];
        var snapshot = (short[])original.Clone();
        var select = mod.GetType("BugfixesAndQoL.Snake2StockpileAivFix", true).GetMethod("Select", All);
        short[] Load(short[] input, short[] builtIn, bool enabled, out bool changedVanilla)
        {
            object[] args = { input, builtIn, enabled, null };
            var result = (short[])select.Invoke(null, args);
            changedVanilla = (bool)args[3];
            return result;
        }

        var enabledPlan = Load(original, original, true, out bool changed);
        Check(!changed && enabledPlan != original && enabledPlan.Length == original.Length &&
            enabledPlan[8] == 5855 && original[8] == 5955 &&
            enabledPlan.Where((word, index) => word != original[index]).Count() == 1,
            "the audited game AIV changes exactly one word in a copy");
        Check(Load(original, original, false, out changed) == original && !changed,
            "switching off restores the unmodified built-in plan in the same process");
        var restored = Load(original, original, true, out changed);
        Check(!changed && restored != enabledPlan && restored.SequenceEqual(enabledPlan) && original.SequenceEqual(snapshot),
            "re-enabling is repeatable and never mutates the game's source plan");
        Check(Load(snapshot, original, true, out changed) == snapshot && !changed,
            "an external AIV is preserved even if its bytes equal the built-in AIV");
        snapshot[0]++;
        Check(Load(snapshot, snapshot, true, out changed) == snapshot && changed,
            "a changed game AIV is reported and preserved even if its stockpile offset still matches");
    }

    private static void Metadata(string workspace)
    {
        var scopes=new Dictionary<string,bool>{{"EnableCompactLobbyChat",false},{"EnableLocalAutosave",false},{"EnableLordAndMapListEnhancements",false},{"EnableMissingMapSaveRecovery",false},{"EnablePitchMoatLines",false},{"EnableAreaDemolition",false},{"EnableOccupiedWallDemolition",true},{"EnableTroopPanelPageCountFix",false},{"EnableRandomOpponentSelectionEnhancements",true},{"EnableMultiplayerStartupStateFix",true},{"EnablePeaceTimeGameplayFixes",true},{"EnablePeaceTimeCivilianProximityReduction",true},{"EnablePitchStairsFix",true},{"EnableSiegeCrewDuplicationFix",true},{"EnableSiegeCrewFireLossFix",true},{"EnableTreeBlightDecayFix",true},{"EnablePrebuiltAiStorageFix",true},{"EnableAiOutpostRetargetFix",true}};
        scopes.Add("EnableAiMarketOverbuyFix", true);
        scopes.Add("EnableAiProcurement", true);
        scopes.Add("EnableWorkshopTrade", true);
        scopes.Add("EnableAiPostBalance", true);
        scopes.Add("EnableAiDynamicOxen", true);
        scopes.Add("LimitFireDiversion", true);
        scopes.Add("AiDefenseOnly", true);
        scopes.Add("AiProcessorsOnly", true);
        scopes.Add("AiHousingReserve", true);
        scopes.Add("AiCampReserve", true);
        scopes.Add("AiDoorRecovery", true);
        scopes.Add("AiReserves", true);
        scopes.Add("AiTowerEngines", true);
        scopes.Add("AiSiegeCoordination", true);
        scopes.Add("AiRebuild", true);
        scopes.Add("AiVacantPosts", true);
        scopes.Add("AiTentSites", true);
        scopes.Add("AiTentCrew", true);
        scopes.Add("AiTentRecruit", true);
        scopes.Add("AiKeepStores", true);
        scopes.Add("EnableAiEngageTargetFix", true);
        scopes.Add("EnableAreaConstruction", false);
        scopes.Add("EnableMapPings", false);
        scopes.Add("EnableProjectileTrails", false);
        scopes.Add("ReplaceStandardProjectileAfterimages", true);
        scopes.Add("EnableIngameMultiplayerSaveLoading", true);
        scopes.Add("EnableSnake2StockpileAivFix", true);
        scopes.Add("EnableFixesModCorrections", true);
        scopes.Add("FixDiagonalCrenelHeights", true);
        scopes.Add("EnableTowerWeaponsOnOccupiedTowers", true);
        MethodBase ctor=modelType.GetConstructors(All).Single();
        List<Tuple<OpCode,object>> body=Instructions(ctor);
        var xaml=new XmlDocument();xaml.Load(Path.Combine(workspace,"BugfixesAndQoL/Override/ScriptExtenderUI/BugfixesAndQoLSettings.xaml"));
        foreach(var pair in scopes)
        {
            PropertyInfo property=modelType.GetProperty(pair.Key);
            string attr=pair.Value?"SyncHostOnlyAttribute":"PresetLocalAttribute";
            Check(property.GetCustomAttributesData().Any(a=>a.AttributeType.Name==attr),"new setting category "+pair.Key);
            FieldInfo field=modelType.GetField(char.ToLowerInvariant(pair.Key[0])+pair.Key.Substring(1),All);
            var writes = body.Select((v,i)=>new{v,i}).Where(x=>x.v.Item1==OpCodes.Stfld && Equals(x.v.Item2,field)).ToArray();
            if (pair.Key == "EnableWorkshopTrade" || pair.Key == "EnableAiPostBalance" || pair.Key == "EnableAiDynamicOxen" || pair.Key == "LimitFireDiversion" || pair.Key == "AiDefenseOnly" || pair.Key == "AiProcessorsOnly" || pair.Key == "AiHousingReserve" || pair.Key == "AiCampReserve" || pair.Key == "AiTentSites" || pair.Key == "AiTentCrew" || pair.Key == "AiTentRecruit" || pair.Key == "AiRebuild" || pair.Key == "AiVacantPosts" || pair.Key == "AiReserves" || pair.Key == "AiSiegeCoordination" || pair.Key == "AiTowerEngines" || pair.Key == "AiDoorRecovery" || pair.Key == "AiKeepStores")
                Check(field != null && writes.All(x=>x.i>0 && body[x.i-1].Item1==OpCodes.Ldc_I4_0), pair.Key + " defaults off");
            else
                Check(writes.Any(x=>x.i>0 && body[x.i-1].Item1==OpCodes.Ldc_I4_1),"new setting constructor default true: "+pair.Key);
            XmlNode node=xaml.SelectSingleNode("//*[local-name()='CheckBox' and contains(@IsChecked,'"+pair.Key+",')]");
            Check(node!=null,"new setting has a UI editor");
            XmlNode popupHelp = node.SelectSingleNode("./*[local-name()='CheckBox.ToolTip']/*[local-name()='ToolTip']/@Content");
            Check(node.Attributes["ToolTipService.ShowDuration"]?.Value == "60000" &&
                !string.IsNullOrWhiteSpace(popupHelp?.Value), "new setting tooltip contract");
            string role=pair.Value?"CanEditHostSettings":"CanEditClientSettings";
            if (property.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == "MissionIndependentAttribute"))
                role = "CanEditMissionIndependentHostSettings";
            Check(Ancestors(node).Any(a=>a.Attributes?["IsEnabled"]?.Value=="{Binding "+role+"}"),"new editor inherits its own role authority");
        }
        var presetApplication = modelType.BaseType.Assembly.GetType("APIShared.ModSettings.ModSettingsApplication", true);
        var hostProperties = (PropertyInfo[])presetApplication.GetMethod("GetHostProperties")
            .Invoke(null, new[] { FormatterServices.GetUninitializedObject(modelType) });
        var reset = Instructions(modelType.GetMethod("ResetToDefault", All));
        var ingameLoad = modelType.GetProperty("EnableIngameMultiplayerSaveLoading");
        Check(ingameLoad.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == "MissionIndependentAttribute") &&
            hostProperties.Contains(ingameLoad), "in-game multiplayer loading stays host-owned and mission-independent");
        var missionProperties = (PropertyInfo[])presetApplication.GetMethod("GetMissionHostProperties")
            .Invoke(null, new[] { FormatterServices.GetUninitializedObject(modelType) });
        Check(!missionProperties.Contains(ingameLoad), "in-game multiplayer loading is excluded from mission snapshots");
        var mapPings = modelType.GetProperty("EnableMapPings");
        Check(!hostProperties.Contains(mapPings) && !missionProperties.Contains(mapPings) &&
            !mapPings.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == "SyncPerPlayerAttribute"),
            "map pings preference stays local in multiplayer and mission presets");
        Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry =>
            Equals(entry.instruction.Item2, mapPings.GetSetMethod()) && entry.index > 0 &&
            reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_1), "full reset enables map pings");
        var fixesCorrections = modelType.GetProperty("EnableFixesModCorrections");
        Check(hostProperties.Contains(fixesCorrections) && missionProperties.Contains(fixesCorrections),
            "Fixes corrections use the synchronized host setting in mission snapshots");
        Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry =>
            Equals(entry.instruction.Item2, fixesCorrections.GetSetMethod()) && entry.index > 0 &&
            reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_1), "full reset enables Fixes corrections");
        foreach (bool master in new[] { false, true })
        foreach (bool corrections in new[] { false, true })
        foreach (bool local in new[] { false, true })
            Check(Bool(Model(master, local, fixesCorrections.Name, corrections), "FixesModCorrectionsEnabled") == (master && corrections),
                "Fixes corrections follow both host switches independently of local client features");
        Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry =>
            Equals(entry.instruction.Item2, ingameLoad.GetSetMethod()) && entry.index > 0 &&
            reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_1), "full reset enables in-game multiplayer loading");
        var localAutosave = modelType.GetProperty("EnableLocalAutosave");
        Check(!hostProperties.Any(property => property == localAutosave), "local autosave preference is excluded from host snapshots");
        Check(!localAutosave.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == "SyncPerPlayerAttribute"),
            "local autosave preference is not broadcast to other players");
        Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry =>
            Equals(entry.instruction.Item2, localAutosave.GetSetMethod()) && entry.index > 0 &&
            reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_1), "reset enables local autosave");
        foreach (string option in new[] { "EnableAiMarketOverbuyFix", "EnableAiProcurement", "EnableSiegeCrewDuplicationFix", "EnableSiegeCrewFireLossFix", "EnableOccupiedWallDemolition", "ReplaceStandardProjectileAfterimages" })
        {
            Check(hostProperties.Any(property => property.Name == option), "preset discovery includes host option " + option);
            var setter = modelType.GetProperty(option).GetSetMethod();
            Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry =>
                Equals(entry.instruction.Item2, setter) && entry.index > 0 &&
                reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_1), "reset restores enabled default for " + option);
        }
        Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry => entry.index > 0 &&
            Equals(entry.instruction.Item2, modelType.GetProperty("EnableWorkshopTrade").GetSetMethod()) &&
            reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_0), "reset disables workshop trade");
        AutoSendSettingsMetadata(xaml, hostProperties, reset);
        StorageLimitSettings(xaml, hostProperties, body, reset);
        foreach (var slider in new[] { (Name: "ProjectileTrailLength", Max: "10"), (Name: "ProjectileTrailMaximum", Max: "60000") })
        {
            var property = modelType.GetProperty(slider.Name);
            Check(property.PropertyType == typeof(int) && !hostProperties.Contains(property) &&
                property.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == "PresetLocalAttribute"),
                slider.Name + " is an integer in the local preset only");
            var editor = xaml.SelectSingleNode("//*[local-name()='Slider' and contains(@Value,'" + slider.Name + ",')]");
            Check(editor?.Attributes["Minimum"]?.Value == "0" && editor.Attributes["Maximum"]?.Value == slider.Max &&
                Ancestors(editor).Any(node => node.Attributes?["IsEnabled"]?.Value == "{Binding CanEditClientSettings}"),
                slider.Name + " has the documented range and local authority");
        }
        foreach(string option in new[]{"EnablePitchMoatLines","EnableAreaDemolition","EnableAreaConstruction","EnableProjectileTrails"})
        {
            var localPreference=modelType.GetProperty(option);
            Check(!hostProperties.Any(property=>property==localPreference),option+" is excluded from host snapshots");
            Check(!localPreference.GetCustomAttributesData().Any(attribute=>attribute.AttributeType.Name=="SyncPerPlayerAttribute"),
                option+" remains local instead of being broadcast");
            Check(reset.Select((instruction,index)=>new{instruction,index}).Any(entry=>
                Equals(entry.instruction.Item2,localPreference.GetSetMethod()) && entry.index>0 &&
                reset[entry.index-1].Item1==OpCodes.Ldc_I4_1),"reset enables "+option);
        }

        var report = modelType.GetProperty("PitchMoatLineCompatibilityReport");
        var reportAttributes = report.GetCustomAttributesData().Select(attribute => attribute.AttributeType.Name).ToArray();
        Check(reportAttributes.Contains("SyncPerPlayerAttribute") && reportAttributes.Contains("DoNotPersistAttribute"),
            "pitch/moat compatibility is a nonpersistent per-player report");
        var reportValue = modelType.GetField("pitchMoatLineCompatibilityReport", All);
        Check(body.Select((instruction, index) => new { instruction, index }).Any(entry =>
            entry.instruction.Item1 == OpCodes.Stfld && Equals(entry.instruction.Item2, reportValue) && entry.index > 0 &&
            ((body[entry.index - 1].Item1 == OpCodes.Ldsfld && Equals(body[entry.index - 1].Item2, typeof(string).GetField("Empty"))) ||
             (body[entry.index - 1].Item1 == OpCodes.Ldstr && Equals(body[entry.index - 1].Item2, "")))),
            "pitch/moat compatibility starts unavailable until runtime validation succeeds");
        Check(modelType.GetProperty("PitchMoatLineCompatibilityReportData").PropertyType == typeof(string[]),
            "pitch/moat compatibility report has its player-slot companion");
        var reportData = modelType.GetField("pitchMoatLineCompatibilityReportData", All);
        Check(body.Select((instruction, index) => new { instruction, index }).Any(entry =>
            entry.instruction.Item1 == OpCodes.Stfld && Equals(entry.instruction.Item2, reportData) && entry.index >= 2 &&
            body[entry.index - 1].Item1 == OpCodes.Newarr && Equals(body[entry.index - 1].Item2, typeof(string)) &&
            (body[entry.index - 2].Item1 == OpCodes.Ldc_I4_S || body[entry.index - 2].Item1 == OpCodes.Ldc_I4) &&
            Convert.ToInt32(body[entry.index - 2].Item2) == 9),
            "pitch/moat compatibility report reserves exactly slots zero through eight");
        XmlNode workshop=xaml.SelectSingleNode("//*[local-name()='CheckBox' and contains(@IsChecked,'EnableWorkshopUploadLordSelectionFix,')]");
        Check(Ancestors(workshop).Any(a=>a.Attributes?["IsEnabled"]?.Value=="{Binding CanEditClientSettings}"),"Workshop is locally editable by a multiplayer client");
        Check(!Ancestors(workshop).Any(a=>a.Attributes?["IsEnabled"]?.Value=="{Binding CanEditHostSettings}"),"Workshop no longer inherits Host authority");
    }
    private static void AutoSendSettingsMetadata(XmlDocument xaml, PropertyInfo[] hostProperties,
        List<Tuple<OpCode, object>> reset)
    {
        var property = modelType.GetProperty("EnableAutoSend");
        var attributes = property.GetCustomAttributesData().Select(attribute => attribute.AttributeType.Name).ToArray();
        Check(attributes.Contains("SyncPerPlayerAttribute") && !attributes.Contains("SyncHostOnlyAttribute") &&
            !attributes.Contains("PresetLocalAttribute") && !attributes.Contains("DoNotPersistAttribute"),
            "AutoSend is a persisted personal synchronized preference");
        Check(!hostProperties.Contains(property), "AutoSend preference is excluded from host snapshots");
        object model = FormatterServices.GetUninitializedObject(modelType);
        Set(model, "EnableAutoSend", true);
        var companion = modelType.GetProperty("EnableAutoSendData");
        var data = (bool[])companion.GetValue(model, null);
        Check(data.Length == 9 && ReferenceEquals(data, companion.GetValue(model, null)),
            "AutoSend companion exposes one stable array for slots zero through eight");
        Check(reset.Select((instruction, index) => new { instruction, index }).Any(entry =>
            Equals(entry.instruction.Item2, property.GetSetMethod()) && entry.index > 0 &&
            reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_1), "full reset enables AutoSend");
        var editor = xaml.SelectSingleNode("//*[local-name()='CheckBox' and contains(@IsChecked,'EnableAutoSend,')]");
        Check(editor != null && editor.Attributes["ToolTipService.ShowDuration"]?.Value == "60000" &&
            editor.SelectSingleNode("./*[local-name()='CheckBox.ToolTip']/*[local-name()='ToolTip']/@Content")?.Value ==
                "{Binding EnableAutoSendHelpText}", "AutoSend editor has its player-facing long tooltip");
        Check(Ancestors(editor).Any(node => node.Attributes?["IsEnabled"]?.Value == "{Binding CanConfigureAutoSend}"),
            "AutoSend editor uses the combined personal-permission and mission lock");
    }

    private static void StorageLimitSettings(XmlDocument xaml, PropertyInfo[] hostProperties,
        List<Tuple<OpCode, object>> constructor, List<Tuple<OpCode, object>> reset)
    {
        object model = FormatterServices.GetUninitializedObject(modelType);
        MethodInfo parse = modelType.GetMethod("ParseStorageLimit", All);
        MethodInfo fromSlider = modelType.GetMethod("StorageLimitFromSlider", All);
        MethodInfo applySlider = modelType.GetMethod("CanApplyStorageSliderValue", All);
        var cases = new[] { (Value: -1, Thumb: 0), (Value: 1, Thumb: 1), (Value: 20, Thumb: 20),
            (Value: 21, Thumb: 20), (Value: 100, Thumb: 20) };
        foreach (string name in new[] { "EmptyStockpileLimit", "EmptyGranaryArmouryLimit" })
        {
            PropertyInfo limit = modelType.GetProperty(name);
            PropertyInfo slider = modelType.GetProperty(name + "SliderValue");
            PropertyInfo text = modelType.GetProperty(name + "ValueText");
            FieldInfo field = modelType.GetField(char.ToLowerInvariant(name[0]) + name.Substring(1), All);
            Check(limit.PropertyType == typeof(int) && hostProperties.Contains(limit), name + " is a synchronized integer");
            Check(constructor.Select((op, index) => new { op, index }).Any(entry =>
                entry.op.Item1 == OpCodes.Stfld && Equals(entry.op.Item2, field) && entry.index > 0 &&
                constructor[entry.index - 1].Item1 == OpCodes.Ldc_I4_M1), name + " defaults to Vanilla");
            Check(reset.Select((op, index) => new { op, index }).Any(entry =>
                Equals(entry.op.Item2, limit.GetSetMethod()) && entry.index > 0 &&
                reset[entry.index - 1].Item1 == OpCodes.Ldc_I4_M1), name + " resets to Vanilla");
            Check(new[] { slider, text }.All(proxy => !hostProperties.Contains(proxy) &&
                proxy.GetCustomAttributesData().Any(a => a.AttributeType.Name == "DoNotPersistAttribute")),
                name + " excludes both display proxies from saves and synchronization");
            foreach (var example in cases)
            {
                field.SetValue(model, example.Value);
                Check((int)slider.GetValue(model) == example.Thumb && Equals(text.GetValue(model), example.Value.ToString()),
                    name + " preserves typed values above the slider range and displays Vanilla as -1");
            }

            XmlNode thumb = xaml.SelectSingleNode("//*[local-name()='Slider' and contains(@Value,'" + slider.Name + ",')]");
            XmlNode entryBox = xaml.SelectSingleNode("//*[local-name()='TextBox' and contains(@Text,'" + text.Name + ",')]");
            Check(thumb?.Attributes["Minimum"]?.Value == "0" && thumb.Attributes["Maximum"]?.Value == "20" &&
                thumb.Attributes["TickFrequency"]?.Value == "1" && thumb.Attributes["IsSnapToTickEnabled"]?.Value == "True",
                name + " has 21 discrete slider positions including Vanilla");
            Check(entryBox?.Attributes["Text"]?.Value.Contains("UpdateSourceTrigger=LostFocus") == true,
                name + " accepts a complete integer when the input loses focus");
            foreach (XmlNode editor in new[] { thumb, entryBox })
            {
                Check(Ancestors(editor).Any(a => a.Attributes?["IsEnabled"]?.Value == "{Binding CanEditHostSettings}"),
                    name + " editors both inherit Host authority");
                XmlNode tooltip = editor.SelectSingleNode("./*[local-name()='" + editor.LocalName + ".ToolTip']/*[local-name()='ToolTip']/@Content");
                Check(editor.Attributes["ToolTipService.ShowDuration"]?.Value == "60000" &&
                    tooltip?.Value == "{Binding " + name + "HelpText}", name + " editors both explain the limit");
            }
        }

        Check((int)fromSlider.Invoke(null, new object[] { 0 }) == -1 &&
            (int)fromSlider.Invoke(null, new object[] { 20 }) == 20, "slider points select Vanilla and values through 20");
        Check(!(bool)applySlider.Invoke(null, new object[] { 20, 20 }) &&
            !(bool)applySlider.Invoke(null, new object[] { 21, 20 }) &&
            (bool)applySlider.Invoke(null, new object[] { 19, 20 }), "slider binding echoes preserve a higher value until the thumb moves");
        foreach (var example in cases)
            Check((int)parse.Invoke(null, new object[] { example.Value.ToString() }) == example.Value,
                "manual input can express limit " + example.Value);
        foreach (string invalid in new[] { "", "1.5", "21 units", "9999999999" })
            Check((int)parse.Invoke(null, new object[] { invalid }) == 0, "malformed manual input is not a limit: " + invalid);
    }

    private static IEnumerable<XmlNode> Ancestors(XmlNode n){for(;n!=null;n=n.ParentNode)yield return n;}
    private static void TentSupplyRules()
    {
        Type t=mod.GetType("BugfixesAndQoL.AiTents",true);
        var demand=t.GetMethod("Demand",All);
        var kind=demand.GetParameters()[0].ParameterType;
        var required=new Dictionary<string,int>{
            {"STRUCT_SIEGE_TENT_CATAPULT",2},{"STRUCT_SIEGE_TENT_TREBUCHET",3},
            {"STRUCT_SIEGE_TENT_SIEGE_TOWER",4},{"STRUCT_SIEGE_TENT_BATTERING_RAM",4},
            {"STRUCT_SIEGE_TENT_PORTABLE_SHIELD",1},{"STRUCT_SIEGE_TENT_ARAB_BALLISTA",2},
            {"STRUCT_GRANARY",0},{"STRUCT_SIEGE_TENT",0}};
        foreach(var row in required)
            Check((int)demand.Invoke(null,new[]{Enum.Parse(kind,row.Key)})==row.Value,"tent crew "+row.Key);
        foreach(bool ranged in new[]{true,false})
        {
            int[] expected=ranged ? new[]{60,66,54,72} : new[]{60,54,66,48};
            for(int i=0;i<expected.Length;i++)
                Check((int)t.GetMethod("Band",All).Invoke(null,new object[]{60,ranged,i})==expected[i],"tent alternative "+i);
        }
    }

    private static void SiegeCrewActivationMatrix()
    {
        // Exercise the production toggle method without publishing executable hooks.
        Type type = mod.GetType("BugfixesAndQoL.SiegeCrew.FixRuntime", true);
        object runtime = FormatterServices.GetUninitializedObject(type);
        string[] gates = { "timeoutActivation", "aiReadinessActivation", "autoBindingActivation", "fireActivation" };
        IntPtr[] words = gates.Select(_ => System.Runtime.InteropServices.Marshal.AllocHGlobal(4)).ToArray();
        try
        {
            for (int n = 0; n < gates.Length; n++) type.GetField(gates[n], All).SetValue(runtime, words[n]);
            foreach (bool master in new[] { false, true })
            foreach (bool crew in new[] { false, true })
            foreach (bool fire in new[] { false, true })
            {
                type.GetMethod("SetEnabled", All).Invoke(runtime, new object[] { master, crew, fire });
                for (int n = 0; n < gates.Length; n++)
                    Check(System.Runtime.InteropServices.Marshal.ReadInt32(words[n]) == (master && (n == 3 ? fire : crew) ? 1 : 0),
                        "independent production siege activation " + gates[n]);
            }
            // An independently failed installation leaves a null gate and must
            // neither throw nor prevent the other groups from switching.
            type.GetField("aiReadinessActivation", All).SetValue(runtime, IntPtr.Zero);
            type.GetMethod("SetEnabled", All).Invoke(runtime, new object[] { true, true, false });
            Check(System.Runtime.InteropServices.Marshal.ReadInt32(words[0]) == 1 &&
                System.Runtime.InteropServices.Marshal.ReadInt32(words[2]) == 1 &&
                System.Runtime.InteropServices.Marshal.ReadInt32(words[3]) == 0, "absent AI group preserves independent switches");
        }
        finally { foreach (IntPtr word in words) System.Runtime.InteropServices.Marshal.FreeHGlobal(word); }
    }
    private static void CallerGates()
    {
        foreach(var pair in new[]{new[]{"LobbySaveLoadingFeature","ResolveSoloLoad","get_EnableSoloMultiplayerSaveLoading"},new[]{"LobbySaveLoadingFeature","AfterSetup","get_FixSkirmishLoadButtonVisibility"},new[]{"WorkshopUploadLordSelectionFix","ButtonClickedHook","get_EnableWorkshopUploadLordSelectionFix"}})
        {
            MethodInfo method=mod.GetType("BugfixesAndQoL."+pair[0]).GetMethod(pair[1],All);
            string[] calls=Instructions(method).Select(i=>i.Item2 as MethodBase).Where(m=>m!=null).Select(m=>m.Name).ToArray();
            Check(calls.Contains("get_EnableClientFeatures") && calls.Contains(pair[2]) && !calls.Contains("get_EnableMod"),"real compiled callback gates: "+pair[0]+"."+pair[1]);
        }
    }
    private static List<Tuple<OpCode,object>> Instructions(MethodBase method)
    {
        var ops=typeof(OpCodes).GetFields(BindingFlags.Public|BindingFlags.Static).Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(o=>(ushort)o.Value);
        byte[] il=method.GetMethodBody().GetILAsByteArray();var list=new List<Tuple<OpCode,object>>();
        for(int n=0;n<il.Length;)
        {
            ushort code=il[n++];if(code==0xfe)code=(ushort)(0xfe00|il[n++]);OpCode op=ops[code];object value=null;int size=0;
            switch(op.OperandType)
            {
                case OperandType.InlineField:value=method.Module.ResolveField(BitConverter.ToInt32(il,n));size=4;break;
                case OperandType.InlineMethod:value=method.Module.ResolveMethod(BitConverter.ToInt32(il,n));size=4;break;
                case OperandType.InlineType:value=method.Module.ResolveType(BitConverter.ToInt32(il,n));size=4;break;
                case OperandType.InlineString:value=method.Module.ResolveString(BitConverter.ToInt32(il,n));size=4;break;
                case OperandType.InlineI:value=BitConverter.ToInt32(il,n);size=4;break;
                case OperandType.ShortInlineI:value=unchecked((sbyte)il[n]);size=1;break;
                case OperandType.InlineNone:break;
                case OperandType.ShortInlineBrTarget:case OperandType.ShortInlineVar:size=1;break;
                case OperandType.InlineVar:size=2;break;
                case OperandType.InlineI8:case OperandType.InlineR:size=8;break;
                case OperandType.InlineSwitch:size=4+4*BitConverter.ToInt32(il,n);break;
                default:size=4;break;
            }
            n+=size;list.Add(Tuple.Create(op,value));
        }
        return list;
    }
}
