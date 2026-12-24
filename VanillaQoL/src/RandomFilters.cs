// Standalone port of SkirmishAiSelectionMemoryHook and CustomLordLobbyUtility.
// Only normal, editable host lobbies. Preserve Vanilla's final human seat.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using BugfixesAndQoL;
using HarmonyLib;
using CrusaderDE;
using Noesis;

namespace VanillaQoL
{
    internal static partial class LordChoices
    {
    internal sealed class RandomFilters : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        bool includeBuiltInLords=true,includeLocalCustomLords=true,includeWorkshopCustomLords=true;
        static readonly RandomFilters instance=new RandomFilters();
        static readonly MethodInfo UpdateSteamMappingsMethod=AccessTools.Method(typeof(FRONT_Multiplayer),"updateSteamIDMappings");
        private static readonly FieldInfo MultiplayerPlayerCapField =
            AccessTools.Field(typeof(FRONT_Multiplayer), "PlayerCap");
        private static readonly FieldInfo MultiplayerSelectedMpHeaderField =
            AccessTools.Field(typeof(FRONT_Multiplayer), "selectedMPHeader");
        private static readonly FieldInfo MultiplayerPlayKickSpeechField =
            AccessTools.Field(typeof(FRONT_Multiplayer), "playKickSpeech");
        private static readonly FieldInfo FileHeaderMaxPlayersField =
            AccessTools.Field(typeof(FileHeader), "maxPlayers");

        public Visibility RandomLordFiltersVisibility=>Visibility.Visible;
        public string BuiltInLordFilterHelp =>
            SerpLocalization.Get("BugfixesAndQoL.RandomLordBuiltInHelp");

        public string LocalCustomLordFilterHelp =>
            SerpLocalization.Get("BugfixesAndQoL.RandomLordLocalHelp");

        public string WorkshopCustomLordFilterHelp =>
            SerpLocalization.Get("BugfixesAndQoL.RandomLordWorkshopHelp");

        public bool IncludeBuiltInLords
        {
            get => includeBuiltInLords;
            set => SetFilter(ref includeBuiltInLords, value, nameof(IncludeBuiltInLords));
        }

        public bool IncludeLocalCustomLords
        {
            get => includeLocalCustomLords;
            set => SetFilter(ref includeLocalCustomLords, value, nameof(IncludeLocalCustomLords));
        }

        public bool IncludeWorkshopCustomLords
        {
            get => includeWorkshopCustomLords;
            set => SetFilter(ref includeWorkshopCustomLords, value, nameof(IncludeWorkshopCustomLords));
        }


