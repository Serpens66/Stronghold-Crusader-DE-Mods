using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Automation;
using APIShared.Economy;
using APIShared.Units.AiMilitary;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AiRaidRecruitmentTest
{
    [BepInPlugin(Guid, "AI Raid Recruitment Test", "0.1.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    [BepInDependency("fixes")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "AiRaidRecruitmentTest_Serp";
        private const string Scenario = "raid-recruitment";

        private void Awake()
        {
            string path = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(path)) return;
            string[] lines = File.ReadAllLines(path);
            if (lines.Length != 2 || lines[1] != Scenario || !System.Guid.TryParseExact(lines[0], "N", out var id)) return;
            File.Delete(path);
            var log = Logger;
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ =>
            {
                var test = new Fixture(log);
                test.Register();
                api.Ui.TryPost(() => api.Automation.Start(id, test.Steps(), log, quitWhenDone: true));
            });
        }
    }

    internal sealed class Fixture
    {
        private const int RecruitmentContinuationRva = 0x40C02;
        private const eChimps Recruit = eChimps.CHIMP_TYPE_ARAB_SWORDSMAN;
        private readonly ManualLogSource log;
        private readonly HashSet<uint> before = new HashSet<uint>();
        private AiMarketRegistration observer;
        private string error;
        private bool observed;
        private int owner, outpost, goldBefore;
        private int attempts;
        private int goldPaid;
        private uint recruitedGlobal, finalCursor;
        private IntPtr profileAddress;
        private InternalAIC originalProfile;
        private AIRecruitmentMode originalMode;
        private uint originalIndex, originalCadence;
        private uint originalOutpost, originalRecruitGate, originalEnabled;

        internal Fixture(ManualLogSource log) => this.log = log;

        internal void Register()
        {
            if (!AiRaidAdmission.TryRegister(Plugin.Guid, "tunneler", eChimps.CHIMP_TYPE_TUNNELER, AiRaidProfile.Melee,
                () => true, out error)) return;
            if (AiMarketEvents.TryRegister(Plugin.Guid, "recruitment", Begin, End, out observer, out error,
                onFailure: exception => Volatile.Write(ref error, exception.ToString())))
                error = null;
        }

        internal IEnumerable<AutomationStep> Steps()
        {
            yield return new AutomationStep("start fixed Saladin skirmish", TimeSpan.FromSeconds(110), Start);
            yield return new AutomationStep("verify Fixes and arrange recruitment", TimeSpan.FromSeconds(60), Prepare, missionBound: true);
            yield return new AutomationStep("prove the second raid entry is recruited", TimeSpan.FromSeconds(110), Observe, missionBound: true);
            yield return new AutomationStep("leave test world", TimeSpan.FromSeconds(30), ReturnToMenu);
        }

        private IEnumerable<AutomationWait> Start(AutomationRun run)
        {
            Require(error == null, error);
            var ai = new SkirmishAiSlot(AILords.SK_SALADIN)
            {
                Placement = new SkirmishSlotPlacement(1, 2),
                Aivs = new[] { new SkirmishAiv(variant: 2) },
                AivRotationDegrees = 0
            };
            return run.StartSkirmish(new SkirmishStartOptions("4spielerkarte.map", new[] { ai })
            {
                Human = new SkirmishSlotPlacement(0, 1),
                PeaceTimeMinutes = 0, GameSpeed = 80, StartingGoods = SkirmishStartingGoods.Medium,
                AutosaveMinutes = 0, PrebuiltCastles = false, AutoTrade = false, ExtremeTroops = false
            });
        }

        private IEnumerable<AutomationWait> Prepare(AutomationRun run)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            yield return AutomationWait.Until("briefing visible", () => MainViewModel.Instance.Show_HUD_Briefing);
            MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            yield return run.WaitForTicks(mission, 10);
            VerifyHooks();
            Director.instance.SetPausedState(true);
            var location = run.InSimulation(mission, FindOpponentKeep);
            outpost = PlaceOutpost(run, location.Item1, location.Item2);
            Require(run.InSimulation(mission, () =>
            {
                SpawnPeasants(location.Item1, location.Item2);
                return GamePlayerManagerAPI.Instance.SetPlayerGold(owner, 10000);
            }),
                "Could not fund the fixture.");
            Note($"fixture player={owner} outpost={outpost} list={eChimps.CHIMP_TYPE_TUNNELER},{Recruit}");
            observer.SetEnabled(true);
            Director.instance.SetEngineFrameRate(250);
            Director.instance.SetPausedState(false);
        }

        private void VerifyHooks()
        {
            Require(Chainloader.PluginInfos.TryGetValue("fixes", out var fixes), "Fixes plugin is missing.");
            var option = new ConfigDefinition("EnableMissingHorsePurchasingFix", "Enabled");
            Require(fixes.Instance.Config.TryGetEntry(option, out ConfigEntry<bool> enabled) && enabled.Value,
                "Fixes horse-purchasing correction is disabled.");
            IntPtr module = GetModuleHandle("CrusaderDE.dll");
            Require(module != IntPtr.Zero, "Native game module is missing.");
            byte first = Marshal.ReadByte(module, RecruitmentContinuationRva);
            byte second = Marshal.ReadByte(module, RecruitmentContinuationRva + 1);
            Require(first == 0xE9 || (first == 0xFF && second == 0x25), "Fixes continuation does not begin with its installed jump.");
            var raid = typeof(AiRaidAdmission).Assembly.GetType("APIShared.Units.AiMilitary.Native.AiRaidAdmissionNative", true);
            const BindingFlags property = BindingFlags.Static | BindingFlags.NonPublic;
            Require((bool)raid.GetProperty("HasLiveEntries", property).GetValue(null) &&
                (bool)raid.GetProperty("IsActive", property).GetValue(null), "All three APIShared raid hooks must be live and active.");
            Require(AiMarketEvents.CheckIntegrity(), "The existing recruitment observer is unavailable.");
            Note($"hooks fixes={fixes.Metadata.Version} continuation={first:X2}{second:X2} raid-live=true raid-active=true");
        }

        private unsafe Tuple<int, int> FindOpponentKeep()
        {
            var players = GamePlayerManagerAPI.Instance;
            for (int player = 1; player <= GamePlayerManagerAPI.MAX_PLAYERS; player++)
                if (players.IsAIPlayer(player) && players.GetAILord(player) == Enums.AILords.SK_SALADIN)
                {
                    Require(owner == 0, "The fixture must contain one Saladin.");
                    owner = player;
                }
            Require(owner != 0, "The fixture AI is missing.");
            Require(players.TryGetPlayerResourcesById(owner, out var resources) && resources->r_TunnelersGuildId == 0,
                "The fixture AI has a Tunneler's Guild.");
            Require(BuildingAccess.TryGetById(players.GetPlayerKeepId(owner), out var keep, out _) &&
                keep->r_PlayerIdOwner == owner, "The fixture AI has no live keep.");
            return Tuple.Create((int)keep->r_TilePositionXBegin, (int)keep->r_TilePositionYBegin);
        }

        private int PlaceOutpost(AutomationRun run, int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int dy = 8; dy <= 32; dy += 4)
                for (int dx = -24; dx <= 24; dx += 4)
                    if (tiles.IsTileInsideMapBounds(x + dx, y + dy) &&
                        run.TrySpawnBuilding(run.CurrentMission, owner, x + dx, y + dy, eMappers.MAPPER_OUTPOST_ARAB,
                            0, out int id, out _))
                        return id;
            throw new InvalidOperationException("No legal Arabian outpost site near the fixture keep.");
        }

        private void SpawnPeasants(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            int spawned = 0;
            for (int dy = 4; dy <= 24 && spawned < 4; dy += 2)
                for (int dx = -12; dx <= 12 && spawned < 4; dx += 2)
                {
                    if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) continue;
                    int tile = tiles.GetTileId(x + dx, y + dy);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetChimpLayer()[tile] != 0) continue;
                    long id = GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x + dx, y + dy,
                        tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_PEASANT);
                    if (id > 0) spawned++;
                }
            Require(spawned == 4, $"Expected four disposable fixture peasants; spawned {spawned}.");
        }

        private unsafe long Begin(AiMarketContext context)
        {
            if (context.Operation != AiMarketOperation.Recruitment || context.PlayerId != owner ||
                Volatile.Read(ref observed) || Volatile.Read(ref error) != null)
                return 0;
            Interlocked.Increment(ref attempts);
            var players = GamePlayerManagerAPI.Instance;
            Require(players.TryGetPlayerResourcesById(owner, out var resources), "The observer lost the fixture player.");
            Require(resources->r_TunnelersGuildId == 0, "The AI has acquired a guild.");
            if (resources->r_AILastStandPhase != 0 ||
                !BuildingAccess.TryGetById(outpost, out var building, out _) ||
                building->r_PlayerIdOwner != owner || building->r_BuildingType != eStructs.STRUCT_OUTPOST_ARAB ||
                building->r_AliveState != AliveState.IsAlive)
                return 0;
            Require(resources->r_AILordMinusOne > 0, "The AIC identity is missing.");
            var profiles = GameAIManagerAPI.Instance.GetAICArray();
            long start = profiles.GetArrayAddress().ToInt64();
            long address = context.ProfileRoot.ToInt64() + ((long)resources->r_AILordMinusOne - 1) * sizeof(InternalAIC);
            long relative = address - start;
            Require(start != 0 && relative >= 0 && relative % sizeof(InternalAIC) == 0 &&
                relative / sizeof(InternalAIC) < profiles.Length, "Recruitment profile does not resolve in the public AIC array.");
            before.Clear();
            bool eligible = false;
            foreach (ref var unit in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
            {
                if (IsRecruit(in unit)) before.Add(unit.r_GlobalId);
                eligible |= IsEligiblePeasant(in unit);
            }
            if (!eligible) return 0;
            goldBefore = players.GetPlayerGold(owner);
            Require(goldBefore >= 1000, "The fixture no longer has sufficient gold.");

            var profile = (InternalAIC*)address;
            profileAddress = new IntPtr(address);
            originalProfile = *profile;
            originalMode = resources->r_AICombatRecruitmentMode;
            originalIndex = resources->N0000513F; // +0x3104: native harassment-list cursor.
            originalCadence = resources->N0000513D; // +0x30FC: native recruitment cadence counter.
            originalOutpost = resources->r_ArabMercPostId;
            originalRecruitGate = resources->N00004FD9;
            originalEnabled = resources->N0000535B;
            profile->moat_diggers = 0;
            profile->harrasment_trigger_level = 100;
            profile->troop_production_rate1 = profile->troop_production_rate2 = profile->troop_production_rate3 = 0;
            profile->harrasment_troops1 = (int)eChimps.CHIMP_TYPE_TUNNELER;
            profile->harrasment_troops2 = (int)Recruit;
            profile->harrasment_troops3 = (int)eChimps.CHIMP_TYPE_TUNNELER;
            profile->harrasment_troops4 = 0;
            profile->harrasment_troops5 = profile->harrasment_troops6 = 0;
            profile->harrasment_troops7 = profile->harrasment_troops8 = 0;
            resources->r_AICombatRecruitmentMode = AIRecruitmentMode.Harassment;
            resources->N0000513F = resources->N0000513D = 0;
            resources->r_ArabMercPostId = (uint)outpost;
            // 0x40740 checks both player prerequisites before reading the raid list.
            // Open them only for this native call, after verifying a valid outpost and peasant.
            if (resources->N00004FD9 == 0) resources->N00004FD9 = 1;
            if (resources->N0000535B == 0) resources->N0000535B = 1;
            return 1;
        }

        private unsafe void End(AiMarketContext context, long token, bool completed, int result)
        {
            if (token != 1) return;
            var players = GamePlayerManagerAPI.Instance;
            try
            {
                Require(players.TryGetPlayerResourcesById(owner, out var resources), "The recruitment result lost the fixture player.");
                uint cursor = resources->N0000513F;
                resources->r_AICombatRecruitmentMode = originalMode;
                resources->N0000513F = originalIndex;
                resources->N0000513D = originalCadence;
                resources->r_ArabMercPostId = originalOutpost;
                resources->N00004FD9 = originalRecruitGate;
                resources->N0000535B = originalEnabled;
                int paid = goldBefore - players.GetPlayerGold(owner);
                Require(completed && cursor >= 2 && paid > 0, $"Expected two raid entries and a paid recruit, got cursor={cursor} paid={paid}.");
                foreach (ref var unit in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                    if (IsRecruit(in unit) && !before.Contains(unit.r_GlobalId))
                    {
                        finalCursor = cursor;
                        goldPaid = paid;
                        recruitedGlobal = unit.r_GlobalId;
                        Volatile.Write(ref observed, true);
                        return;
                    }
                throw new InvalidOperationException("The native purchase produced no new swordsman or pending swordsman.");
            }
            finally { *(InternalAIC*)profileAddress = originalProfile; }
        }

        private bool IsRecruit(in GameUnit unit) => unit.r_GlobalId != 0 && unit.r_ControllableForPlayerId == owner &&
            unit.r_AliveState == AliveState.IsAlive && (unit.r_UnitChimp == Recruit || unit.r_TransformIntoUnitOfType == Recruit);

        private bool IsEligiblePeasant(in GameUnit unit)
        {
            // Native 0x1819D0 excludes moving (4/5), departing/transforming (0x6A/0x6D/0x6E) peasants.
            return unit.r_AliveState == AliveState.IsAlive && unit.r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT &&
                unit.r_ControllableForPlayerId == owner && unit.r_IsKilledByProjectile == 0 &&
                unit.r_TransformIntoUnitOfType == eChimps.CHIMP_TYPE_NULL &&
                unit.r_AIState != 4 && unit.r_AIState != 5 && unit.r_AIState != 0x6A &&
                unit.r_AIState != 0x6D && unit.r_AIState != 0x6E;
        }

        private IEnumerable<AutomationWait> Observe(AutomationRun run)
        {
            try
            {
                var elapsed = Stopwatch.StartNew();
                var nextStatus = TimeSpan.FromSeconds(5);
                while (!Volatile.Read(ref observed) && Volatile.Read(ref error) == null)
                {
                    if (elapsed.Elapsed >= nextStatus)
                    {
                        Note(run.InSimulation(run.CurrentMission, ReadRecruitmentGates));
                        nextStatus += TimeSpan.FromSeconds(10);
                    }
                    yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(250));
                }
                Require(Volatile.Read(ref error) == null, Volatile.Read(ref error));
                Note($"native recruit player={owner} cursor={finalCursor} paid={goldPaid} type={Recruit} global={recruitedGlobal} prior-outpost={originalOutpost} prior-gates={originalRecruitGate}/{originalEnabled}");
                Note($"passed with Fixes after {attempts} scheduled recruitment calls");
            }
            finally { observer.SetEnabled(false); }
        }

        private unsafe string ReadRecruitmentGates()
        {
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(owner, out var resources), "Fixture resources missing.");
            int eligible = 0;
            foreach (ref var unit in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                if (IsEligiblePeasant(in unit)) eligible++;
            return $"waiting attempts={Volatile.Read(ref attempts)} outpost={resources->r_ArabMercPostId}/{outpost} guild={resources->r_TunnelersGuildId} ready={resources->r_ReadyPeasants} eligible={eligible} gates={resources->N00004FD9}/{resources->N0000535B} last-stand={resources->r_AILastStandPhase}";
        }

        private static IEnumerable<AutomationWait> ReturnToMenu(AutomationRun run)
        {
            var view = MainViewModel.Instance;
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private void Note(string message) => log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] RAID211 {message}");

        private static void Require(bool expected, string message)
        {
            if (!expected) throw new InvalidOperationException(message);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
    }
}
