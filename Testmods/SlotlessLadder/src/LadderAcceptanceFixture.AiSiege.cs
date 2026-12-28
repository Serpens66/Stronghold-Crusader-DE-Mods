using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using APIShared.Units.AiMilitary;
using BepInEx.Bootstrap;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        internal static IEnumerable<AutomationStep> CreateAiSiegeSteps(Action<string> note, bool expectSlotless, bool withCover, bool gated = false, bool post = false, bool stress = false, bool chain = false, bool door = false)
        {
            var siege = new AiSiegeProbe(note, expectSlotless, withCover, gated, post, stress, chain, door);
            yield return new AutomationStep("start the controlled AI siege map", TimeSpan.FromSeconds(120), siege.Start);
            yield return new AutomationStep("observe native AI ladder installation and an infantry climb",
                TimeSpan.FromMinutes(8), siege.Observe, true);
        }

        // Called by the paired framework before the mission. Advance only from its shared simulation tick.
        public static IEnumerator<bool> PreparePairedSiege(Action<string> note, string mode)
        {
            var probe = new AiSiegeProbe(note, true, true, gated: true, post: mode == "post" || mode == "building",
                chain: mode == "chain", door: mode == "post", paired: true);
            probe.RegisterOrders();
            return probe.PairedSiege().GetEnumerator();
        }

        private sealed class AiSiegeProbe
        {
            private const string SiegeMap = "4spielerkarte.map";
            private const string MapHash = "17E118C1E809F599C824BAB2EEDDCCFE08F0574C13E5FD1731CA671809B3E9B3";
            // The test-only AIC uses macemen and waits for all counted siege groups at the rally point.
            private const string AttackerAicHash = "FBA375927165C49B84174A5DBB3D0003584F8878B1784D795EEBC858AC776192";
            private const string CoverAicHash = "2CB0CEF613B5BFBC67496BB8712730E05BF9FBB0563BD2C07D0B3AED76B40647";
            private const string DefenderAicHash = "E20D0BDA6B1AC9D97F9A1E2BDE3F26EAC6385C5D49F84BE92915E32152463348";
            private const string EmptyAivHash = "733FCBA924438DC3142EAC8A0326376DE9DD422A0FE0EC2A2F8B7068574A5606";
            private const int InfantryCount = 6;
            private readonly bool paired;
            private int Attacker => paired ? 3 : 1;
            private int Defender => paired ? 1 : 2;
            // 2B2C0 passes this action to 122B40 for the siege ladder tribe.
            // The action tag and the Extender's unit objective-role enum are separate contracts.
            private const int NativeLadderDispatch = 0x3F4;
            private int West, East, North, South;
            private const string LargeHash = "437B6E9FB2E0A196D08FD4784849CB3122F1D711DF153885A177EF11D4BCE8C2";
            private const int StairLength = 6;
            private readonly Action<string> note;
            private readonly bool expectSlotless;
            private readonly bool withCover, gated, post, stress, chain, door;
            private bool doorOrdered, wallOrdered;
            private Actor innerCarrier;
            private int innerY, innerOrder, chainArrivals;
            private bool innerInstalled;
            private readonly HashSet<int> descended = new HashSet<int>();
            private readonly System.Diagnostics.Stopwatch timing = new System.Diagnostics.Stopwatch();
            private int postId, postGroup, postOrders;
            private uint postGroupGlobal;
            private int firstPostOrder, postClimber, lastPostSample, lastPostTarget = -1;
            private bool postArrived;
            private int SecondEnemy => paired ? 2 : 3;
            private int home, lastTarget = -1;
            private bool opened, lordOrder;
            private int innerLane, outerLane;
            private string Marker => (expectSlotless ? "AI_SLOTLESS" : "AI_STOCK") + (withCover ? "_COVER" : "");
            private readonly Dictionary<int, AiMilitaryAssignmentResult> admissions =
                new Dictionary<int, AiMilitaryAssignmentResult>();
            private readonly List<int> wallTiles = new List<int>();
            private readonly Actor[] infantry = new Actor[InfantryCount];
            private readonly int[] climbStarted = new int[InfantryCount];
            private readonly int[] climbArrivals = new int[InfantryCount];
            private Actor carrier, coveringArcher;
            private AiGroupRef coverGroup;
            private int carrierTribe, dispatches, dispatchTick = -1, portalSlot, installedTick = -1, placedTick = -1;
            private int outside, inside, foot, crest, arrivedTick = -1;
            private bool portalRegistered;
            private uint portalSerial;
            private Actor arrived;
            private int lastPhase = -1, lastSampleTick;
            private readonly HashSet<(int Phase, string Kind)> loggedOrders = new HashSet<(int, string)>();
            private readonly HashSet<(int X, int Y)> loggedCoverTargets = new HashSet<(int, int)>();
            private volatile bool observing;

            internal AiSiegeProbe(Action<string> note, bool expectSlotless, bool withCover, bool gated = false, bool post = false, bool stress = false, bool chain = false, bool door = false, bool paired = false)
            {
                this.paired = paired;
                this.note = note;
                this.expectSlotless = expectSlotless;
                this.withCover = withCover;
                this.gated = gated;
                this.post = post;
                this.stress = stress;
                this.chain = chain;
                this.door = door;
            }

            internal void RegisterOrders()
            {
                Require(AiStrategicOrderEvents.TryRegister(Plugin.Guid, "ai-ladder-comparison",
                    order => OnStrategicOrder(order, before: true), order => OnStrategicOrder(order, before: false),
                    out string error), error);
            }

            // Match the passive SP defenders. A human slot starts with guards even on an empty map.
            private unsafe void ClearStartingGuards()
            {
                foreach (int id in UnitAccess.GetAllReallyAliveUnits())
                {
                    if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) ||
                        (unit->r_ControllableForPlayerId != Defender && unit->r_ControllableForPlayerId != SecondEnemy))
                        continue;
                    note($"{Marker}_START player={unit->r_ControllableForPlayerId} id={id} type={unit->r_UnitChimp}");
                    if (unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER || unit->r_UnitChimp == eChimps.CHIMP_TYPE_SPEARMAN)
                        Units.KillUnit(id);
                }
            }

            private unsafe void TracePairedRoute(int tick)
            {
                Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(Attacker, out var own), "AI missing");
                int origin = Region((int)own->r_KeepTileId);
                int entrance = ReadKeepComponent(Attacker);
                note($"{Marker}_ROUTE tick={tick} target={own->r_SiegeAttackTargetPlayerId} origin={origin} " +
                    $"doors={entrance}/{ReadKeepComponent(Defender)} foot={Region(foot)} crest={Region(crest)}");
                Require(entrance > 0 && (ReadKeepComponent(Defender) == Region(crest)) != chain, "invalid entrance components");
            }

            internal IEnumerable<bool> PairedSiege()
            {
                var players = GamePlayerManagerAPI.Instance;
                Require(!players.IsAIPlayer(SecondEnemy) && !players.IsPlayerAlliedTo(Attacker, SecondEnemy),
                    "second opponent must be human and hostile");
                ClearStartingGuards();
                if (post && !door)
                {
                    var keep = players.GetPlayerKeepPosition(Defender);
                    const eMappers mapper = eMappers.MAPPER_GRANARY;
                    GameBuildingManagerAPI.Instance.CreatePrefab(Defender, keep.X - 7, keep.Y - 3, mapper,
                        BuildingScales.GetScale(mapper), 0x0F, true, true);
                }
                BuildEnclosure();
                if (post) PlacePost();
                carrier = SpawnActors(eChimps.CHIMP_TYPE_LADDERMAN, new Actor[1]);
                coveringArcher = SpawnActors(eChimps.CHIMP_TYPE_ARCHER, new Actor[1]);
                SpawnActors(eChimps.CHIMP_TYPE_MACEMAN, infantry);
                while (!Read(carrier).Live || !Read(coveringArcher).Live || !infantry.All(actor => Read(actor).Live))
                    yield return false;
                carrierTribe = CreateSiegeGroup(AITribeStorageRole16.SiegeLaddermen, new[] { carrier }).TribeId;
                Require(Pathing.FindNextComponentTowardDestination(Attacker, home, outside,
                    PathConnectionQueryMode.ExcludeLadderClimb) != 0, "missing home gate");
                coverGroup = CreateSiegeGroup(AITribeStorageRole16.SiegeCover0, new[] { coveringArcher });
                Require(ReadSiegePhase() == 0, "siege began before recruitment");
                ConfirmCover0(Tick(), 0);
                using var orders = ObserveNaturalInfantryOrders();
                observing = true;
                try
                {
                    CreateSiegeGroup(AITribeStorageRole16.SiegeShock, infantry);
                    ConfirmShockGroup(Tick(), 0);
                    int finish = 0;
                    while (true)
                    {
                        int tick = Tick();
                        if (tick % 100 == 0) NoteInfantryState(tick, ReadSiegePhase(), "paired");
                        if (installedTick > 0 && finish == 0 &&
                            (tick == installedTick + 10 || tick == installedTick + 210 || tick == installedTick + 1100))
                            TracePairedRoute(tick);
                        if (finish == 0 && ObserveProgress(tick))
                        {
                            Require(lordOrder && lastTarget == Defender, "no assault on first Lord");
                            if (post) Require(door ? doorOrdered : lastPostTarget > 0, "missing expected outpost order");
                            Require(!ReadPortals().Any(r => r.Class == PathConnectionClass.LadderClimb), "native ladder slot");
                            note($"{Marker}_PAIRED tick={tick} target={lastTarget} installed={installedTick} arrivals={climbArrivals.Count(v => v != 0)} post={postArrived} building={lastPostTarget}");
                            finish = tick + 650;
                        }
                        if (finish > 0 && tick >= finish) yield break;
                        yield return false;
                    }
                }
                finally { observing = false; }
            }

            internal IEnumerable<AutomationWait> Start(AutomationRun run)
            {
                Require(Chainloader.PluginInfos.ContainsKey("Pathfinding_Serp") == expectSlotless,
                    expectSlotless ? "the candidate siege requires Pathfinding" :
                        "the native control requires the isolated test layout without Pathfinding");
                string path = stress ? Path.Combine(BepInEx.Paths.GameRootPath,
                    "Stronghold Crusader Definitive Edition_Data", "StreamingAssets", "Maps", "Back to Back.map")
                    : Path.Combine(ConfigSettings.GetUserMapsPath(), SiegeMap);
                Require(File.Exists(path) && ReadSaveHash(path) == (stress ? LargeHash : MapHash),
                    $"missing or changed enclosure map {path}");
                RegisterOrders();
                foreach (var wait in run.StartSkirmish(new SkirmishStartOptions(path, new[]
                {
                    CreateAiSlot(withCover ? "DoNothingEngageCover" : "DoNothingEngage",
                        withCover ? CoverAicHash : AttackerAicHash, position: 0, team: 1),
                    CreateAiSlot(door ? "DoNothingDoor" : "DoNothing", DefenderAicHash, position: 1, team: 2)
                }.Concat(gated ? new[] { CreateAiSlot("DoNothing", DefenderAicHash, position: 2, team: 2) }
                    : Array.Empty<SkirmishAiSlot>()).ToArray())
                {
                    Spectator = true,
                    PeaceTimeMinutes = 0,
                    GameSpeed = 90,
                    PrebuiltCastles = true,
                    StartingGoods = SkirmishStartingGoods.Medium,
                    AutoTrade = false,
                    AutosaveMinutes = 0,
                    ExtremeTroops = stress
                }))
                    yield return wait;
            }

            private static SkirmishAiSlot CreateAiSlot(string name, string aicHash, int position, int team)
            {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "AppData", "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "CustomLords", name);
                string aic = Path.Combine(directory, name + ".lordjson");
                string aiv = Path.Combine(directory, name + ".aivjson");
                Require(File.Exists(aic) && ReadSaveHash(aic) == aicHash &&
                    File.Exists(aiv) && ReadSaveHash(aiv) == (name == "DoNothingDoor" ? "4C3C308243756498526CB5002AF4C96FBEB95FB061E14D62E24121F48301B44A" : EmptyAivHash),
                    $"the exact test lord {name} and its empty castle must be staged from Testmods/CustomLords");
                return new SkirmishAiSlot(name)
                {
                    Placement = new SkirmishSlotPlacement(position, team),
                    Aic = aic,
                    Aivs = new[] { new SkirmishAiv(aiv) },
                    AivRotationDegrees = 0
                };
            }

            internal IEnumerable<AutomationWait> Observe(AutomationRun run)
            {
                var mission = run.CurrentMission;
                yield return run.WaitForPlayState(mission);
                var view = CrusaderDE.MainViewModel.Instance;
                if (view.Show_HUD_Briefing)
                    view.ButtonBriefingResumeCommand.Execute(null);
                yield return AutomationWait.Until("AI siege briefing closed", () => !view.Show_HUD_Briefing);
                foreach (var wait in run.SetPause(mission, false))
                    yield return wait;
                yield return run.WaitForTicks(mission, 140);
                foreach (var wait in run.SetPause(mission, true))
                    yield return wait;

                var api = ApiShared.ForMod(Plugin.Guid);
                Require(api.TryGetAiMilitary(out var military, out var diagnostic), diagnostic?.Reason);
                run.InSimulation(mission, () =>
                {
                    BuildEnclosure();
                    if (post) PlacePost();
                    carrier = Spawn(military, eChimps.CHIMP_TYPE_LADDERMAN, AiMilitaryRole.SiegeLadders, new Actor[1]);
                    return true;
                });
                foreach (var wait in run.SetPause(mission, false))
                    yield return wait;
                yield return AutomationWait.Until("the Ladderman is admitted before siege recruitment reaches its threshold",
                    () => run.InSimulation(mission, () =>
                    {
                        if (!TryReadAdmission(carrier, out var assignment))
                            return false;
                        if (gated)
                        {
                            home = ReadKeepComponent(Attacker);
                            outside = Region(Tile(West + 9, South + 1));
                            inside = ReadKeepComponent(Defender);
                            int gate = Pathing.FindNextComponentTowardDestination(Attacker, home, outside, PathConnectionQueryMode.ExcludeLadderClimb);
                            note($"{Marker}_GATE home={home} outside={outside} next={gate} records={PortalsToString(ReadPortals())}");
                            Require(gate != 0 && home != outside, "no published home gate");
                        }
                        carrierTribe = assignment.Group.TribeId;
                        Require(ReadSiegePhase() == 0, "AI started its siege before the fixture had admitted the Ladderman");
                        return true;
                    }));

                if (withCover)
                {
                    coveringArcher = run.InSimulation(mission,
                        () => Spawn(military, eChimps.CHIMP_TYPE_ARCHER, AiMilitaryRole.SiegeCover, new Actor[1]));
                    yield return AutomationWait.Until("the original live archer holds native SiegeCover0 before Shock admission",
                        () => run.InSimulation(mission, () =>
                        {
                            if (!TryReadAdmission(coveringArcher, out var assignment))
                                return false;
                            Require(ReadSiegePhase() == 0 && assignment.Assignment.Role == AiMilitaryRole.SiegeCover,
                                "the original Cover0 must be live before the native siege begins");
                            coverGroup = assignment.Group;
                            ConfirmCover0(Tick(), 0);
                            return true;
                        }));
                }

                try
                {
                    using var orders = ObserveNaturalInfantryOrders();
                    run.InSimulation(mission, () =>
                    {
                        observing = true;
                        Spawn(military, eChimps.CHIMP_TYPE_MACEMAN, AiMilitaryRole.SiegeShock, infantry);
                        return true;
                    });
                    int start = run.InSimulation(mission, Tick);
                    bool Sample()
                    {
                        try
                        {
                            return run.InSimulation(mission, () =>
                            {
                                int tick = Tick();
                                Require(tick - start < (stress ? 18000 : 8000), $"AI siege timed out phase={lastPhase} dispatches={dispatches} " +
                                    $"portalSlot={portalSlot} placedTick={placedTick} installedTick={installedTick} " +
                                    $"nativeOrderCategories={loggedOrders.Count} climbers={climbStarted.Count(value => value != 0)} " +
                                    $"arrivals={climbArrivals.Count(value => value != 0)}");
                                if (expectSlotless)
                                {
                                    var records = ReadPortals().Where(r => !gated || r.Class == PathConnectionClass.LadderClimb).ToArray();
                                    Require(records.Length == 0, $"candidate AI siege acquired a native portal: {PortalsToString(records)}");
                                }
                                if (!infantry.All(actor => TryReadAdmission(actor, out _)))
                                    return false;
                                return ObserveProgress(tick);
                            });
                        }
                        catch (InvalidOperationException busy) when (busy.Message.StartsWith("Simulation is busy.", StringComparison.Ordinal))
                        {
                            return false; // The monitor timed out before invoking the sample.
                        }
                    }
                    if (stress)
                    {
                        yield return AutomationWait.Until("AI ladder before load", () => Sample() || installedTick >= 0);
                        foreach (var wait in run.SetPause(mission, true)) yield return wait;
                        run.InSimulation(mission, () => { FillMap(); return true; });
                        foreach (var wait in run.SetPause(mission, false)) yield return wait;
                        // Created troops are NeedsInit until the next simulation update.
                        yield return run.WaitForTicks(mission, 2);
                        int alive = run.InSimulation(mission, () => UnitAccess.GetAllReallyAliveUnits().Length);
                        note($"{Marker}_STRESS size=800 alive={alive}");
                        Require(alive == 9999, $"expected 9999 live units, got {alive}");
                    }
                    yield return AutomationWait.Until("installed AI ladder and verified climbs", Sample);
                    if (chain || gated || post)
                    {
                        foreach (var wait in run.SetPause(mission, true)) yield return wait;
                        foreach (var wait in CaptureView(run, West, North + 2)) yield return wait;
                        if (gated)
                        {
                            foreach (var wait in CaptureView(run, 283, 390)) yield return wait;
                            foreach (var wait in CaptureView(run, 517, 404)) yield return wait;
                        }
                    }
                    if (door && expectSlotless) Require(doorOrdered, "no successful outpost order to Keep door");
                    if (gated)
                        Require(lordOrder && lastTarget == Defender, "expected a successful order to the live first Lord");
                    if (post)
                        note($"{Marker}_POST_RESULT leaderClimbed={postArrived} wall={wallOrdered} door={doorOrdered} building={lastPostTarget}");
                    if (!post || climbArrivals.Any(value => value != 0))
                        note($"{Marker}_ARRIVED actor={arrived} carrier={carrier} tick={arrivedTick} " +
                        $"dispatchTick={dispatchTick} installedTick={installedTick} portal={portalSlot}/{portalSerial} " +
                        $"nativeSlots={(expectSlotless ? 0 : 1)} shockArrivals={climbArrivals.Count(value => value != 0)}");
                }
                finally
                {
                    observing = false;
                }
            }

            private IEnumerable<AutomationWait> CaptureView(AutomationRun run, int x, int y)
            {
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
                for (int i = 0; i < 10; ++i) yield return AutomationWait.NextFrame;
                string file = Path.Combine(Path.GetTempPath(), $"ladder-{Guid.NewGuid():N}.png");
                Require(run.TryCaptureScreenshot(file, out string why), why);
                yield return AutomationWait.Until("ladder view", () => File.Exists(file));
                yield return AutomationWait.NextFrame;
                note($"{Marker}_VIEW {file}");
            }

            private void BuildEnclosure()
            {
                var players = GamePlayerManagerAPI.Instance;
                var attacker = players.GetPlayerKeepPosition(Attacker);
                var defender = players.GetPlayerKeepPosition(Defender);
                Require(players.IsAIPlayer(Attacker) && players.IsAIPlayer(Defender) == !paired &&
                    !players.IsPlayerAlliedTo(Attacker, Defender) &&
                    (stress || (defender.X, defender.Y) == (403, 282) &&
                        ((attacker.X, attacker.Y) == (283, 403) ||
                         paired && (attacker.X, attacker.Y) == (294, 399))),
                    $"unexpected siege roster or keeps: {attacker.X},{attacker.Y} / {defender.X},{defender.Y}");
                West = defender.X - 9;
                East = defender.X + 14;
                North = defender.Y - 13;
                South = defender.Y + 9;
                note($"{Marker}_MAP size={Tiles.GetCurrentMapSize()} keeps={attacker.X},{attacker.Y}/{defender.X},{defender.Y}");
                Require(ReadSiegePhase() == 0 && ReadPortals().Length == 0, "AI siege must begin without a siege or a portal");
                Require(Pathing.CanUnitTypeUsePathConnectionClass(eChimps.CHIMP_TYPE_MACEMAN, PathConnectionClass.LadderClimb),
                    "the native connection-class table refuses macemen on ladders");
                var rows = Enumerable.Range(North + 2, South - North - 3);
                int stairY = rows.FirstOrDefault(y => IsFlatSite(West + 1, y, StairLength, 0, 0));
                int stairWall = West, inward = 1;
                if (stairY == 0)
                {
                    var rejected = new List<string>();
                    // Mods can add prebuilt storage near the keep. Retain the ring and find a free inside landing.
                    stairY = rows.FirstOrDefault(y => IsUsableStairLane(West, y, 1, rejected));
                    if (stairY == 0)
                    {
                        stairWall = East;
                        inward = -1;
                        stairY = rows.FirstOrDefault(y => IsUsableStairLane(East, y, -1, rejected));
                    }
                    if (stairY == 0)
                        throw new InvalidOperationException("The west and east stair lanes are blocked: " + string.Join("; ", rejected));
                }
                int stairStart = stairWall + inward;
                int stairEnd = stairWall + inward * StairLength;
                int landing = stairEnd + inward;
                var buildings = GameBuildingManagerAPI.Instance;
                for (int i = 0; i < 15; i++)
                    players.TryAddGood(Defender, eGoods.STORED_STONE_BLOCKS, 25);
                foreach (var line in new[] { (West, South, East, South), (West, North, East, North),
                    (West, North, West, South), (East, North, East, South) })
                {
                    buildings.CreateWall(Defender, line.Item1, line.Item2, line.Item3, line.Item4, eMappers.MAPPER_WALL);
                    for (int x = line.Item1, y = line.Item2; ; x += Math.Sign(line.Item3 - x), y += Math.Sign(line.Item4 - y))
                    {
                        int tile = Tile(x, y);
                        Require(IsDefenderWall(tile), $"native enclosure wall missing at {x},{y}");
                        wallTiles.Add(tile);
                        if (x == line.Item3 && y == line.Item4)
                            break;
                    }
                }
                if (chain)
                {
                    Require(stairWall == West, "chain needs the clear west lane");
                    innerY = stairY;
                }
                else
                {
                    buildings.CreateWall(Defender, stairStart, stairY, stairEnd, stairY, eMappers.MAPPER_STAIR);
                    Require((Tiles.GetTilePropertyFlag(Tile(stairStart, stairY)) & TilePropertyFlag.IsStairs) != 0,
                        $"the native inside stair was not created in the clear lane at {stairStart},{stairY}");
                }
                Require(PathComponentRefresh.TryRefresh(force: true, out bool rebuilt, out string error) && rebuilt, error);
                if (gated)
                {
                    Ring(SecondEnemy);
                    Ring(Attacker);
                    Require(PathComponentRefresh.TryRefresh(force: true, out rebuilt, out error) && rebuilt, error);
                }
                home = ReadKeepComponent(Attacker);
                outside = Region(Tile(West + 9, South + 1));
                Require(!gated ? home == outside : home > 0 && home != outside &&
                    ReadKeepComponent(SecondEnemy) > 0 && ReadKeepComponent(SecondEnemy) != outside,
                    $"invalid home gate or third enclosure home={home} outside={outside} third={ReadKeepComponent(SecondEnemy)}");
                inside = chain ? Region(Tile(West, innerY)) : ReadKeepComponent(Defender);
                Require(outside > 0 && inside > 0 && outside != inside &&
                    Region(Tile(West + 9, South + 1)) == outside && Region(Tile(stairWall, stairY)) == inside &&
                    Region(Tile(landing, stairY)) == ReadKeepComponent(Defender) &&
                    (!chain || ReadKeepComponent(Defender) != inside) &&
                    Pathing.FindNextComponentTowardDestination(Attacker, outside, inside, PathConnectionQueryMode.IncludeAll) == 0,
                    $"the inside stair must connect the crest to the keep while the exterior stays sealed ({outside}/{inside})");
                note($"{Marker}_SETUP map={(stress ? "Back to Back.map" : SiegeMap)} attacker={Attacker} defender={Defender} regions={outside}/{inside} stair={stairWall},{stairY}");
            }

            private static bool IsUsableStairLane(int wallX, int y, int inward, List<string> rejected)
            {
                int wall = Tile(wallX, y);
                int elevation = Tiles.GetTileHeight(wall);
                int region = Region(wall);
                for (int offset = 0; offset <= StairLength + 1; offset++)
                {
                    int x = wallX + inward * offset;
                    int tile = Tile(x, y);
                    var flags = Tiles.GetTilePropertyFlag(tile);
                    int structure = Tiles.GetStructureLayer()[tile];
                    int actor = Tiles.GetChimpLayer()[tile];
                    int height = Tiles.GetTileHeight(tile);
                    int component = Region(tile);
                    if (region > 0 && (flags & TilePropertyFlag.IsLand) != 0 &&
                        (flags & TilePropertyMasks.ObstructionMask) == 0 &&
                        structure == 0 && actor == 0 && height == elevation && component == region)
                        continue;
                    string obstruction = $"{x},{y} {flags} structure={structure} actor={actor} height={height}/{elevation} component={component}/{region}";
                    rejected.Add(obstruction);
                    return false;
                }
                return true;
            }

            private bool IsDefenderWall(int tile) =>
                (Tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                (Tiles.GetWallOwnerLayer()[tile] & 7) + 1 == Defender;

            private Actor Spawn(IAiMilitaryCapability military, eChimps type, AiMilitaryRole role, Actor[] units)
            {
                Require(military.GetOptions(Attacker, type, false).Any(option => option.Role == role && option.IsAvailable),
                    $"the selected DoNothingEngage AIC does not offer {role} for {type}");
                Require(military.TryBeginSpawnScope(Attacker, type, new AiMilitaryAssignment(role, AiRecruitmentMode.Regular),
                    false, false, result => admissions[result.Unit.UnitId] = result, out var scope, out string reason), reason);
                using (scope)
                {
                    SpawnActors(type, units);
                    var initial = scope.Complete();
                    Require(initial.Count == units.Length && initial.All(result => result.Status != AiMilitaryAssignmentStatus.Rejected),
                        $"initial native AI admission rejected {type}/{role}");
                    return units[0];
                }
            }

            private Actor SpawnActors(eChimps type, Actor[] units)
            {
                var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(Attacker);
                var positions = (from row in Enumerable.Range(4, 8)
                    from column in Enumerable.Range(-6, 13)
                    let x = keep.X + column
                    let y = keep.Y + row
                    where Tiles.IsTileInsideMapBounds(x, y)
                    let tile = Tile(x, y)
                    where Tiles.GetChimpLayer()[tile] == 0 && Tiles.IsTileWalkableAndUnoccupied(tile) && Region(tile) == home
                    select (X: x, Y: y)).Take(units.Length).ToArray();
                Require(positions.Length == units.Length, $"not enough distinct exterior spawn tiles for {type}");
                for (int index = 0; index < units.Length; index++)
                {
                    var position = positions[index];
                    units[index] = LadderAcceptanceFixture.Spawn(Attacker, type, position.X, position.Y);
                }
                return units[0];
            }

            // Test world only, built on both peers at the same tick. The local military placement
            // API is SP-only. Unit recruitment codes follow AiMilitaryCatalog.NativeRole, not slot IDs.
            private unsafe AiGroupRef CreateSiegeGroup(AITribeStorageRole16 slot, Actor[] members)
            {
                ushort role = slot switch
                {
                    AITribeStorageRole16.SiegeLaddermen => 14,
                    AITribeStorageRole16.SiegeCover0 => 17,
                    AITribeStorageRole16.SiegeShock => 18,
                    _ => throw new ArgumentOutOfRangeException(nameof(slot))
                };
                int group = checked((int)Tribes.Create(Attacker));
                Require(group > 0, $"no tribe for {slot}");
                foreach (var actor in members)
                {
                    Require(UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) &&
                        unit->r_GlobalId == actor.GlobalId && unit->r_ControllableForPlayerId == Attacker &&
                        (unit->r_TribeId == 0 || Tribes.UnassignUnit(unit->r_TribeId, actor.Id)) &&
                        Tribes.AssignUnit(group, actor.Id) && unit->r_TribeId == group, $"cannot group {actor}");
                    unit->r_AITribeRole = role;
                }
                Require(Tribes.SetAITribeStorageRole(Attacker, slot, group), $"cannot set {slot}");
                Require(Tribes.TryGetAITribeStorageRole(Attacker, slot, out ushort id, out uint global) && id == group &&
                    Tribes.GetLeaderUnitId(group) == members[0].Id, $"cannot verify {slot}");
                note($"{Marker}_GROUP tick={Tick()} slot={slot} group={id}/{global}");
                return new AiGroupRef(id, global, Attacker);
            }

            private bool TryReadAdmission(Actor actor, out AiMilitaryAssignmentResult result)
            {
                if (!admissions.TryGetValue(actor.Id, out result))
                    return false;
                Require(result.Unit.GlobalId == actor.GlobalId && result.Status == AiMilitaryAssignmentStatus.Applied &&
                    result.Group.TribeId > 0 && result.Group.PlayerId == Attacker,
                    $"native AI admission of {actor} failed: {result.Status} {result.Reason} {result.Detail}");
                return true;
            }

            private unsafe void ConfirmCover0(int tick, int phase)
            {
                if (paired && UnitAccess.TryGetById(coveringArcher.Id, out GameUnit* cover, out _) && cover != null)
                    note($"{Marker}_ARCHER tick={tick} global={cover->r_GlobalId} group={cover->r_TribeId} hp={cover->r_CurrentHealth} state={cover->r_AIState}");
                Require(Tribes.TryGetAITribeStorageRole(Attacker, AITribeStorageRole16.SiegeCover0,
                    out ushort tribeId, out uint tribeGlobal) && tribeId == coverGroup.TribeId && tribeGlobal == coverGroup.GlobalId &&
                    UnitAccess.TryGetById(coveringArcher.Id, out GameUnit* unit, out _) &&
                    unit->r_GlobalId == coveringArcher.GlobalId && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER && unit->r_ControllableForPlayerId == Attacker &&
                    unit->r_TribeId == tribeId &&
                    Tribes.TryResolveAITribeStorageRole(Attacker, AITribeStorageRole16.SiegeCover0, out GameTribe* group) &&
                    group != null && group->r_UnitsInGroup > 0, $"original archer {coveringArcher} did not occupy live SiegeCover0 in phase {phase}");
                note($"{Marker}_COVER0 tick={tick} phase={phase} actor={coveringArcher} tribe={tribeId}/{tribeGlobal}");
            }

            private unsafe void ConfirmShockGroup(int tick, int phase)
            {
                Require(Tribes.TryGetAITribeStorageRole(Attacker, AITribeStorageRole16.SiegeShock,
                    out ushort tribeId, out uint tribeGlobal) && tribeId > 0 && tribeGlobal != 0 && tribeId != coverGroup.TribeId,
                    "the later native SiegeShock slot must hold a different live group's identity");
                foreach (var actor in infantry)
                    Require((paired || TryReadAdmission(actor, out var admission) && admission.Assignment.Role == AiMilitaryRole.SiegeShock) &&
                        UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) &&
                        unit->r_GlobalId == actor.GlobalId && UnitAccess.IsReallyAlive(unit) && unit->r_TribeId == tribeId &&
                        unit->r_ControllableForPlayerId == Attacker,
                        $"original Shock unit {actor} does not belong to the live native SiegeShock group in phase {phase}");
                note($"{Marker}_SHOCK tick={tick} phase={phase} tribe={tribeId}/{tribeGlobal} actors={string.Join(",", infantry)}");
            }

            private unsafe bool IsLordTile(int x, int y) =>
                GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(Defender, out var owner) && owner != null &&
                UnitAccess.TryGetById((int)owner->r_LordUnitId, out var lord, out _) &&
                UnitAccess.IsReallyAlive(lord) && lord->r_GlobalId == owner->r_LordUnitGlobalId &&
                lord->r_CurrentTilePositionX == x && lord->r_CurrentTilePositionY == y;

            private IDisposable ObserveNaturalInfantryOrders()
            {
                var subscriptions = new CompositeDisposable();
                subscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (stress && installedTick >= 0 && IsInfantryGroup(args.TribeId))
                    {
                        if (args.Phase == EventHookPhase.Pre) timing.Restart();
                        else if (args.Phase == EventHookPhase.Post)
                        {
                            timing.Stop();
                            note($"{Marker}_DISPATCH tick={Tick()} elapsedMs={timing.Elapsed.TotalMilliseconds:F3} alive={Units.GetAllAliveUnits().Length}");
                        }
                    }
                    if (args.Phase != EventHookPhase.Post)
                        return;
                    if (post && IsReleasedPost(args.TribeId))
                    {
                        var entry = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(Defender);
                        if (args.TileX == entry.X && args.TileY == entry.Y && args.ReturnValue != 0) doorOrdered = true;
                        RecordPostOrder($"move={args.TileX},{args.TileY} door={entry.X},{entry.Y} result={args.ReturnValue}");
                    }
                    if (IsInfantryGroup(args.TribeId))
                    {
                        if (gated && args.ReturnValue != 0 && ReadSiegePhase() == 6 && IsLordTile(args.TileX, args.TileY))
                            lordOrder = true;
                        NoteInfantryOrder("group-move", args.TribeId, $"to={args.TileX},{args.TileY} result={args.ReturnValue}");
                    }
                    else if (withCover && args.TribeId == coverGroup.TribeId && ReadSiegePhase() == 6 &&
                        loggedCoverTargets.Add((args.TileX, args.TileY)))
                        note($"{Marker}_COVER0_ORDER tick={Tick()} tribe={args.TribeId} to={args.TileX},{args.TileY} result={args.ReturnValue}");
                }));
                subscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (post && args.Phase == EventHookPhase.Post && IsReleasedPost(args.TribeId))
                        DescribePostTarget(args.AICommand, args.TargetValue1, args.ReturnValue);
                    if (args.Phase == EventHookPhase.Post && IsInfantryGroup(args.TribeId))
                        NoteInfantryOrder("group-target", args.TribeId, $"command={args.AICommand} target={args.TargetValue1}/" +
                            $"{unchecked((uint)args.TargetValue2)} continuation={args.a6} result={args.ReturnValue}");
                }));
                subscriptions.Add(UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post)
                        NoteInfantryUnitMove(args.UnitId, args.TileX, args.TileY, args.ReturnValue);
                }));
                return subscriptions;
            }

            private unsafe bool IsInfantryGroup(int tribe)
            {
                if (!observing || tribe == 0 || !InLateSiegePhase(ReadSiegePhase()))
                    return false;
                foreach (var actor in infantry)
                    if (actor.Id != 0 && UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) &&
                        unit->r_GlobalId == actor.GlobalId && unit->r_ControllableForPlayerId == Attacker && unit->r_TribeId == tribe)
                        return true;
                return false;
            }

            private unsafe void NoteInfantryUnitMove(int id, int x, int y, long result)
            {
                if (!observing || !InLateSiegePhase(ReadSiegePhase()))
                    return;
                foreach (var actor in infantry)
                {
                    if (actor.Id != id || !UnitAccess.TryGetById(id, out GameUnit* unit, out _) ||
                        unit->r_GlobalId != actor.GlobalId || unit->r_ControllableForPlayerId != Attacker)
                        continue;
                    NoteInfantryOrder("unit-move", unit->r_TribeId, $"actor={actor} to={x},{y} result={result} " +
                        $"plan={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength} flags={unit->r_PathPlanStateBitFlags}");
                    return;
                }
            }

            private void NoteInfantryOrder(string kind, int tribe, string detail)
            {
                int phase = ReadSiegePhase();
                if (InLateSiegePhase(phase) && loggedOrders.Add((phase, kind)))
                    note($"{Marker}_INFANTRY_ORDER tick={Tick()} phase={phase} kind={kind} tribe={tribe} {detail}");
            }

            private static bool InLateSiegePhase(int phase) => phase == 5 || phase == 6;

            private unsafe void OnStrategicOrder(AiStrategicOrderObservation order, bool before)
            {
                if (!before && order.OriginalCompleted && IsInfantryGroup(order.TribeId))
                    NoteInfantryOrder("strategic", order.TribeId, $"action=0x{order.ActionCode:X} result={order.NativeResult}");
                if (!observing || order.ActionCode != NativeLadderDispatch || order.TribeId != carrierTribe ||
                    (!before && !order.OriginalCompleted) || !TryActor(carrier, out var state) ||
                    !UnitAccess.TryGetById(carrier.Id, out GameUnit* unit, out _) ||
                    unit->r_TribeId != carrierTribe || unit->r_ControllableForPlayerId != Attacker)
                    return;
                int tick = Tick();
                if (!before)
                {
                    dispatches++;
                    dispatchTick = tick;
                }
                string tribeState = Tribes.TryGetTribeById(carrierTribe, out GameTribe* tribe) && tribe != null
                    ? $"tribeGoal={tribe->r_ObjectiveTargetTileX},{tribe->r_ObjectiveTargetTileY} walking={tribe->is100whenwalking}"
                    : "tribeGoal=unavailable";
                note($"{Marker}_TASK action=0x{order.ActionCode:X} before={before} tribe={carrierTribe} carrier={carrier} " +
                    $"tick={tick} actorAction={state.Action} actorRole={unit->r_AIObjectiveRole2} tile={state.Tile} " +
                    $"target={unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2} {tribeState} " +
                    $"objectiveTile={unit->r_AI_ContextTargetBuildingTileId}");
            }

            private void Ring(int owner)
            {
                var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(owner);
                int x = keep.X, y = keep.Y;
                note($"{Marker}_RING player={owner} keep={x},{y}");
                var buildings = GameBuildingManagerAPI.Instance;
                for (int i = 0; i < 16; ++i)
                    GamePlayerManagerAPI.Instance.TryAddGood(owner, eGoods.STORED_STONE_BLOCKS, 25);
                if (owner == SecondEnemy)
                {
                    var rejected = new List<string>();
                    var lanes = Enumerable.Range(y - 10, 21).Where(row =>
                        IsUsableStairLane(x - 13, row, 1, rejected) && IsUsableStairLane(x - 13, row, -1, rejected)).ToArray();
                    Require(lanes.Length >= 2, "two clear stair lanes required at the second castle");
                    innerLane = lanes.First();
                    outerLane = lanes.Last();
                }
                void Wall(int a, int b, int c, int d) => buildings.CreateWall(owner, a, b, c, d, eMappers.MAPPER_WALL);
                int radius = 13;
                if (paired && owner == Attacker)
                {
                    // MP places the AI keep off centre. Leave the starting stockpile, units and gate apron clear.
                    bool Clear(int a, int b)
                    {
                        int tile = Tile(a, b);
                        return Tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.IsLand &&
                            Tiles.GetStructureLayer()[tile] == 0 && Tiles.GetChimpLayer()[tile] == 0 &&
                            Region(tile) == ReadKeepComponent(owner);
                    }
                    radius = Enumerable.Range(14, 17).FirstOrDefault(r =>
                        Enumerable.Range(-r, 2 * r + 1).All(k => Clear(x + k, y - r) && Clear(x + k, y + r) &&
                            Clear(x - r, y + k) && Clear(x + r, y + k)) && IsFlatSite(x, y - r, 5, 4, 4));
                    Require(radius > 0, "no clear perimeter around the AI keep");
                    note($"{Marker}_PERIMETER radius={radius}");
                }
                Wall(x - radius, y - radius, x - radius, y + radius);
                Wall(x + radius, y - radius, x + radius, y + radius);
                Wall(x - radius, y + radius, x + radius, y + radius);
                if (owner != Attacker) Wall(x - radius, y - radius, x + radius, y - radius);
                else
                {
                    Wall(x - radius, y - radius, x - 3, y - radius);
                    Wall(x + 3, y - radius, x + radius, y - radius);
                    // variation: direction 0 crosses the north wall from south to north.
                    buildings.CreatePrefab(owner, x - 2, y - radius - 2, eMappers.MAPPER_GATE_INNER,
                        BuildingScales.GetScale(eMappers.MAPPER_GATE_INNER), 0, true);
                    if (paired)
                    {
                        void CheckWall(int a, int b) => Require((Tiles.GetTilePropertyFlag(Tile(a, b)) &
                            TilePropertyFlag.IsWall) != 0, $"missing home wall at {a},{b}");
                        for (int k = -radius; k <= radius; k++)
                        {
                            CheckWall(x - radius, y + k);
                            CheckWall(x + radius, y + k);
                            CheckWall(x + k, y + radius);
                            if (Math.Abs(k) > 2) CheckWall(x + k, y - radius);
                        }
                    }
                }
            }

            private void FillMap()
            {
                const int limit = 9999;
                int size = Tiles.GetCurrentMapSize();
                Require(size == 800, $"expected 800 map, got {size}");
                int count = 0;
                foreach (ref var unit in Units.GetUnitsAsSpan())
                    if (unit.r_AliveState == AliveState.NeedsInit || UnitAccess.IsReallyAlive(in unit)) count++;
                for (int y = 470; y < size && count < limit; y++)
                for (int x = 20; x < size - 20 && count < limit; x++)
                {
                    if (!Tiles.IsTileInsideMapBounds(x, y) || Math.Max(Math.Abs(x - West), Math.Abs(y - North)) < 100) continue;
                    int tile = Tile(x, y);
                    if (Region(tile) <= 0 || !Tiles.IsTileWalkableAndUnoccupied(tile) ||
                        Tiles.GetStructureLayer()[tile] != 0 || Tiles.GetChimpLayer()[tile] != 0) continue;
                    int id = (int)Units.CreateUnitLocal(Defender, Defender, x, y, Tiles.GetHeightLayer()[tile], eChimps.CHIMP_TYPE_SPEARMAN);
                    Require(id > 0, $"unit limit at {count} units, measured {Units.GetAllAliveUnits().Length}");
                    count++;
                }
                Require(count == limit, "map does not have enough free tiles");
                note($"{Marker}_STRESS_PREPARED size={size} requested={count}");
            }

            private unsafe void PlacePost()
            {
                var buildings = GameBuildingManagerAPI.Instance;
                const eMappers mapper = eMappers.MAPPER_OUTPOST;
                for (int x = West - 28; x >= West - 65 && postId == 0; --x)
                for (int y = North; y <= South && postId == 0; ++y)
                {
                    if (!IsFlatSite(x, y, 8, 3, 8)) continue;
                    buildings.CreatePrefab(Attacker, x, y, mapper, BuildingScales.GetScale(mapper), 0x0F, true, true);
                    var list = buildings.GetBuildingsArray();
                    for (int i = 0; i < list.Length; ++i)
                    {
                        var building = list.GetValuePointer(i);
                        if (building->r_AliveState == AliveState.None || building->r_PlayerIdOwner != Attacker ||
                            building->r_BuildingType != eStructs.STRUCT_OUTPOST) continue;
                        postId = i + 1;
                        building->r_OutpostSize = 0;
                        building->r_OutpostStateFlags = OutpostSpawnProfileFlags.Profile1;
                        note($"{Marker}_POST id={postId} site={x},{y}");
                        break;
                    }
                }
                Require(postId != 0, "missing spearman outpost");
            }

            private unsafe bool IsReleasedPost(int tribeId) =>
                tribeId > 0 && tribeId == postGroup &&
                BuildingAccess.TryGetById(postId, out var building, out _) &&
                building->r_OutpostActiveTribeId != tribeId &&
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out var tribe) && tribe != null &&
                tribe->r_GlobalId == postGroupGlobal && tribe->r_PlayerIdOwner == Attacker;

            private unsafe void DescribePostTarget(TribeAICommand command, int target, long result)
            {
                if (installedTick >= 0 && command == TribeAICommand.Unknown35 && result != 0 && wallTiles.Contains(target))
                    wallOrdered = true;
                if (command == TribeAICommand.AttackBuilding && (!paired || result != 0) && target != lastPostTarget &&
                    BuildingAccess.TryGetById(target, out var building, out _))
                {
                    lastPostTarget = target;
                    note($"{Marker}_POST_TARGET tick={Tick()} id={target} type={building->r_BuildingType} owner={building->r_PlayerIdOwner} site={building->r_TilePositionXBegin},{building->r_TilePositionYBegin}");
                }
                RecordPostOrder($"command={command} target={target} result={result}");
            }

            private void RecordPostOrder(string order)
            {
                if (installedTick >= 0 && postOrders++ == 0) firstPostOrder = Tick();
                if (postOrders < 5) note($"{Marker}_POST_ORDER tick={Tick()} tribe={postGroup}/{postGroupGlobal} {order}");
            }

            private unsafe bool ObserveProgress(int tick)
            {
                int phase = ReadSiegePhase();
                if (post && BuildingAccess.TryGetById(postId, out var building, out _) && postGroup == 0 &&
                    building->r_OutpostActiveTribeId != 0)
                {
                    postGroup = building->r_OutpostActiveTribeId;
                    postGroupGlobal = building->r_OutpostActiveTribeGlobalId;
                    note($"{Marker}_POST_GROUP tick={tick} tribe={postGroup}/{postGroupGlobal}");
                }
                if (postOrders > 0 && GameTribeManagerAPI.Instance.TryGetTribeById(postGroup, out var group) &&
                    group != null && group->r_GlobalId == postGroupGlobal &&
                    UnitAccess.TryGetById(group->r_LeaderUnitId, out var leader, out _))
                {
                    int tile = (int)leader->r_CurrentPositionTileId;
                    if (tick - lastPostSample >= 200)
                    {
                        lastPostSample = tick;
                        note($"{Marker}_POST_LEADER tick={tick} id={group->r_LeaderUnitId} type={leader->r_UnitChimp} tile={tile} region={Region(tile)} dest={leader->r_TargetTilePositionX},{leader->r_TargetTilePositionY}");
                    }
                    if (tile == foot && TryActor(new Actor(group->r_LeaderUnitId, leader->r_GlobalId), out var state) && state.Climbing)
                        postClimber = group->r_LeaderUnitId;
                    if (!postArrived && postClimber == group->r_LeaderUnitId && Region(tile) == inside)
                    {
                        postArrived = true;
                        note($"{Marker}_POST_ARRIVED tick={tick} id={postClimber}");
                    }
                }
                if (gated && GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(Attacker, out var own) && own != null)
                {
                    int target = (int)own->r_SiegeAttackTargetPlayerId;
                    if (target != lastTarget)
                    {
                        note($"{Marker}_VICTIM tick={tick} phase={phase} player={target} home={home} outside={outside}");
                        lastTarget = target;
                    }
                    if (!opened && installedTick >= 0 && tick >= installedTick + 200 && (!chain || innerInstalled))
                    {
                        Require(ReadKeepComponent(SecondEnemy) != outside, "second enemy already accessible");
                        var buildings = GameBuildingManagerAPI.Instance;
                        var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(SecondEnemy);
                        int wall = keep.X - 13;
                        for (int i = 0; i < 4; ++i)
                            GamePlayerManagerAPI.Instance.TryAddGood(SecondEnemy, eGoods.STORED_STONE_BLOCKS, 25);
                        buildings.CreateWall(SecondEnemy, wall + 1, innerLane, wall + StairLength, innerLane, eMappers.MAPPER_STAIR);
                        buildings.CreateWall(SecondEnemy, wall - 1, outerLane, wall - StairLength, outerLane, eMappers.MAPPER_STAIR);
                        Require(PathComponentRefresh.TryRefresh(force: true, out bool rebuilt, out string error) && rebuilt, error);
                        outside = Region(Tile(West + 9, South + 1));
                        inside = chain ? Region(crest) : ReadKeepComponent(Defender);
                        Require(ReadKeepComponent(SecondEnemy) == outside && ReadKeepComponent(Defender) != outside, "second stair crossing failed");
                        opened = true;
                        note($"{Marker}_OPEN tick={tick} target={target}");
                    }
                }
                if (phase != lastPhase)
                {
                    note($"{Marker}_PHASE tick={tick} old={lastPhase} new={phase}");
                    lastPhase = phase;
                    if (InLateSiegePhase(phase))
                    {
                        if (withCover)
                        {
                            ConfirmCover0(tick, phase);
                            ConfirmShockGroup(tick, phase);
                        }
                        NoteInfantryState(tick, phase, "phase-enter");
                    }
                }
                if (dispatchTick >= 0 && tick - lastSampleTick >= 400)
                {
                    lastSampleTick = tick;
                    if (UnitAccess.TryGetById(carrier.Id, out GameUnit* ladderman, out _) && ladderman->r_GlobalId == carrier.GlobalId)
                        note($"{Marker}_SAMPLE tick={tick} phase={phase} carrier={carrier} aiState={ladderman->r_AIState} " +
                             $"tile={ladderman->r_CurrentTilePositionX},{ladderman->r_CurrentTilePositionY} " +
                             $"target={ladderman->r_TargetTilePositionX2},{ladderman->r_TargetTilePositionY2} " +
                             $"hp={ladderman->r_CurrentHealth} death={ladderman->r_IsKilledByProjectile} portal={portalSlot} " +
                             $"intactWall={wallTiles.Count(IsDefenderWall)}/{wallTiles.Count}");
                    else
                        note($"{Marker}_SAMPLE tick={tick} phase={phase} carrier={carrier} missing=True portal={portalSlot}");
                }
                if (installedTick < 0)
                {
                    if (dispatchTick < 0 || !TryActor(carrier, out var carrierState) || carrierState.Action != InstalledLadderAction)
                        return false;
                    if (placedTick < 0)
                        placedTick = tick;
                    if (expectSlotless)
                    {
                        if (!SlotlessLadderGeometry.TryReadInstalled(carrier.Id, carrier.GlobalId, out var geometry))
                            return false;
                        Require(geometry.Owner == Attacker && geometry.FootComponent == outside && geometry.CrestComponent == inside,
                            "the private AI ladder did not connect its owner to the enclosed keep's wall");
                        foot = geometry.Foot;
                        crest = geometry.Crest;
                    }
                    else
                    {
                        var records = ReadPortals().Where(r => !gated || r.Class == PathConnectionClass.LadderClimb).ToArray();
                        Require(records.Length == 1 && records[0].Class == PathConnectionClass.LadderClimb &&
                            records[0].Subject == carrier.Id && records[0].Identity == carrier.GlobalId && records[0].Serial != 0,
                            $"AI Ladderman installed without exactly one matching stock portal: {PortalsToString(records)}");
                        var record = Pathing.GetPathConnectionRecords()[records[0].Slot];
                        if (!portalRegistered)
                        {
                            portalRegistered = true;
                            note($"{Marker}_PORTAL_REGISTERED tick={tick} carrier={carrier} portal={records[0].Slot}/{records[0].Serial}");
                        }
                        // Allocation precedes the normal region refresh that publishes the usable endpoints.
                        if (record.r_IsEnabledOrOpen == 0)
                            return false;
                        portalSlot = records[0].Slot;
                        portalSerial = records[0].Serial;
                        foot = record.r_EntryTileId;
                        crest = record.r_ExitTileId;
                    }
                    const TilePropertyFlag crestMask = TilePropertyFlag.IsStairs | TilePropertyFlag.IsWall;
                    Require(Region(foot) == outside && Region(crest) == inside && IsDefenderWall(crest) &&
                        (Tiles.GetTilePropertyFlag(crest) & crestMask) == TilePropertyFlag.IsWall &&
                        carrierState.Tile == foot && (Tiles.GetTilePropertyFlag(foot) & LadderFootMarker) != 0,
                        $"AI ladder did not connect the exterior and normal wall: {foot}/{crest}");
                    if (gated) Require(lastTarget == Defender, "wrong initial siege target");
                    installedTick = tick;
                    note($"{Marker}_INSTALLED tick={tick} carrier={carrier} portal={portalSlot}/{portalSerial} " +
                        $"entry={foot} crest={crest} placedTick={placedTick} nativeTaskTick={dispatchTick} " +
                        $"nativeSlots={(expectSlotless ? 0 : 1)}");
                }
                if (chain && innerOrder == 0)
                {
                    Require(phase != 6, "assault before an inner descent exists");
                    if (tick - installedTick < 500) return false;
                    if (innerCarrier.Id == 0)
                    {
                        innerCarrier = LadderAcceptanceFixture.Spawn(Attacker, eChimps.CHIMP_TYPE_LADDERMAN, West + 1, innerY);
                        return false;
                    }
                    if (!Read(innerCarrier).Live) return false;
                    Require(Tribes.AttachLadderToWall(AssignTribe(innerCarrier), Tile(West, innerY)), "inner ladder rejected");
                    innerOrder = tick;
                    note($"{Marker}_INNER tick={tick} carrier={innerCarrier} site={West},{innerY}");
                }
                if (chain && !innerInstalled)
                {
                    Require(TryActor(innerCarrier, out var state), "lost inner ladderman");
                    Require(tick - innerOrder < 400, $"inner ladder missing, action={state.Action}, tile={state.Tile}");
                    if (!SlotlessLadderGeometry.TryReadInstalled(innerCarrier.Id, innerCarrier.GlobalId, out var ladder))
                        return false;
                    Require(ladder.Owner == Attacker && ladder.FootComponent == ReadKeepComponent(Defender) &&
                        ladder.CrestComponent == inside, $"wrong inner endpoints {ladder.FootComponent}/{ladder.CrestComponent}");
                    innerInstalled = true;
                    note($"{Marker}_INNER_READY tick={tick} components={outside}/{inside}/{ladder.FootComponent}");
                }
                for (int index = 0; index < infantry.Length; index++)
                {
                    var actor = infantry[index];
                    if (!TryActor(actor, out var state) ||
                        !UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) ||
                        unit->r_ControllableForPlayerId != Attacker)
                        continue;
                    if (chain && climbArrivals[index] != 0 && Region(state.Tile) == ReadKeepComponent(Defender) &&
                        !state.Climbing && descended.Add(actor.Id))
                    {
                        chainArrivals++;
                        note($"{Marker}_DESCENDED tick={tick} actor={actor} tile={state.Tile}");
                    }
                    if (state.Climbing && state.Progress > 0 && state.Tile == foot && Region(state.Tile) == outside &&
                        unit->r_SelectedConnectionRecordId == portalSlot && unit->r_SelectedConnectionRecordGlobalId != 0 &&
                        climbStarted[index] == 0)
                    {
                        if (expectSlotless && portalSerial == 0)
                            portalSerial = unit->r_SelectedConnectionRecordGlobalId;
                        Require(unit->r_SelectedConnectionRecordGlobalId == portalSerial,
                            $"AI infantry {actor} used a different ladder binding");
                        climbStarted[index] = tick;
                        note($"{Marker}_CLIMB tick={tick} actor={actor} carrier={carrier} portal={portalSlot}/{portalSerial} " +
                            $"nativeSlots={(expectSlotless ? 0 : 1)} progress={state.Progress} tile={state.Tile}");
                    }
                    if (climbStarted[index] != 0 && climbArrivals[index] == 0 && !state.Climbing && Region(state.Tile) == inside)
                    {
                        Require(wallTiles.All(IsDefenderWall), "the defender wall was breached before the observed climb finished");
                        climbArrivals[index] = tick;
                        arrived = actor;
                        arrivedTick = tick;
                        if (!withCover)
                            return true;
                        note($"{Marker}_SHOCK_ARRIVED tick={tick} actor={actor} climbedAt={climbStarted[index]} cell={state.Tile}");
                    }
                }
                // In the stock control a released outpost can breach the wall before
                // the separate siege group climbs. Observe the actual outpost order.
                if (post && !expectSlotless)
                    return postArrived || (postOrders > 0 && (wallOrdered || lastPostTarget > 0 || doorOrdered) &&
                        tick - firstPostOrder >= 1000 && IsReleasedPost(postGroup));
                return (!chain || chainArrivals == InfantryCount) && (!post || postArrived) &&
                    (!gated || opened) && withCover && climbArrivals.All(value => value != 0);
            }

            private unsafe void NoteInfantryState(int tick, int phase, string reason)
            {
                var sample = new List<string>(infantry.Length);
                foreach (var actor in infantry)
                {
                    if (!UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) ||
                        unit->r_GlobalId != actor.GlobalId || unit->r_ControllableForPlayerId != Attacker)
                        continue;
                    sample.Add($"{actor} tribe={unit->r_TribeId} tile={unit->r_CurrentPositionTileId} " +
                        $"state={unit->r_AIState}/{unit->r_MovementSubstep} goal={unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2} " +
                        $"plan={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength}/{unit->r_PathPlanStateBitFlags} " +
                        $"targetBuildingTile={unit->r_AI_ContextTargetBuildingTileId}");
                }
                note($"{Marker}_INFANTRY_STATE tick={tick} phase={phase} reason={reason} {string.Join(" | ", sample)}");
            }

            private unsafe int ReadSiegePhase() =>
                GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(Attacker, out var resources) && resources != null
                    ? checked((int)resources->r_AISiegeState) : -1;

            private static unsafe int ReadKeepComponent(int player) =>
                GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out var resources) && resources != null
                    ? Region(checked((int)resources->r_KeepDoorTileId)) : -1;

            private static int Tick() => GameTimeManagerAPI.Instance.GetElapsedMapTicks();
        }
    }
}
