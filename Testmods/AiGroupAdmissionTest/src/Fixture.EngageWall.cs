using System;
using System.Collections;
using System.Collections.Generic;
using Path = System.IO.Path;
using System.Linq;
using System.Reflection;
using Marshal = System.Runtime.InteropServices.Marshal;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using APIShared.Units;
using APIShared.Units.AiMilitary;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AiGroupAdmissionTest
{
    internal sealed partial class Fixture
    {
        internal const string EngageWallControlScenario = "ai-engage-wall-control";
        internal const string EngageWallFixedScenario = "ai-engage-wall-fixed";
        internal const string EngageWallPhaseFourScenario = "ai-engage-wall-phase4";
        private const string WallMap = "4spielerkarte.map";
        private const string ActiveLord = "DoNothingEngage";
        private const string PassiveLord = "DoNothing";
        private const int WallSiegeUnitCount = 6, EnemyApproaches = 4;
        private const int MaxWallControlTicks = 8500, EnemySeedTick = 4770;
        private string wallEnemySetupFailure;
        private static Fixture armedWallLobby;
        private static Harmony wallLobbyHooks;
        internal bool WallControls, WallControlsFixed, WallPhaseFourOnly;
        private bool wallEnemyControl;
        private int wallCaseVictim, wallEnemyUnit, wallSelectorMisses, wallSelectorHits, wallCandidates, wallSuccessfulRoutes;
        private int wallEnemyRoutes, wallDamageHits, wallPhaseBits, wallCommittedUnits, wallRoutePhaseBits;
        private uint wallEnemyGlobal;
        private readonly HashSet<int> wallNativeApproaches = new HashSet<int>();
        private readonly HashSet<int> fixedWallRoutes = new HashSet<int>();
        private readonly Dictionary<int, (byte Damage, byte Height)> wallBeforeDamage =
            new Dictionary<int, (byte, byte)>();
        private HashSet<int> wallCells;

        internal IEnumerable<AutomationStep> EngageWallSteps()
        {
#if ENGAGE_MELEE_OBSERVATION
            if (!WallControlsFixed && !EngageUnitSelectorProbe.Available)
            {
                yield return new AutomationStep("engage-unit-selector-required", TimeSpan.FromSeconds(10),
                    _ => throw new InvalidOperationException("The audited native unit-selector probe is unavailable."));
                yield break;
            }
            bool hasFix = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("BugfixesAndQoL_Serp");
            if (hasFix != WallControlsFixed)
            {
                yield return new AutomationStep("engage-wall-layout", TimeSpan.FromSeconds(10),
                    _ => throw new InvalidOperationException("Use the isolated package layout for the selected wall test variant."));
                yield break;
            }
            foreach (bool enemy in WallPhaseFourOnly ? new[] { false } : new[] { false, true })
            {
                string name = enemy ? "with-enemy" : "without-enemy";
                yield return new AutomationStep(name + "-lobby", TimeSpan.FromSeconds(90), run => StartWallLobby(run, enemy));
                yield return new AutomationStep(name + "-prepare", TimeSpan.FromSeconds(90), PrepareWallCase, true);
                yield return new AutomationStep(name + "-observe", TimeSpan.FromSeconds(165), ObserveWallCase, true);
                if (!enemy && !WallPhaseFourOnly)
                    yield return new AutomationStep(name + "-menu", TimeSpan.FromSeconds(45), _ => ReturnToMainMenu());
            }
            yield return new AutomationStep("engage-wall-verdict", TimeSpan.FromSeconds(10), Verdict, true);
#else
            yield return new AutomationStep("engage-unit-selector-required", TimeSpan.FromSeconds(10),
                _ => throw new InvalidOperationException("Build this test with EngageMeleeObservation=true."));
#endif
        }

        private IEnumerable<AutomationWait> StartWallLobby(AutomationRun run, bool enemy)
        {
            yield return AutomationWait.Until("ready main menu", MainMenuReady);
            if (wallLobbyHooks == null)
            {
                var harmony = new Harmony(Plugin.Guid + ".engage-wall-lobby");
                var start = AccessTools.Method(typeof(FRONT_Multiplayer), "StartSkirmishGame");
                var setup = AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.setMultiplayerStartingData),
                    new[] { typeof(EngineInterface.MultiplayerSetupData) });
                Require(start != null && setup != null, "The audited Skirmish start entry points are unavailable.");
                harmony.Patch(start, prefix: new HarmonyMethod(typeof(Fixture), nameof(ReadWallLobby)));
                harmony.Patch(setup, prefix: new HarmonyMethod(typeof(Fixture), nameof(SetWallStartPositions)));
                wallLobbyHooks = harmony;
            }

            wallEnemyControl = enemy;
            MainViewModel.Instance.ButtonMainMenuFunction("Custom");
            var view = MainViewModel.Instance;
            yield return AutomationWait.Until("Skirmish map picker", () =>
                view.FRONTMultiplayer?.currentLobby != null &&
                view.FRONTMultiplayer.FindName("MapList") is ListView mapList && mapList.ItemsSource != null);
            var lobby = view.FRONTMultiplayer;
            var maps = (ListView)lobby.FindName("MapList");
            maps.SelectedItem = ((IEnumerable)maps.ItemsSource).OfType<FileRow>()
                .Single(row => string.Equals(Path.GetFileName(row.fileHeader?.filePath), WallMap,
                    StringComparison.OrdinalIgnoreCase));
            lobby.ButtonClicked("EnableSpectatorMode");
            Require(FRONT_Multiplayer.spectatorMode, "The prepared lobby did not enter Spectator mode.");
            foreach (string name in new[] { ActiveLord, PassiveLord })
            {
                lobby.SkirmishAIAddClick("98");
                var picker = lobby.FindName("CustomLordList") as ListView;
                Require(picker?.ItemsSource != null, "The custom-lord picker is unavailable.");
                picker.SelectedItem = ((IEnumerable)picker.ItemsSource).OfType<FileRow>()
                    .Single(row => row.lord?.lordName == name && !row.lord.workshop);
                lobby.ButtonClicked("AddCustomLord");
                yield return AutomationWait.Until(name + " added", () =>
                    lobby.currentLobby.members.Count(member => member.customLordName == name) == 1);
            }
            long before = run.CurrentMission?.SessionId ?? 0;
            armedWallLobby = this;
            lobby.ButtonClicked("Play");
            yield return AutomationWait.Until("fresh wall fixture Skirmish", () =>
                run.CurrentMission != null && run.CurrentMission.SessionId != before);
        }

        private static void ReadWallLobby(FRONT_Multiplayer __instance)
        {
            var fixture = armedWallLobby;
            if (fixture == null) return;
            var lobby = __instance.currentLobby;
            var active = lobby.members.Single(member => member.customLordName == ActiveLord);
            var passive = lobby.members.Single(member => member.customLordName == PassiveLord);
            fixture.engageOwner = lobby.getThisPlayerFromSteamID(active.id.m_SteamID);
            fixture.wallCaseVictim = lobby.getThisPlayerFromSteamID(passive.id.m_SteamID);
            Require(fixture.engageOwner == 1 && fixture.wallCaseVictim == 2,
                "The installed custom-lord roster has different starting player IDs.");
            var field = typeof(FRONT_Multiplayer).GetField("MPsetupData", BindingFlags.Instance | BindingFlags.NonPublic);
            var setup = field?.GetValue(__instance) as EngineInterface.MultiplayerSetupData;
            Require(setup != null, "The audited Skirmish setup object is unavailable.");
            setup.peacetime = 0;
            setup.advopt_pre_build = 1;
        }

        private static void SetWallStartPositions(EngineInterface.MultiplayerSetupData setupData)
        {
            var fixture = armedWallLobby;
            if (fixture == null) return;
            armedWallLobby = null;
            int[] order = setupData.start_keep_location_order;
            int empty = order.First(value => value < 0);
            int[,] keeps = GameData.Instance.Keep_Locations;
            int[] sites = Enumerable.Range(0, order.Length).Where(index => keeps[index, 0] >= 0).Take(2).ToArray();
            Require(sites.Length == 2, "The map is missing the two prepared keep positions.");
            for (int i = 0; i < order.Length; i++) order[i] = empty;
            order[sites[0]] = fixture.engageOwner - 1;
            order[sites[1]] = fixture.wallCaseVictim - 1;
            for (int i = 0; i < setupData.preferredAIVs.Length; i++) setupData.preferredAIVs[i] = 100;
        }

        private IEnumerable<AutomationWait> PrepareWallCase(AutomationRun run)
        {
            Require(ApiShared.ForMod(Plugin.Guid).TryGetAiMilitary(out api, out var diagnostic),
                "Military admission unavailable: " + diagnostic?.Reason);
            engageMission = run.CurrentMission;
            Require(!engageMission.Mode.IsRealMultiplayer && !engageMission.IsEditor && !engageMission.IsSave,
                "This fixture must create a fresh local Skirmish.");
            foreach (var wait in EnterMission(run)) yield return wait;
            foreach (var wait in run.SetPause(engageMission, false)) yield return wait;
            yield return run.WaitForTicks(engageMission, 140);
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
            run.InSimulation(engageMission, () =>
            {
                owner = engageOwner;
                siegeTarget = wallCaseVictim;
                ResetWallCase();
                BuildWallCase();
                var options = api.GetOptions(owner, eChimps.CHIMP_TYPE_SWORDSMAN, false);
                Require(options.Any(option => option.Role == AiMilitaryRole.SiegeShock && option.IsAvailable),
                    "The loaded DoNothingEngage configuration does not admit SiegeShock swordsmen.");
                SpawnBatch("wall-case", "shock", eChimps.CHIMP_TYPE_SWORDSMAN,
                    new AiMilitaryAssignment(AiMilitaryRole.SiegeShock, AiRecruitmentMode.Regular), WallSiegeUnitCount);
                return true;
            });
            foreach (var wait in run.SetPause(engageMission, false)) yield return wait;
            yield return AutomationWait.Until("the six native Spectator-path admissions complete",
                () => probes.Count == WallSiegeUnitCount && probes.All(probe => probe.Final != null));
            run.InSimulation(engageMission, () =>
            {
                CheckAdmissions("wall-case");
                Require(probes.All(probe => probe.Final.Status == AiMilitaryAssignmentStatus.Applied),
                    "All six fixture members must be admitted.");
                CheckWallCaseRoster();
                return true;
            });
        }

        private void ResetWallCase()
        {
            lock (probes) probes.Clear();
            wallEnemyUnit = wallSelectorMisses = wallSelectorHits = wallCandidates = wallSuccessfulRoutes = wallEnemyRoutes = wallDamageHits = wallPhaseBits = wallCommittedUnits = wallRoutePhaseBits = 0;
            wallEnemyGlobal = 0;
            wallEnemySetupFailure = null;
            engageStrategicInvocation = 0;
            engageTaskOwner = engageTaskTarget = 0;
            engageDetailedLines = engageDispatches = engageAttackPosts = engageRouteReturns = 0;
            engageSaturated = false;
            engagePhaseCurrent = false;
            wallBeforeDamage.Clear();
            wallNativeApproaches.Clear();
            fixedWallRoutes.Clear();
            wallCells = new HashSet<int>();
        }

        private unsafe void BuildWallCase()
        {
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            Require(players.IsAIPlayer(owner) && players.IsAIPlayer(wallCaseVictim) &&
                players.GetPlayerTeam(owner) != players.GetPlayerTeam(wallCaseVictim) && LordAlive(owner) && LordAlive(wallCaseVictim),
                "The test requires two living enemy AI lords.");
            var attacker = players.GetPlayerKeepPosition(owner);
            var defender = players.GetPlayerKeepPosition(wallCaseVictim);
            Require(attacker.X == 283 && attacker.Y == 403 && defender.X == 403 && defender.Y == 282,
                $"The prepared keep positions changed: {attacker.X},{attacker.Y} and {defender.X},{defender.Y}.");
            for (int i = 0; i < 15; i++) players.TryAddGood(wallCaseVictim, eGoods.STORED_STONE_BLOCKS, 25);
            foreach (var line in new[] { (394,291,417,291), (394,269,417,269), (394,269,394,291), (417,269,417,291) })
            {
                buildings.CreateWall(wallCaseVictim, line.Item1, line.Item2, line.Item3, line.Item4, eMappers.MAPPER_WALL);
                for (int x = line.Item1, y = line.Item2; ; x += Math.Sign(line.Item3 - x), y += Math.Sign(line.Item4 - y))
                {
                    int tile = tiles.GetTileId(x, y);
                    Require(tiles.HasTilePropertyFlag(tile, TilePropertyFlag.IsWall) &&
                        (tiles.GetWallOwnerLayer()[tile] & 7) + 1 == wallCaseVictim,
                        $"Native wall placement failed at {x},{y}.");
                    wallCells.Add(tile);
                    if (x == line.Item3 && y == line.Item4) break;
                }
            }

            Require(PathComponentRefresh.TryRefresh(force:true, out bool rebuilt, out string error) && rebuilt, error);
            var navigation = GamePathingManagerAPI.Instance;
            var source = players.GetPlayerKeepDoorPosition(owner);
            var keep = players.GetPlayerKeepDoorPosition(wallCaseVictim);
            int outside = navigation.GetPathComponentGrid()[tiles.GetTileId(source.X, source.Y)];
            int inside = navigation.GetPathComponentGrid()[tiles.GetTileId(keep.X, keep.Y)];
            int stand = navigation.GetPathComponentGrid()[tiles.GetTileId(403, 292)];
            Require(outside > 0 && inside > 0 && stand > 0 && navigation.ArePathComponentsConnected(owner, outside, stand) &&
                !navigation.ArePathComponentsConnected(owner, outside, inside),
                "The defender enclosure or outside wall approach does not have the prepared path connectivity.");

            engageActive = true;
            log($"WALL_FIXTURE enemy={wallEnemyUnit}/{wallEnemyGlobal} attacker={owner} victim={wallCaseVictim} cells={wallCells.Count} PCL={outside}/{inside}/{stand}");
        }

        private unsafe void SeedWallEnemy(int tick)
        {
            if (!wallEnemyControl || wallEnemyUnit != 0 || wallEnemySetupFailure != null || tick < EnemySeedTick) return;
            try
            {
                Require(tick == EnemySeedTick && TryReadEngageGroup(out _, out int phase, out int victim, out _) &&
                    phase == 5 && victim == wallCaseVictim, "The positive control did not reach its phase-5 spawn checkpoint.");
                const int x = 403, y = 294;
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(x, y);
                Require(tiles.IsTileWalkableAndUnoccupied(tile) && tiles.GetTileUnitId(tile) == 0,
                    "The single enemy objective cannot be spawned on its prepared tile.");
                wallEnemyUnit = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(wallCaseVictim, wallCaseVictim,
                    x, y, tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_PIKEMAN));
                GameUnit* unit = null;
                Require(wallEnemyUnit > 0 && UnitAccess.TryGetById(wallEnemyUnit, out unit, out _) &&
                    unit->r_GlobalId != 0, "The single enemy military unit did not spawn.");
                wallEnemyGlobal = unit->r_GlobalId;
                EmitEngage($"ENEMY_SEED unit={wallEnemyUnit}/{wallEnemyGlobal} at={x},{y} tick={tick}");
            }
            catch (Exception error) { wallEnemySetupFailure = error.Message; }
        }

        private unsafe void CheckWallCaseRoster(bool requireEveryMember = true)
        {
            var players = GamePlayerManagerAPI.Instance;
            var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            var expected = new HashSet<uint>(probes.Select(probe => probe.Unit.GlobalId));
            int actual = 0, unexpected = 0;
            for (int i = 0; i < units.Length; i++)
            {
                ref GameUnit unit = ref units[i];
                if (unit.r_AliveState != AliveState.IsAlive || unit.r_GlobalId == 0 || unit.r_IsKilledByProjectile != 0)
                    continue;
                if (unit.r_ControllableForPlayerId == owner && unit.r_UnitChimp == eChimps.CHIMP_TYPE_SWORDSMAN)
                {
                    if (expected.Contains(unit.r_GlobalId)) actual++;
                    else unexpected++;
                }
                if (unit.r_ControllableForPlayerId == wallCaseVictim && unit.r_UnitChimp == eChimps.CHIMP_TYPE_PIKEMAN &&
                    unit.r_GlobalId != wallEnemyGlobal) unexpected++;
            }
            Require(expected.Count == WallSiegeUnitCount && actual >= (requireEveryMember ? expected.Count : 2) &&
                unexpected == 0 && LordAlive(wallCaseVictim) &&
                players.IsAIPlayer(wallCaseVictim),
                $"Unexpected recruit or missing fixture member, count={actual} unexpected={unexpected}.");
        }

        private IEnumerable<AutomationWait> ObserveWallCase(AutomationRun run)
        {
            using (BuildingR3EventHooks.OnBuildingTileTakeDamage.Observable.Subscribe(ObserveWallDamage))
            {
                for (int elapsed = 0; elapsed < MaxWallControlTicks; elapsed += 100)
                {
                    yield return run.WaitForTicks(engageMission, 100);
                    Require(wallEnemySetupFailure == null, wallEnemySetupFailure);
                    if (WallControlsFixed && !wallEnemyControl && fixedWallRoutes.Count > wallCommittedUnits)
                        wallCommittedUnits = Math.Max(wallCommittedUnits, run.InSimulation(engageMission, CountCommittedWallOrders));
                    if (wallEnemyControl ? wallSelectorHits > 0 || WallControlsFixed && wallEnemyRoutes > 0 :
                        wallCandidates > 0 && (WallControlsFixed ? wallSuccessfulRoutes > 0 && wallDamageHits > 0 : wallSelectorMisses > 0))
                        break;
                }
            }
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
            run.InSimulation(engageMission, () => { CheckWallCaseRoster(requireEveryMember: !wallEnemyControl); return true; });
            log($"WALL_CONTROL_RESULT fixed={WallControlsFixed} enemy={wallEnemyControl} phaseMask={wallPhaseBits} routePhaseMask={wallRoutePhaseBits} " +
                $"dispatch={engageDispatches} hits={wallSelectorHits} misses={wallSelectorMisses} wallRows={wallCandidates} " +
                $"wallRoutes={wallSuccessfulRoutes} committed={wallCommittedUnits} enemyRoutes={wallEnemyRoutes} damage={wallDamageHits} {SiegeContext()}");
            StopEngageObservation();
            Require(engageDispatches > 0 && wallPhaseBits != 0 && !engageSaturated, "Missing native phase-4/5 dispatch evidence.");
            if (WallPhaseFourOnly)
                Require(wallRoutePhaseBits == (1 << 4), "The wall approach did not come from an eligible phase-4 dispatch.");
            if (wallEnemyControl)
                Require(WallControlsFixed ? wallEnemyRoutes == EnemyApproaches : wallSelectorHits == EnemyApproaches && wallEnemyRoutes == EnemyApproaches,
                    "Expected four exact approaches to the one added enemy with successful native movement.");
            else if (WallControlsFixed)
                Require(wallCandidates > 0 && wallSuccessfulRoutes > 0 && wallCommittedUnits > 0 && wallDamageHits > 0,
                    "The fixed comparison did not route and damage an eligible native wall.");
            else
                Require(wallCandidates > 0 && wallSelectorMisses > 0 && wallSuccessfulRoutes == 0,
                    "The comparison did not capture a selector miss and a usable wall without a Vanilla wall route.");
        }

        private unsafe int CountCommittedWallOrders()
        {
            int count = 0;
            foreach (int id in fixedWallRoutes)
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) ||
                    unit->r_AIObjectiveRole2 != AITribeObjectiveRole.MoatDiggers ||
                    !wallCells.Contains(unchecked((int)unit->r_AI_ContextTargetBuildingTileId))) continue;
                count++;
            }
            return count;
        }

        private void ReadWallCandidates(int phase)
        {
            wallPhaseBits |= 1 << phase;
            wallNativeApproaches.Clear();
            if (engageTaskOwner != engageOwner || engageTaskTarget != wallCaseVictim ||
                Marshal.ReadInt32(engageImage, WallTargetOwner + engageOwner * WallOwnerStride) != wallCaseVictim)
                return;
            int offset = engageOwner * WallOwnerStride;
            int count = Marshal.ReadInt32(engageImage, WallTasksCount + offset);
            if (count < 0 || count > MaxNativeTaskRows) return;
            var tiles = GameTileManagerAPI.Instance;
            var navigation = GamePathingManagerAPI.Instance;
            var reference = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(engageOwner);
            int outside = navigation.GetPathComponentGrid()[tiles.GetTileId(reference.X, reference.Y)];
            for (int i = 0; i < count; i++)
            {
                int row = WallTasks + offset + i * TaskRowSize;
                int target = Marshal.ReadInt32(engageImage, row);
                int stand = Marshal.ReadInt32(engageImage, row + 4);
                int cost = Marshal.ReadInt32(engageImage, row + 8);
                if (!wallCells.Contains(target) || !tiles.IsValidTileId(stand) || cost >= 9999 ||
                    Marshal.ReadInt32(engageImage, row + 12) != 0) continue;
                int destination = navigation.GetPathComponentGrid()[stand];
                if (destination == 0 || destination != outside) continue;
                wallNativeApproaches.Add(stand);
            }
            wallCandidates = Math.Max(wallCandidates, wallNativeApproaches.Count);
        }

        internal void RecordEngageUnitSelector(int unit, int result)
        {
            if (!WallControls || !engageActive || engageStrategicInvocation == 0 ||
                !probes.Any(probe => probe.Unit.UnitId == unit)) return;
            if (result == 0 && wallNativeApproaches.Count != 0)
                wallSelectorMisses++;
            if (result != 0 && wallEnemyControl && CanIdentifyEnemyTask())
                wallSelectorHits++;
            EmitEngage($"UNIT_SELECTOR unit={unit} result={result} eligibleWallApproaches={wallNativeApproaches.Count} exactEnemy={wallSelectorHits}");
        }

        private unsafe bool CanIdentifyEnemyTask()
        {
            // 111AF0 wrote its selected objective, stand and packed task ID into these three scratch ints.
            int targetTile = Marshal.ReadInt32(engageImage, 0x2E76F18);
            var tiles = GameTileManagerAPI.Instance;
            return wallEnemyUnit > 0 && tiles.IsValidTileId(targetTile) && tiles.GetTileUnitId(targetTile) == wallEnemyUnit &&
                UnitAccess.TryGetById(wallEnemyUnit, out GameUnit* enemy, out _) && enemy->r_GlobalId == wallEnemyGlobal;
        }

        private void RecordWallControlMove(UnitMoveCompletion completion, long tacticalInvocation)
        {
            if (!WallControls || tacticalInvocation == 0 || completion.NativeResult == 0 || !completion.NativeReturned ||
                !completion.IsCurrentWorld || !probes.Any(probe => probe.Unit.UnitId == completion.Context.UnitId))
                return;
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(completion.Context.X, completion.Context.Y)) return;
            int destination = tiles.GetTileId(completion.Context.X, completion.Context.Y);
            bool wall = wallNativeApproaches.Contains(destination);
            bool fixedOrigin = completion.Context.OriginOwnerGuid == "BugfixesAndQoL_Serp";
            if (wall && (!WallControlsFixed || fixedOrigin))
            {
                wallSuccessfulRoutes++;
                if (fixedOrigin)
                {
                    fixedWallRoutes.Add(completion.Context.UnitId);
                    wallRoutePhaseBits |= 1 << engagePhase;
                }
            }
            else if (wallEnemyControl && !wall && !fixedOrigin && CanIdentifyEnemyTask()) wallEnemyRoutes++;
            EmitEngage($"WALL_ROUTE origin={completion.Context.OriginOwnerGuid} unit={completion.Context.UnitId} " +
                $"stand={destination} eligibleWall={wall} fixedOrigin={fixedOrigin}");
        }

        private void ObserveWallDamage(BuildingTileTakeDamageEventArgs args)
        {
            if (!engageActive || args.PlayerIdSource != engageOwner || !wallCells.Contains(args.TileId)) return;
            var tiles = GameTileManagerAPI.Instance;
            if (args.Phase == EventHookPhase.Pre)
            {
                wallBeforeDamage[args.TileId] = (tiles.GetDamageLayer()[args.TileId], tiles.GetHeightLayer()[args.TileId]);
                return;
            }
            if (args.Phase != EventHookPhase.Post || !wallBeforeDamage.TryGetValue(args.TileId, out var before))
                return;
            wallBeforeDamage.Remove(args.TileId);
            if (before != (tiles.GetDamageLayer()[args.TileId], tiles.GetHeightLayer()[args.TileId]))
            {
                wallDamageHits++;
                EmitEngage($"WALL_DAMAGE tile={args.TileId} damageBefore={before.Damage} damageAfter={tiles.GetDamageLayer()[args.TileId]}");
            }
        }
    }
}