        static void Attach(FRONT_Multiplayer __instance)
        {
            if(!Host(__instance))return;
            try
            {
                Add(__instance,"RandomAI7","RandomLordFiltersSimple");
                Add(__instance,"AIMax_Slider","RandomLordFiltersAdvanced");
            }
            catch(Exception e){Plugin.Log.LogError(e);}
        }
        static void Add(FRONT_Multiplayer owner,string name,string id)
        {
            var anchor=(FrameworkElement)owner.FindName(name);
            var parent=(Panel)anchor.Parent;
            foreach(var item in parent.Children)
                if(item is FrameworkElement element && element.Name==id)
                {element.DataContext=instance;return;}
            var view=OriginalUi.Element("Lobby",id,parent);
            view.DataContext=instance;
            parent.Children.Insert(parent.Children.IndexOf(anchor)+1,view);
        }
        internal static void Install()
        {
            Plugin.Patches.Patch(AccessTools.Method(typeof(FRONT_Multiplayer),"doOpen"),
                postfix:new HarmonyMethod(typeof(RandomFilters),nameof(Attach)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(FRONT_Multiplayer),"SkirmishAIAddClick",new[]{typeof(string)}),
                prefix:new HarmonyMethod(typeof(RandomFilters),nameof(Filter)){priority=Priority.First});
        }
        static bool Filter(FRONT_Multiplayer __instance,string __0)
        {
            if(!RandomOpponentLobbyPolicy.TryGetRandomOpponentCount(__0,out int count) ||
                FRONT_Multiplayer.coopGame || FRONT_Multiplayer.customCoopGame || __instance.trailMakerMode ||
                __instance.singlePlayerCoop)return true;
            try { instance.ReplaceOpponents(__instance,count); }
            catch(Exception ex){Plugin.Log.LogError(ex);}
            return false;
        }
        void ReplaceOpponents(FRONT_Multiplayer self,int count)
        {
            if(!Host(self))return;
            Populate(self,count);
        }
        void Populate(FRONT_Multiplayer self,int count)
        {
            if(Platform_Multiplayer.Instance?.activeLobby!=self.currentLobby || !TryGetMaximumAiCount(self,out var maximum) || maximum<1)return;
            var candidates=BuildRandomLordCandidates();
            if(candidates.Count==0)return;
            var lobby=self.currentLobby;
            var humans=CaptureHumanMembers(self);
            var remove=lobby.members.Where(m=>m!=null && m.GetSteamID()<1000 &&
                RandomOpponentLobbyPolicy.IsRemovableAi(m.SkirmishMember,m.SkirmishHumanMember)).ToArray();
            if(humans.Count!=lobby.CountHumanPlayers() || remove.Length!=lobby.CountAIPlayers() ||
                humans.Count+remove.Length!=lobby.members.Count || self.AIVs.Length<maximum+humans.Count)return;
            var random=new Random();
            var speech=MultiplayerPlayKickSpeechField.GetValue(self);
            try
            {
                try
                {
                    MultiplayerPlayKickSpeechField.SetValue(self,false);
                    foreach(var old in remove)
                    {
                        if(!Host(self) || self.currentLobby!=lobby || Platform_Multiplayer.Instance?.activeLobby!=lobby || old.SkirmishHumanMember || !old.SkirmishMember)return;
                        Platform_Multiplayer.Instance.kickSkirmishPlayer(old.GetSteamID());
                    }
                }
                finally{ MultiplayerPlayKickSpeechField.SetValue(self,speech); }
                if(lobby.CountAIPlayers()!=0 || !VerifyHumanMembers(self,humans,"after removal"))return;
                for(int i=0;i<Math.Min(maximum,count);i++)
                {
                    if(!Host(self) || self.currentLobby!=lobby || Platform_Multiplayer.Instance?.activeLobby!=lobby || !TryGetMaximumAiCount(self,out var cap) ||
                        lobby.CountAIPlayers()>=cap || !VerifyHumanMembers(self,humans,"before add"))return;
                    var choice=candidates[random.Next(candidates.Count)];
                    var member=choice.CustomLord==null
                        ? Platform_Multiplayer.Instance.AddSkirmishPlayerLocal(choice.BuiltInLordType)
                        : Platform_Multiplayer.Instance.AddCustomSkirmishPlayerLocal(choice.CustomLord);
                    if(member==null)return;
                    UpdateSteamMappings(self);
                    if(choice.CustomLord!=null)FinalizeIdentity(self,member);
                    int player=lobby.getThisPlayerFromSteamID(member.GetSteamID());
                    if(player<1 || player>self.AIVs.Length || humans.Any(h=>h.PlayerId==player))
                        throw new InvalidOperationException("Invalid AI slot");
                    var slot=self.AIVs[player-1];
                    if(choice.CustomLord==null)slot.Init(choice.BuiltInLordType,string.Empty);
                    else InitializeAivInfo(slot,member,choice.CustomLord);
                    if(saved.Count>0)Restore(slot);
                }
            }
            finally
            {
                if(self.currentLobby==lobby && Platform_Multiplayer.Instance?.activeLobby==lobby && Host(self))
                {
                    lobby.validateTeams();
                    UpdateSteamMappings(self);
                    Invoke(self,"ReSortTeamInfo");
                    if(VerifyHumanMembers(self,humans,"before publication"))updateHost(self,false);
                    Invoke(self,"CreateTeamShields");
                    Invoke(self,"UpdateRadarShieldPositions");
                    Invoke(self,"UpdateRandomAIButtons");
                }
            }
        }
        static void Invoke(FRONT_Multiplayer self,string name)=>AccessTools.Method(typeof(FRONT_Multiplayer),name,Type.EmptyTypes).Invoke(self,null);
        private bool TryGetMaximumAiCount(FRONT_Multiplayer self, out int maximumAiCount)
        {
            int playerCap = self == null ? 0 : (int)MultiplayerPlayerCapField.GetValue(self);
            int lobbyMaxPlayers = self?.currentLobby?.iMaxPlayers ?? 0;
            FileHeader selectedHeader = self == null
                ? null
                : MultiplayerSelectedMpHeaderField.GetValue(self) as FileHeader;
            int selectedMapMaxPlayers = selectedHeader == null
                ? 0
                : (int)FileHeaderMaxPlayersField.GetValue(selectedHeader);
            int humanCount = self?.currentLobby?.CountHumanPlayers() ?? 0;
            return RandomOpponentLobbyPolicy.TryGetMaximumAiCount(
                playerCap,
                lobbyMaxPlayers,
                selectedMapMaxPlayers,
                FRONT_Multiplayer.customCoopGame,
                FRONT_Multiplayer.skirmishGame,
                false,
                humanCount,
                out maximumAiCount);
        }


