using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using CrusaderDE;
using Slot = CrusaderDE.FRONT_Multiplayer.MPAIVInfo;
using Castle = CustomisationFileManager.CustomAIV;
using Brain = CustomisationFileManager.CustomLordConfig;

namespace VanillaQoL
{
    // Only the host's newly added AI slots are eligible. Resolve against the same
    // asset lists used by the game. Never deserialize a package from a preference.
    internal static partial class LordChoices
    {
        private static Shared.PersonalDataFile file;
        private static Dictionary<string,object> saved;
        private static Slot editing;
        private static Action<FRONT_Multiplayer,bool> updateHost;
        private static bool avoidDuplicates;
        private static string profile="";
        private static int[] pool;
        private static readonly System.Random random = new System.Random();

        internal static void Install(ConfigFile config)
        {
            RandomFilters.Install();
            avoidDuplicates=config.Bind("Lobby","AvoidDuplicateRandomLords",false,
                "For a single random opponent, prefer a different available built-in lord.").Value;
            profileSetting=config.Bind("Lobby","LordProfile","","Name of a separate set of castle, rotation and AI choices. Empty uses the original set.");
            var preset=profileSetting.Value.Trim();
            if(preset.Length>0) profile="Profile/"+Uri.EscapeDataString(preset)+"/";
            string ids=config.Bind("Lobby","RandomLordPool","","Comma-separated built-in lord selectors (0 to 28) for a single random opponent. Empty uses all.").Value;
            pool=ParsePool(ids);
            if(!string.IsNullOrWhiteSpace(ids) && pool==null)
                Plugin.Log.LogWarning("Invalid RandomLordPool. Using the full selection.");
            file=new Shared.PersonalDataFile(Shared.PersonalDataFile.GetPath("VanillaQoL","LordChoices.json"),null,
                msg=>Plugin.Log.LogWarning(msg),maximumReadBytes:1024*1024);
            var contents=file.ReadAllText();
            saved=contents==null ? new Dictionary<string,object>() :
                Shared.DependencyFreeJson.Parse(contents) as Dictionary<string,object> ?? throw new FormatException("LordChoices.json");
            updateHost=AccessTools.MethodDelegate<Action<FRONT_Multiplayer,bool>>(
                AccessTools.Method(typeof(FRONT_Multiplayer),"UpdateHostInfo",new[]{typeof(bool)}));
            Plugin.Patches.Patch(AccessTools.Method(typeof(FRONT_Multiplayer_AISettings),"Show"),
                postfix:new HarmonyMethod(typeof(LordChoices),nameof(Open)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(FRONT_Multiplayer_AISettings),"ButtonClicked",new[]{typeof(string)}),
                prefix:new HarmonyMethod(typeof(LordChoices),nameof(BeforeAiButton)),
                postfix:new HarmonyMethod(typeof(LordChoices),nameof(AfterAiButton)));
            foreach(string name in new[]{"ButtonClicked","SkirmishAIAddClick"})
                Plugin.Patches.Patch(AccessTools.Method(typeof(FRONT_Multiplayer),name,new[]{typeof(string)}),
                    prefix:new HarmonyMethod(typeof(LordChoices),nameof(Before)),
                    postfix:new HarmonyMethod(typeof(LordChoices),nameof(After)));
        }

        private static void Open(Slot __1)
        {
            editing=__1;
            try { ShowProfiles(); } catch(Exception e) { Plugin.Log.LogError(e); }
        }
        private static bool Host(FRONT_Multiplayer lobby) =>
            lobby.currentLobby?.members!=null && lobby.currentLobby.isHost && lobby.AIVs!=null &&
            !lobby.trailMakerMode && !lobby.singlePlayerCoop && !FRONT_Multiplayer.coopGame &&
            !FRONT_Multiplayer.customCoopGame && (Director.instance==null || !Director.instance.SimRunning);

        private static string Key(Slot slot) => profile +
            (FRONT_Multiplayer.skirmishGame ? "SP/" : "MP/") +
            (string.IsNullOrEmpty(slot.lordName) ? "builtin/"+slot.lordType : "custom/"+slot.lordName);
        private static string Id(Castle c) => (c.builtIn?"B":c.workshop?"W":"L")+c.checksum.ToString("X16")+"/"+c.AIVName;
        private static string Id(Brain c) => (c.workshop?"W":"L")+c.checksum.ToString("X16")+"/"+c.name;

        private static IEnumerable<Slot> Slots(FRONT_Multiplayer lobby)
        {
            foreach(var member in lobby.currentLobby.members)
            {
                if(member==null || !member.SkirmishMember || member.SkirmishHumanMember) continue;
                int index=lobby.currentLobby.getThisPlayerFromSteamID(member.GetSteamID())-1;
                if(index<0 || index>=lobby.AIVs.Length) continue;
                var slot=lobby.AIVs[index];
                if(slot==null || (!string.IsNullOrEmpty(member.customLordName)
                    ? slot.lordName!=member.customLordName
                    : !string.IsNullOrEmpty(slot.lordName) || slot.lordType!=member.GetLordType())) continue;
                yield return slot;
            }
        }