        private List<RandomLordCandidate> BuildRandomLordCandidates()
        {
            var candidates = new List<RandomLordCandidate>();
            if (includeBuiltInLords)
            {
                for (int lordType = 0; lordType < 29; lordType++)
                {
                    if (IsBuiltInLordAvailable(lordType))
                        candidates.Add(RandomLordCandidate.ForBuiltIn(lordType));
                }
            }

            if (includeLocalCustomLords || includeWorkshopCustomLords)
            {
                foreach (CustomisationFileManager.CustomLord lord in
                    CustomisationFileManager.Instance.GetCustomLords())
                {
                    if (lord == null ||
                        string.IsNullOrEmpty(lord.lordName) ||
                        lord.configs == null || lord.configs.Count == 0 ||
                        lord.aivs == null || lord.aivs.Count == 0)
                    {
                        continue;
                    }

                    bool sourceEnabled = lord.workshop
                        ? includeWorkshopCustomLords
                        : includeLocalCustomLords;
                    if (sourceEnabled && IsValid(lord))
                        candidates.Add(RandomLordCandidate.ForCustom(lord));
                }
            }

            return candidates;
        }

        private static bool IsBuiltInLordAvailable(int lordType)
        {
            // Frontend lord indices start at zero and therefore do not match AILords,
            // whose zero value is SK_NULL.
            switch (lordType)
            {
                case 20:
                case 21:
                    return FrontendMenus.DLC1Owned;
                case 22:
                case 23:
                    return FrontendMenus.DLC2Owned;
                case 25:
                case 26:
                    return FrontendMenus.DLC3Owned;
                case 27:
                case 28:
                    return FrontendMenus.DLC4Owned;
                default:
                    return true;
            }
        }


        private static List<HumanLobbyMemberSnapshot> CaptureHumanMembers(FRONT_Multiplayer self)
        {
            var snapshots = new List<HumanLobbyMemberSnapshot>();
            if (self?.currentLobby?.members == null)
                return snapshots;

            foreach (Platform_Multiplayer.MPLobbyMember member in self.currentLobby.members)
            {
                if (member == null || member.SkirmishMember && !member.SkirmishHumanMember)
                    continue;

                snapshots.Add(new HumanLobbyMemberSnapshot(
                    member.GetSteamID(),
                    self.currentLobby.getThisPlayerFromSteamID(member.GetSteamID()),
                    member.colourID,
                    self.currentLobby.getTeam(member)));
            }

            return snapshots;
        }

        private bool VerifyHumanMembers(
            FRONT_Multiplayer self,
            List<HumanLobbyMemberSnapshot> snapshots,
            string phase)
        {
            if (self?.currentLobby?.members == null || snapshots == null)
                return false;

            foreach (HumanLobbyMemberSnapshot snapshot in snapshots)
            {
                Platform_Multiplayer.MPLobbyMember current = null;
                foreach (Platform_Multiplayer.MPLobbyMember member in self.currentLobby.members)
                {
                    if (member != null && member.GetSteamID() == snapshot.SteamId)
                    {
                        current = member;
                        break;
                    }
                }

                int currentPlayerId = current == null
                    ? 0
                    : self.currentLobby.getThisPlayerFromSteamID(current.GetSteamID());
                int currentTeam = current == null ? -1 : self.currentLobby.getTeam(current);
                int currentColour = current == null ? -1 : current.colourID;
                if (current == null ||
                    (current.SkirmishMember && !current.SkirmishHumanMember) ||
                    currentPlayerId != snapshot.PlayerId ||
                    currentColour != snapshot.ColourId ||
                    currentTeam != snapshot.Team)
                {
                    Plugin.Log.LogError($"Bugfixes and QoL detected a changed human lobby member {phase}; " +
                        $"steamId={snapshot.SteamId}, player={snapshot.PlayerId}->{currentPlayerId}, " +
                        $"colour={snapshot.ColourId}->{currentColour}, team={snapshot.Team}->{currentTeam}. " +
                        "Random-opponent processing was stopped.");
                    return false;
                }
            }

            return true;
        }


        private void SetFilter(ref bool field, bool value, string propertyName)
        {
            if (field == value)
                return;

            field = value;
            OnPropertyChanged(propertyName);
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private sealed class RandomLordCandidate
        {
            private RandomLordCandidate(int builtInLordType, CustomisationFileManager.CustomLord customLord)
            {
                BuiltInLordType = builtInLordType;
                CustomLord = customLord;
            }

            public int BuiltInLordType { get; }
            public CustomisationFileManager.CustomLord CustomLord { get; }

            public static RandomLordCandidate ForBuiltIn(int lordType)
            {
                return new RandomLordCandidate(lordType, null);
            }

            public static RandomLordCandidate ForCustom(CustomisationFileManager.CustomLord lord)
            {
                return new RandomLordCandidate(-1, lord);
            }
        }

        private sealed class HumanLobbyMemberSnapshot
        {
            public HumanLobbyMemberSnapshot(ulong steamId, int playerId, int colourId, int team)
            {
                SteamId = steamId;
                PlayerId = playerId;
                ColourId = colourId;
                Team = team;
            }

            public ulong SteamId { get; }
            public int PlayerId { get; }
            public int ColourId { get; }
            public int Team { get; }
        }


        internal static bool IsValid(CustomisationFileManager.CustomLord lord) =>
            lord != null &&
            !string.IsNullOrWhiteSpace(lord.lordName) &&
            lord.aivs != null && lord.aivs.Count > 0 &&
            lord.aivs[0]?.data != null && lord.aivs[0].data.Length > 0 &&
            lord.configs != null && lord.configs.Count > 0 && lord.configs[0] != null;

        internal static void UpdateSteamMappings(FRONT_Multiplayer owner) =>
            UpdateSteamMappingsMethod.Invoke(owner, null);

        internal static void FinalizeIdentity(
            FRONT_Multiplayer owner,
            Platform_Multiplayer.MPLobbyMember member)
        {
            ulong[] mappings = owner.currentLobby.this_player_to_SteamID_mapping;
            for (int slotIndex = 0; slotIndex < mappings.Length; slotIndex++)
            {
                if (mappings[slotIndex] != member.GetSteamID())
                    continue;

                ulong temporarySteamId = member.GetSteamID();
                member.SetValidCustomLordType(slotIndex, member.GetLordSubType());
                mappings[slotIndex] = member.GetSteamID();
                owner.currentLobby.switchTeamID(temporarySteamId, member.GetSteamID());
                return;
            }

            throw new InvalidOperationException("The custom-lord Steam mapping could not be finalized.");
        }

        internal static void InitializeAivInfo(
            FRONT_Multiplayer.MPAIVInfo info,
            Platform_Multiplayer.MPLobbyMember member,
            CustomisationFileManager.CustomLord lord)
        {
            info.Init(member.GetLordType(), lord.lordName);
            info.lordConfig = lord.configs[0];
            info.aivs.Add(lord.aivs[0]);
            info.imageData = lord.imageData;
            info.image = lord.image;
        }

    }
    }
}