        private static void Remember(Slot slot)
        {
            string mode=slot.builtIn?"builtin":slot.community?"community":slot.historical?"historical":"list";
            if(slot.rotation<0 || slot.rotation>4 || (!slot.builtInLord && slot.lordConfig==null)) return;
            var values=new List<object>{mode,slot.rotation.ToString(),slot.builtInLord?"":Id(slot.lordConfig)};
            if(mode=="list")
            {
                if(slot.aivs==null || slot.aivs.Count<1 || slot.aivs.Count>(FRONT_Multiplayer.skirmishGame?8:1)) return;
                foreach(var c in slot.aivs){ if(c==null) return; values.Add(Id(c)); }
            }
            var key=Key(slot);
            if(saved.TryGetValue(key,out var old) && old is List<object> previous && previous.SequenceEqual(values)) return;
            var next=new Dictionary<string,object>(saved){[key]=values};
            file.WriteAllText(Shared.DependencyFreeJson.Serialize(next));
            saved=next;
        }

        private static bool Restore(Slot slot)
        {
            if(!saved.TryGetValue(Key(slot),out var raw) || !(raw is List<object> values) ||
                values.Count<3 || values.Count>(FRONT_Multiplayer.skirmishGame?11:4) ||
                !(values[0] is string mode) || !(values[2] is string brain) ||
                !int.TryParse(values[1] as string,out int rotation) || rotation<0 || rotation>4) return false;
            if(mode!="builtin" && mode!="community" && mode!="historical" && mode!="list") return false;
            bool custom=!string.IsNullOrEmpty(slot.lordName);
            if(custom && (mode!="list" || brain.Length==0)) return false;
            if((mode=="list")!=(values.Count>3)) return false;
            var assets=CustomisationFileManager.Instance;
            var castles=new List<Castle>();
            if(mode=="list")
            {
                var options=custom ? assets.getLordAIVList(-1,slot.lordName) : assets.getLordAIVList(slot.lordType);
                if(options==null) return false;
                for(int i=3;i<values.Count;i++)
                {
                    var c=options.FirstOrDefault(x=>x!=null && Id(x)==values[i] as string);
                    if(c==null || (custom && c.builtIn) || (!c.builtIn && (c.data==null || c.data.Length==0)) ||
                        castles.Any(x=>x.checksum==c.checksum)) return false;
                    castles.Add(c);
                }
            }
            Brain config=null;
            if(brain.Length>0)
            {
                var options=custom ? assets.getLordLordList(-1,slot.lordName) : assets.getLordLordList(slot.lordType);
                config=options?.FirstOrDefault(x=>x!=null && Id(x)==brain);
                if(config==null) return false;
            }
            if(slot.aivs==null) return false;
            slot.aivs.Clear();
            slot.aivs.AddRange(castles);
            slot.lordConfig=config;
            slot.builtInLord=config==null;
            slot.builtIn=mode=="builtin";
            slot.community=mode=="community";
            slot.historical=mode=="historical";
            slot.rotation=rotation;
            return true;
        }

        // Vanilla's single-random selector draws from indices 0..28 and checks four DLC pairs.
        private static int[] ParsePool(string input)
        {
            if(string.IsNullOrWhiteSpace(input)) return null;
            var result=new List<int>();
            foreach(string token in input.Split(','))
            {
                if(!int.TryParse(token,out int value) || value<0 || value>28) return null;
                if(!result.Contains(value)) result.Add(value);
            }
            return result.ToArray();
        }

        private static int Pick(IEnumerable<Slot> slots)
        {
            var allowed=(pool ?? Enumerable.Range(0,29).ToArray()).Where(Owned).ToList();
            if(allowed.Count==0) return 99;
            if(avoidDuplicates)
            {
                var unused=allowed.Where(i=>!slots.Any(s=>string.IsNullOrEmpty(s.lordName) && s.lordType==i)).ToList();
                if(unused.Count!=0) allowed=unused;
            }
            return allowed[random.Next(allowed.Count)];
        }

        internal static bool Owned(int id)
        {
            switch(id)
            {
                case 20: case 21: return FrontendMenus.DLC1Owned;
                case 22: case 23: return FrontendMenus.DLC2Owned;
                case 25: case 26: return FrontendMenus.DLC3Owned;
                case 27: case 28: return FrontendMenus.DLC4Owned;
                default: return true;
            }
        }

        private static void Before(FRONT_Multiplayer __instance,System.Reflection.MethodBase __originalMethod,
            ref string __0,out Dictionary<Slot,string> __state)
        {
            __state=null;
            try
            {
                bool single=__originalMethod.Name=="SkirmishAIAddClick";
                if(!single && __0!="AddCustomLord" && __0!="CancelAISettings") return;
                if(!Host(__instance)) return;
                if(!single && __0=="CancelAISettings")
                {
                    var choice=editing;
                    editing=null;
                    if(choice!=null && Slots(__instance).Contains(choice)) Remember(choice);
                    return;
                }
                var existing=Slots(__instance).ToDictionary(s=>s,Key);
                if(single && __0=="99" && (avoidDuplicates || pool!=null))
                    __0=Pick(existing.Keys).ToString();
                __state=existing;
            }
            catch(Exception e){ Plugin.Log.LogError(e); }
        }

        private static void After(FRONT_Multiplayer __instance,Dictionary<Slot,string> __state)
        {
            if(__state==null || saved.Count==0) return;
            try
            {
                if(!Host(__instance)) return;
                bool changed=false;
                foreach(var slot in Slots(__instance))
                    if(!__state.TryGetValue(slot,out var before) || before!=Key(slot)) changed|=Restore(slot);
                if(changed && !FRONT_Multiplayer.skirmishGame) updateHost(__instance,false);
            }
            catch(Exception e){ Plugin.Log.LogError(e); }
        }
    }
}
