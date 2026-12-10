using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        private const string MapName = "Back to Back.map";
        private const int WallHalfLength = 4;
        // The Ladderman handler at 0x14A3F0 uses this AI state for the installed subject.
        private const int InstalledLadderAction = 3;
        // The native climber update at 0x19AB10 assigns this falling action on a retired connection.
        private const int FallingAction = 0x70;
        // The Extender calls the native ladder-foot marker Unknown23.
        private const TilePropertyFlag LadderFootMarker = TilePropertyFlag.Unknown23;
        private static GameTileManagerAPI Tiles => GameTileManagerAPI.Instance;
        private static GamePathingManagerAPI Pathing => GamePathingManagerAPI.Instance;
        private static GameTribeManagerAPI Tribes => GameTribeManagerAPI.Instance;
        private static GameUnitManagerAPI Units => GameUnitManagerAPI.Instance;

        private readonly bool expectSlotless;
        private readonly bool knightLeads;
        private readonly bool testClimbingGroup;
        private readonly Action<string> note;
        private int owner, opponent, wallX, wallY, groundRegion, crownRegion, installedFoot;
        private Actor ladder, spearman, knight, secondSpearman;
        private (int Slot, PathConnectionClass Class, uint Serial, int Subject, uint Identity)[] before;

        private readonly struct Actor
        {
            public readonly int Id;
            public readonly uint GlobalId;

            public Actor(int id, uint globalId)
            {
                Id = id;
                GlobalId = globalId;
            }

            public override string ToString() => $"{Id}/{GlobalId}";
        }

        private readonly struct Observation
        {
            public readonly bool Live, Climbing;
            public readonly int Region, Tile, Height, Tick, Progress;

            public Observation(bool climbing, int region, int tile, int height, int tick, int progress)
            {
                Live = true;
                Climbing = climbing;
                Region = region;
                Tile = tile;
                Height = height;
                Tick = tick;
                Progress = progress;
            }

            public override string ToString() =>
                $"live={Live} tick={Tick} tile={Tile} region={Region} height={Height} climbing={Climbing} progress={Progress}";
        }

        private LadderAcceptanceFixture(bool expectSlotless, Action<string> note,
            bool knightLeads = false, bool testClimbingGroup = false)
        {
            this.expectSlotless = expectSlotless;
            this.note = note;
            this.knightLeads = knightLeads;
            this.testClimbingGroup = testClimbingGroup;
        }

        internal static IEnumerable<AutomationStep> CreateSteps(bool expectSlotless, Action<string> note) =>
            new LadderAcceptanceFixture(expectSlotless, note).Steps();

        internal static IEnumerable<AutomationStep> CreateMixedSteps(Action<string> note, bool knightLeads) =>
            new LadderAcceptanceFixture(expectSlotless: true, note, knightLeads).MixedSteps();

        internal static IEnumerable<AutomationStep> CreateClimbingGroupSteps(Action<string> note) =>
            new LadderAcceptanceFixture(expectSlotless: true, note, testClimbingGroup: true).ClimbingGroupSteps();

        private IEnumerable<AutomationStep> ClimbingGroupSteps()
        {
            yield return new AutomationStep("climbing group fixed skirmish", TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep("climbing group wall and portal baseline", TimeSpan.FromSeconds(45), Prepare, true);
            yield return new AutomationStep("climbing group installs the ladder", TimeSpan.FromSeconds(60), Install, true);
            yield return new AutomationStep("both selected spearmen climb on one group command",
                TimeSpan.FromSeconds(85), CrossClimbingGroup, true);
        }

        private IEnumerable<AutomationStep> MixedSteps()
        {
            string group = knightLeads ? "knight-led" : "spearman-led";
            yield return new AutomationStep(group + " mixed selection fixed skirmish", TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep(group + " mixed selection plain wall and native portal baseline",
                TimeSpan.FromSeconds(45), Prepare, true);
            yield return new AutomationStep(group + " mixed selection slotless ladder", TimeSpan.FromSeconds(65), Install, true);
            yield return new AutomationStep(group + " mixed wall click preserves the knight's existing ground order",
                TimeSpan.FromSeconds(85), CrossMixedSelection, true);
        }

        private IEnumerable<AutomationStep> Steps()
        {
            string Name(string step) => (expectSlotless ? "candidate " : "vanilla ") + step;
            yield return new AutomationStep(Name("fixed skirmish"), TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep(Name("plain wall and native portal baseline"), TimeSpan.FromSeconds(45), Prepare, true);
            yield return new AutomationStep(Name("ordinary move without ladder"), TimeSpan.FromSeconds(30),
                run => RequireBlocked(run, spearman, "without-ladder"), true);
            if (expectSlotless)
                yield return new AutomationStep(Name("cursor without ladder"), TimeSpan.FromSeconds(30),
                    run => CheckMoveCursor(run, spearman, "without-ladder", canClimb: false), true);
            yield return new AutomationStep(Name("install ladder and inspect native occupancy"), TimeSpan.FromSeconds(65), Install, true);
            yield return new AutomationStep(Name("map move click makes spearman climb to the original destination"),
                TimeSpan.FromSeconds(65), run => Cross(run, viaCursor: true), true);
            yield return new AutomationStep(Name("spearman descends and reaches its ground destination"),
                TimeSpan.FromSeconds(65), Descend, true);
            if (expectSlotless)
                yield return new AutomationStep(Name("spearman takes the ladder while standing at its foot"),
                    TimeSpan.FromSeconds(65), CrossFromFoot, true);
            yield return new AutomationStep(Name("knight cannot climb"), TimeSpan.FromSeconds(35),
                run => RequireBlocked(run, knight, "knight"), true);
            if (expectSlotless)
                yield return new AutomationStep(Name("cursor denies the knight"), TimeSpan.FromSeconds(30),
                    run => CheckMoveCursor(run, knight, "knight", canClimb: false), true);
            yield return new AutomationStep(Name("opposing spearman cannot use the ladder"), TimeSpan.FromSeconds(40),
                OpposingSpearman, true);
            yield return new AutomationStep(Name("remove ladder during approach and test a fresh order"),
                TimeSpan.FromSeconds(65), Remove, true);
            yield return new AutomationStep(Name("remove replacement ladder during a live climb"), TimeSpan.FromSeconds(85),
                RemoveDuringClimb, true);
            if (expectSlotless)
                yield return new AutomationStep(Name("independent ladders share the same two components"),
                    TimeSpan.FromSeconds(85), ParallelLadders, true);
        }

        private static IEnumerable<AutomationWait> Start(AutomationRun run) => StartSkirmish(run, MapName);

        private static IEnumerable<AutomationWait> StartSkirmish(AutomationRun run, string map,
            int humanStartPosition = 1, int opponentStartPosition = 0)
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "CustomLords", "DoNothing");
            var passive = new SkirmishAiSlot("DoNothing")
            {
                Placement = new SkirmishSlotPlacement(startPosition: opponentStartPosition, team: 2),
                Aivs = new[] { new SkirmishAiv(Path.Combine(directory, "DoNothing.aivjson")) },
                Aic = Path.Combine(directory, "DoNothing.lordjson"),
                AivRotationDegrees = 0
            };
            foreach (var wait in run.StartSkirmish(new SkirmishStartOptions(map, new[] { passive })
            {
                Human = new SkirmishSlotPlacement(startPosition: humanStartPosition, team: 1),
                PeaceTimeMinutes = 0,
                GameSpeed = 40,
                StartingGoods = SkirmishStartingGoods.Medium,
                PrebuiltCastles = false,
                AutoTrade = false,
                AutosaveMinutes = 0
            }))
                yield return wait;
        }

        private IEnumerable<AutomationWait> Prepare(AutomationRun run)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            var view = MainViewModel.Instance;
            if (view.Show_HUD_Briefing)
                view.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !view.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(mission, false))
                yield return wait;
            yield return run.WaitForTicks(mission, 20);
            foreach (var wait in run.SetPause(mission, true))
                yield return wait;

            note(run.InSimulation(mission, BuildWall));
            foreach (var wait in run.SetPause(mission, false))
                yield return wait;
            yield return run.WaitForTicks(mission, 20);
            note(run.InSimulation(mission, () =>
            {
                Require(PathComponentRefresh.TryRefresh(force: true, out _, out string failure), failure);
                groundRegion = Region(Tile(wallX - 5, wallY));
                crownRegion = Region(Destination);
                Require(groundRegion > 0 && crownRegion > 0 && groundRegion != crownRegion,
                    $"ground and crown need separate native components, got {groundRegion}/{crownRegion}");
                Require(Pathing.FindNextComponentTowardDestination(owner, groundRegion, crownRegion,
                    PathConnectionQueryMode.ExcludeLadderClimb) == 0, "wall is already connected to the approach by a non-ladder route");
                before = ReadPortals();
                if (knightLeads)
                    knight = Spawn(owner, eChimps.CHIMP_TYPE_KNIGHT, wallX - 5, wallY + 2);
                spearman = Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 5, wallY);
                if (testClimbingGroup)
                    secondSpearman = Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 7, wallY + 1);
                else if (!knightLeads)
                    knight = Spawn(owner, eChimps.CHIMP_TYPE_KNIGHT, wallX - 5, wallY + 2);
                return $"BASELINE ground={groundRegion} crown={crownRegion} portals={PortalsToString(before)}";
            }));
            yield return AutomationWait.Until("both fixture units are live", () => run.InSimulation(mission,
                () => Read(spearman).Live && Read(testClimbingGroup ? secondSpearman : knight).Live));
        }

        private string BuildWall()
        {
            var players = GamePlayerManagerAPI.Instance;
            owner = players.GetLocalPlayerId();
            opponent = 2;
            Require(owner == 1 && players.IsAIPlayer(opponent) && !players.IsPlayerAlliedTo(owner, opponent),
                "unexpected human, passive opponent or team assignment");
            return BuildWallForOwners();
        }

        private string BuildWallForOwners()
        {
            var players = GamePlayerManagerAPI.Instance;
            var ownKeep = players.GetPlayerKeepPosition(owner);
            var enemyKeep = players.GetPlayerKeepPosition(opponent);
            Require(Tiles.IsTileInsideMapBounds(ownKeep.X, ownKeep.Y) &&
                Tiles.IsTileInsideMapBounds(enemyKeep.X, enemyKeep.Y) &&
                (ownKeep.X != enemyKeep.X || ownKeep.Y != enemyKeep.Y), "keep anchors were not established");
            int wallExtent = closedBuildingFixture ? RingHalfLength : WallHalfLength;
            int wallSouthExtent = movingAttackTarget ? MovingDefenderEnd + 4 : wallExtent;
            (wallX, wallY) = FindSite(enemyKeep.X, enemyKeep.Y, ownKeep.X, ownKeep.Y,
                closedBuildingFixture ? RingEast + 1 : 3, wallExtent, wallSouthExtent);
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            int needed = wallExtent + wallSouthExtent + 1;
            if (closedBuildingFixture)
                needed += 2 * RingEast + 2 * wallExtent - 1 + StairLength;
            int stock = players.GetGoodAmount(opponent, stone);
            if (stock < needed)
                players.TryAddGood(opponent, stone, needed - stock);
            Require(players.GetGoodAmount(opponent, stone) >= needed, "the wall builder needs native stone");
            var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
            int previous = range.GetValue();
            try
            {
                range.SetValue(Tiles.GetCurrentMapSize());
                for (int y = wallY - wallExtent; y <= wallY + wallSouthExtent; y++)
                    GameBuildingManagerAPI.Instance.CreateWall(opponent, wallX, y, wallX, y, eMappers.MAPPER_WALL);
                if (closedBuildingFixture)
                    BuildHovelRing();
            }
            finally { range.SetValue(previous); }

            for (int y = wallY - wallExtent; y <= wallY + wallSouthExtent; y++)
            {
                int tile = Tile(wallX, y);
                var flags = Tiles.GetTilePropertyFlag(tile);
                Require((flags & (TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedLow |
                    TilePropertyFlag.CrenelatedHigh | TilePropertyFlag.IsStairs)) == TilePropertyFlag.IsWall &&
                    (Tiles.GetWallOwnerLayer()[tile] & 7) + 1 == opponent,
                    $"normal opponent wall missing at ({wallX},{y}), flags={flags}");
            }
            return $"WALL map={MapName} attackerKeep={ownKeep.X},{ownKeep.Y} defenderKeep={enemyKeep.X},{enemyKeep.Y} wall={wallX},{wallY}";
        }

        private static (int X, int Y) FindSite(int keepX, int keepY, int ownX, int ownY, int eastExtent, int northExtent, int southExtent)
        {
            for (int radius = 26; radius <= 90; radius += 4)
            for (int dy = -radius; dy <= radius; dy += 2)
            for (int dx = -radius; dx <= radius; dx += 2)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                    continue;
                int x = keepX + dx, y = keepY + dy;
                if (Math.Max(Math.Abs(x - ownX), Math.Abs(y - ownY)) >= 30 && IsFlatSite(x, y, eastExtent, northExtent, southExtent))
                    return (x, y);
            }
            throw new InvalidOperationException("No flat clear wall fixture site near the fixed opposing keep.");
        }

        private static bool IsFlatSite(int x, int y, int eastExtent, int northExtent, int southExtent)
        {
            if (!Tiles.IsTileInsideMapBounds(x, y))
                return false;
            int elevation = Tiles.GetTileHeight(Tile(x, y));
            int region = Region(Tile(x, y));
            if (region <= 0)
                return false;
            for (int yy = y - northExtent - 1; yy <= y + southExtent + 1; yy++)
            for (int xx = x - 7; xx <= x + eastExtent; xx++)
            {
                if (!Tiles.IsTileInsideMapBounds(xx, yy))
                    return false;
                int tile = Tile(xx, yy);
                if (Tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand || Tiles.GetStructureLayer()[tile] != 0 ||
                    Tiles.GetChimpLayer()[tile] != 0 || Tiles.GetTileHeight(tile) != elevation || Region(tile) != region)
                    return false;
            }
            return true;
        }

        private IEnumerable<AutomationWait> Install(AutomationRun run) => InstallAt(run, wallY);

        private IEnumerable<AutomationWait> InstallAt(AutomationRun run, int y, bool inEditor = false)
        {
            var mission = run.CurrentMission;
            T Sim<T>(Func<T> action) => inEditor ? InEditorSimulation(run, mission, action) : run.InSimulation(mission, action);
            ladder = Sim(() => Spawn(owner, eChimps.CHIMP_TYPE_LADDERMAN, wallX - 2, y));
            yield return AutomationWait.Until("ladderman initialized", () => Sim(() => Read(ladder).Live));
            Require(Sim(() => Tribes.AttachLadderToWall(AssignTribe(ladder), Tile(wallX, y))),
                "ordinary AttachLadderToWall order rejected");
            yield return AutomationWait.Until("installed ladder and geometry",
                () => Sim(() =>
                {
                    if (!TryActor(ladder, out var state) || state.Action != InstalledLadderAction)
                        return false;
                    if ((Tiles.GetTilePropertyFlag(state.Tile) & LadderFootMarker) == 0)
                        return false;
                    if (!SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry))
                        return false;
                    installedFoot = geometry.Foot;
                    Require(geometry.Owner == owner && geometry.Foot == state.Tile &&
                        geometry.FootComponent == groundRegion && geometry.CrestComponent == crownRegion &&
                        IsWallTop(geometry.Crest), "decoded ladder endpoints or owner do not match the test wall");
                    Require(geometry.TryGetLeg(owner, eChimps.CHIMP_TYPE_SPEARMAN, groundRegion, crownRegion,
                            out int entry, out int exit) && entry == geometry.Foot && exit == geometry.Crest &&
                        geometry.TryGetLeg(owner, eChimps.CHIMP_TYPE_SPEARMAN, crownRegion, groundRegion,
                            out entry, out exit) && entry == geometry.Crest && exit == geometry.Foot,
                        "the owner Spearman needs both directionally correct ladder legs");
                    Require(!geometry.TryGetLeg(owner, eChimps.CHIMP_TYPE_KNIGHT, groundRegion, crownRegion, out _, out _) &&
                        !geometry.TryGetLeg(owner, eChimps.CHIMP_TYPE_KNIGHT, crownRegion, groundRegion, out _, out _) &&
                        !geometry.TryGetLeg(opponent, eChimps.CHIMP_TYPE_SPEARMAN, groundRegion, crownRegion, out _, out _) &&
                        !geometry.TryGetLeg(opponent, eChimps.CHIMP_TYPE_SPEARMAN, crownRegion, groundRegion, out _, out _),
                        "the own Knight and opposing Spearman must not receive either ladder leg");
                    return expectSlotless || HasLadderRecord(geometry.Foot, geometry.Crest);
                }));
            note(Sim(() => CheckPortals("installed", ladderExpected: !expectSlotless)));
        }

        private bool IsWallTop(int tile)
        {
            for (int y = wallY - WallHalfLength; y <= wallY + WallHalfLength; y++)
                if (tile == Tile(wallX, y))
                    return true;
            return false;
        }

        private unsafe bool HasLadderRecord(int foot, int crest)
        {
            foreach (ref var record in Pathing.GetPathConnectionRecords())
                if (record.r_IsActive != 0 && record.r_ConnectionClass == PathConnectionClass.LadderClimb &&
                    record.r_UnitId == ladder.Id && record.r_SubjectGlobalId == ladder.GlobalId &&
                    record.r_IsEnabledOrOpen != 0)
                {
                    Require(record.r_EntryTileId == foot && record.r_ExitTileId == crest &&
                        record.r_PathComponentA == groundRegion && record.r_PathComponentB == crownRegion &&
                        record.r_OwnerOrAccessPlayerId == owner, "vanilla portal and decoded Ladderman geometry differ");
                    return true;
                }
            return false;
        }

        private IEnumerable<AutomationWait> Cross(AutomationRun run, bool viaCursor = false)
        {
            var mission = run.CurrentMission;
            if (viaCursor)
            {
                foreach (var wait in CheckMoveCursor(run, spearman, "installed", canClimb: true))
                    yield return wait;
            }
            else
                Require(run.InSimulation(mission, () => MoveToDestination(spearman)),
                    "ordinary move to the original crown goal rejected");
            Observation entry = default;
            yield return AutomationWait.Until("same spearman climbs from the exterior",
                () => run.InSimulation(mission, () =>
                {
                    entry = Read(spearman);
                    Require(entry.Live && entry.Region == groundRegion, $"actor changed region before observed climb: {entry}");
                    return entry.Climbing;
                }));
            note($"CLIMB_ENTRY actor={spearman} {entry}");
            note(run.InSimulation(mission, () => CheckPortals("climbing", ladderExpected: !expectSlotless)));

            Observation arrived = default;
            yield return AutomationWait.Until("same spearman finishes at the original crown goal",
                () => run.InSimulation(mission, () =>
                {
                    arrived = Read(spearman);
                    Require(arrived.Live, "spearman disappeared during the climb");
                    return !arrived.Climbing && arrived.Tile == Destination && arrived.Region == crownRegion;
                }));
            Require(arrived.Height > entry.Height, $"arrival did not have greater elevation: entry={entry}, arrival={arrived}");
            note($"ARRIVAL actor={spearman} requested={Destination} {arrived}");
            note(run.InSimulation(mission, () => CheckPortals("arrived", ladderExpected: !expectSlotless)));
            // Free the original destination before the further admission tests.
            Require(run.InSimulation(mission, () => IssueMove(spearman, wallX, wallY - 3)),
                "ordinary movement along the wall rejected after exit");
            yield return AutomationWait.Until("original destination clear after arrival",
                () => run.InSimulation(mission, () => Read(spearman).Tile != Destination && Tiles.GetChimpLayer()[Destination] == 0));
        }

        private IEnumerable<AutomationWait> CheckMoveCursor(AutomationRun run, Actor actor, string phase, bool canClimb)
        {
            var mission = run.CurrentMission;
            var player = GamePlayerManagerAPI.Instance;
            int x = wallX, y = wallY + 3;
            Require(player.SetSelectedChimps(new List<int> { actor.Id }), $"selection refused for {actor}");
            player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Require(image != IntPtr.Zero, "native cursor dispatcher unavailable");
            using (var input = new LadderMapInput(x, y))
            {
                int start = run.InSimulation(mission, () =>
                {
                    SlotlessLadderCursor.RequestSample();
                    return Read(actor).Tick;
                });
                (int File, int Image, int Command, int Detail) cursor = default;
                yield return AutomationWait.Until("native cursor over the original destination with the intended unit selected", () =>
                    run.InSimulation(mission, () =>
                    {
                        if (Read(actor).Tick < start + 8 || !LocalSelectionAPI.TryCapture(owner, out var selection) ||
                            selection.Count != 1 || selection[0].UnitId != actor.Id || !CursorMatches(x, y))
                            return false;
                        cursor = (Marshal.ReadInt32(image, 0x60AD54C), Marshal.ReadInt32(image, 0x60AD548),
                            Marshal.ReadInt32(image, 0x60AD55C), Marshal.ReadInt32(image, 0x60AD560));
                        // Feedback is published by the native dispatcher and consumed by the renderer.
                        return cursor.File != 0 && cursor.Command != 0;
                    }));
                bool offered = cursor == (0x6B, 0, 1, 0) || cursor == (0x6B, 0x20, 9, 0) ||
                    cursor == (0xAC, 0xB5, 1, -1);
                note($"CURSOR phase={phase} actor={actor} target={x},{y} feedback={cursor} offered={offered} " +
                    SlotlessLadderCursor.ReadSample());
                Require(offered == canClimb, $"move cursor permission differs for {phase} with {actor}: {cursor}");
                if (!canClimb)
                    yield break;

                input.Click();
                yield return AutomationWait.Until("native dispatcher consumed the map click", () => input.ClickConsumed);
                int clicked = run.InSimulation(mission, () => Read(actor).Tick);
                yield return AutomationWait.Until("the native click release frame finished", () =>
                    run.InSimulation(mission, () => Read(actor).Tick > clicked));
                note($"MAP_CLICK phase={phase} actor={actor} target={x},{y}");
            }
        }

        private IEnumerable<AutomationWait> CrossMixedSelection(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var player = GamePlayerManagerAPI.Instance;
            int x = wallX, y = wallY + 3;
            Require(player.SetSelectedChimps(knightLeads ? new List<int> { knight.Id, spearman.Id } :
                new List<int> { spearman.Id, knight.Id }), "mixed selection refused");
            player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));

            int tribe = 0, leader = 0, preCount = 0, postCount = 0;
            long groupResult = 0;
            bool exactTribeAtDispatch = false;
            KnightOrder prior = default, after = default;
            int target = run.InSimulation(mission, () =>
            {
                Require(Tiles.GetChimpLayer()[Destination] == 0, "mixed wall goal is occupied");
                return Destination;
            });
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.TribeId != tribe || (args.TileX, args.TileY) != (x, y))
                    return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    preCount++;
                    exactTribeAtDispatch = TryReadMixedTribe() == tribe;
                    prior = ReadKnightOrder();
                }
                else if (args.Phase == EventHookPhase.Post)
                {
                    postCount++;
                    groupResult = args.ReturnValue;
                    after = ReadKnightOrder();
                }
            });
            (int X, int Y, int Tile) groundGoal;
            Observation running = default;
            using (var input = new LadderMapInput(x, y))
            {
                yield return AutomationWait.Until("exact mixed selection and native mouse coordinates", () =>
                    run.InSimulation(mission, () =>
                    {
                        tribe = TryReadMixedTribe();
                        return tribe != 0 && CursorMatches(x, y);
                    }));
                groundGoal = run.InSimulation(mission, () =>
                {
                    leader = Tribes.GetLeaderUnitId(tribe);
                    Require(leader == (knightLeads ? knight.Id : spearman.Id), $"unexpected mixed tribe leader: {leader}");
                    var goal = FindKnightGroundGoal();
                    // Set only the prep order through the ordinary per-unit API; the wall order comes from the click.
                    Units.MoveToTile(knight.Id, goal.X, goal.Y);
                    Require(ReadKnightOrder().WalkingTo(goal.X, goal.Y),
                        $"knight did not receive its preliminary ground order to {goal.X},{goal.Y}");
                    return goal;
                });
                int start = run.InSimulation(mission, () => Read(knight).Tile);
                yield return AutomationWait.Until("knight actually advances on its earlier ground order", () =>
                    run.InSimulation(mission, () =>
                    {
                        running = Read(knight);
                        Require(running.Live && !running.Climbing && running.Region == groundRegion &&
                            ReadKnightOrder().WalkingTo(groundGoal.X, groundGoal.Y),
                            $"knight left its preliminary ground order before the wall click: {running}");
                        if (running.Tile == start || TryReadMixedTribe() != tribe || !CursorMatches(x, y))
                            return false;
                        input.Click();
                        return true;
                    }));
                yield return AutomationWait.Until("one mixed wall command reaches the native tribe dispatcher", () =>
                    input.ClickConsumed && run.InSimulation(mission, () => postCount > 0));
            }
            note($"MIXED_MAP_CLICK tribe={tribe} leader={leader} target={x},{y} knight={knight} " +
                $"groundGoal={groundGoal.X},{groundGoal.Y} running={running} pre={preCount}/{prior} " +
                $"post={postCount}/{after} groupResult={groupResult}");
            Require(preCount == 1 && postCount == 1 && exactTribeAtDispatch && groupResult != 0,
                "expected one accepted native wall move for the exact mixed tribe");
            Require(prior.WalkingTo(groundGoal.X, groundGoal.Y) && prior.Plan.Equals(after.Plan),
                $"the group command rewrote the knight's live ground order: pre={prior} post={after}");

            Observation entry = default, spear = default, rider = default;
            yield return AutomationWait.Until("spearman climbs to the wall goal and knight reaches the prior ground goal", () =>
                run.InSimulation(mission, () =>
                {
                    spear = Read(spearman);
                    rider = Read(knight);
                    KnightOrder order = ReadKnightOrder();
                    Require(spear.Live && rider.Live && !rider.Climbing && rider.Region == groundRegion &&
                        order.Plan.Portal == 0, $"mixed move disturbed the knight or lost an actor: spear={spear} knight={rider}");
                    Require(ReadPortals().SequenceEqual(before), "a native portal record changed during the mixed move");
                    if (spear.Climbing && !entry.Live)
                    {
                        Require(spear.Region == groundRegion, $"unexpected climbing source for mixed move: {spear}");
                        entry = spear;
                    }
                    Require(entry.Live || spear.Region == groundRegion, $"the spearman was moved without climbing: {spear}");
                    Require(order.Targets(groundGoal.X, groundGoal.Y),
                        $"knight abandoned the earlier ground order during the mixed wall move: {rider} {order}");
                    return entry.Live && !spear.Climbing && spear.Tile == target && spear.Region == crownRegion &&
                        rider.Tile == groundGoal.Tile;
                }));
            Require(run.InSimulation(mission, () => preCount == 1 && postCount == 1),
                "one map click produced more than one matching group order");
            note($"MIXED_ARRIVAL spearman={spearman} entry={entry} final={spear} knight={knight} final={rider}");
            note(run.InSimulation(mission, () => CheckPortals("mixed-arrived", ladderExpected: false)));
        }

        private IEnumerable<AutomationWait> CrossClimbingGroup(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var player = GamePlayerManagerAPI.Instance;
            int x = wallX, y = wallY + 3;
            Require(player.SetSelectedChimps(new List<int> { spearman.Id, secondSpearman.Id }), "spearman group selection refused");
            player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
            int tribe = 0, accepted = 0;
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Post && args.TribeId == tribe &&
                    (args.TileX, args.TileY) == (x, y) && args.ReturnValue == 1)
                    accepted++;
            });
            using (var input = new LadderMapInput(x, y))
            {
                yield return AutomationWait.Until("both spearmen belong to the same selected tribe", () =>
                    run.InSimulation(mission, () =>
                    {
                        tribe = TryReadSelectedTribe(secondSpearman, eChimps.CHIMP_TYPE_SPEARMAN);
                        return tribe != 0 && CursorMatches(x, y);
                    }));
                input.Click();
                yield return AutomationWait.Until("the native dispatcher consumed the group move", () =>
                    input.ClickConsumed && run.InSimulation(mission, () => accepted == 1));
            }

            var actors = new[] { spearman, secondSpearman };
            var entries = new Observation[actors.Length];
            var arrivals = new Observation[actors.Length];
            yield return AutomationWait.Until("both actors climb and reach the original crown goal", () =>
                run.InSimulation(mission, () =>
                {
                    Require(accepted == 1 && ReadPortals().SequenceEqual(before),
                        "the group used a native portal or received another matching command");
                    for (int i = 0; i < actors.Length; i++)
                    {
                        var state = Read(actors[i]);
                        Require(state.Live, $"group actor {actors[i]} disappeared: {state}");
                        if (!entries[i].Live && state.Climbing)
                        {
                            Require(state.Region == groundRegion && state.Tile == installedFoot,
                                $"unexpected group actor entry {actors[i]}: {state}");
                            entries[i] = state;
                        }
                        Require(entries[i].Live || state.Region == groundRegion,
                            $"group actor {actors[i]} crossed without a live climb: {state}");
                        if (entries[i].Live && !state.Climbing && state.Region == crownRegion && state.Tile == Destination)
                            arrivals[i] = state;
                    }
                    return arrivals.All(item => item.Live);
                }));
            for (int i = 0; i < actors.Length; i++)
                note($"CLIMBING_GROUP_ARRIVAL tribe={tribe} actor={actors[i]} entry={entries[i]} final={arrivals[i]}");
        }

        private int TryReadMixedTribe() => TryReadSelectedTribe(knight, eChimps.CHIMP_TYPE_KNIGHT);

        private unsafe int TryReadSelectedTribe(Actor second, eChimps type)
        {
            if (!LocalSelectionAPI.TryCapture(owner, out var selection) || selection.Count != 2 ||
                !((selection[0].UnitId == spearman.Id && selection[1].UnitId == second.Id) ||
                  (selection[0].UnitId == second.Id && selection[1].UnitId == spearman.Id)) ||
                !UnitAccess.TryGetById(spearman.Id, out GameUnit* foot, out _) ||
                !UnitAccess.TryGetById(second.Id, out GameUnit* companion, out _) ||
                foot->r_GlobalId != spearman.GlobalId || companion->r_GlobalId != second.GlobalId ||
                foot->r_UnitChimp != eChimps.CHIMP_TYPE_SPEARMAN || companion->r_UnitChimp != type ||
                !UnitAccess.IsReallyAlive(foot) || !UnitAccess.IsReallyAlive(companion) ||
                foot->r_TribeId == 0 || foot->r_TribeId != companion->r_TribeId ||
                !Tribes.TryGetTribeById(foot->r_TribeId, out GameTribe* group) || group == null ||
                group->r_PlayerIdOwner != owner || group->r_UnitsInGroup != selection.Count)
                return 0;
            return foot->r_TribeId;
        }

        private (int X, int Y, int Tile) FindKnightGroundGoal()
        {
            for (int distance = 25; distance >= 15; distance--)
            for (int dy = -4; dy <= 4; dy++)
            {
                int x = wallX - distance, y = wallY + dy;
                if (!Tiles.IsTileInsideMapBounds(x, y))
                    continue;
                int tile = Tile(x, y);
                if (Region(tile) == groundRegion && Tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.IsLand &&
                    Tiles.GetStructureLayer()[tile] == 0 && Tiles.GetChimpLayer()[tile] == 0)
                    return (x, y, tile);
            }
            throw new InvalidOperationException("No clear same-region ground goal for the knight's earlier order.");
        }

        private readonly struct KnightOrder
        {
            public readonly (int GoalX, int GoalY, int LegX, int LegY, int State, int Substep, int Index, int Length, int Portal) Plan;

            public KnightOrder(int goalX, int goalY, int legX, int legY, int state, int substep, int index, int length, int portal)
            {
                Plan = (goalX, goalY, legX, legY, state, substep, index, length, portal);
            }

            public bool Targets(int x, int y) => Plan.GoalX == x && Plan.GoalY == y &&
                Plan.LegX == x && Plan.LegY == y && Plan.Portal == 0;

            public bool WalkingTo(int x, int y) => Targets(x, y) && Plan.State != 0 && Plan.Index < Plan.Length;

            public override string ToString() => $"goal={Plan.GoalX},{Plan.GoalY} leg={Plan.LegX},{Plan.LegY} " +
                $"path={Plan.State}/{Plan.Substep}/{Plan.Index}/{Plan.Length} portal={Plan.Portal}";
        }

        private unsafe KnightOrder ReadKnightOrder()
        {
            if (!UnitAccess.TryGetById(knight.Id, out GameUnit* unit, out _) || unit->r_GlobalId != knight.GlobalId)
                return default;
            return new KnightOrder(unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2,
                unit->r_TargetTilePositionX, unit->r_TargetTilePositionY, unit->r_PathPlanStateBitFlags,
                unit->r_MovementSubstep, unit->r_CurrentPathPlanIndex, unit->r_PathPlanLength, unit->r_SelectedConnectionRecordId);
        }

        private static unsafe bool CursorMatches(int x, int y)
        {
            var cursor = GamePlayerManagerAPI.Instance.GetCursorManager();
            return !cursor.IsNull && cursor.Pointer->r_MouseTileX == x && cursor.Pointer->r_MouseTileY == y;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        private IEnumerable<AutomationWait> Descend(AutomationRun run)
        {
            var mission = run.CurrentMission;
            int x = wallX - 6, y = wallY - 1;
            int destination = run.InSimulation(mission, () =>
            {
                int tile = Tile(x, y);
                var actor = Read(spearman);
                Require(actor.Live && actor.Region == crownRegion && Region(tile) == groundRegion &&
                    Tiles.GetChimpLayer()[tile] == 0 && IssueMove(spearman, x, y),
                    $"ordinary descent order failed at {x},{y}: {actor}");
                return tile;
            });
            Observation entry = default;
            yield return AutomationWait.Until("spearman begins the descent on the crown",
                () => run.InSimulation(mission, () =>
                {
                    entry = Read(spearman);
                    Require(entry.Live && entry.Region == crownRegion,
                        $"actor left the crown without a descent: {entry}");
                    return entry.Climbing;
                }));
            note($"DESCENT_ENTRY actor={spearman} {entry}");
            note(run.InSimulation(mission, () => CheckPortals("descending", ladderExpected: !expectSlotless)));

            Observation arrived = default;
            yield return AutomationWait.Until("spearman finishes at its original ground destination",
                () => run.InSimulation(mission, () =>
                {
                    arrived = Read(spearman);
                    Require(arrived.Live, "spearman disappeared during the descent");
                    return !arrived.Climbing && arrived.Tile == destination && arrived.Region == groundRegion;
                }));
            Require(arrived.Height < entry.Height, $"descent did not lower the actor: entry={entry}, arrival={arrived}");
            note($"DESCENT_ARRIVAL actor={spearman} requested={destination} {arrived}");
            note(run.InSimulation(mission, () => CheckPortals("descended", ladderExpected: !expectSlotless)));
        }

        private IEnumerable<AutomationWait> CrossFromFoot(AutomationRun run)
        {
            var mission = run.CurrentMission;
            Require(run.InSimulation(mission, () =>
            {
                var geometryReady = SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry);
                if (!geometryReady)
                    return false;
                var (x, y) = geometry.GetEntryCoordinates(geometry.Foot);
                return IssueMove(spearman, x, y);
            }), "ordinary movement to the existing foot was rejected");
            yield return AutomationWait.Until("spearman stands at the foot before receiving a new target",
                () => run.InSimulation(mission, () => StandingAtFoot(spearman)));
            note(run.InSimulation(mission, () => $"STANDING_ENTRY_SETUP actor={spearman} {Read(spearman)}"));
            foreach (var wait in Cross(run))
                yield return wait;
        }

        private unsafe bool StandingAtFoot(Actor actor) =>
            UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
            unit->r_GlobalId == actor.GlobalId && unit->r_CurrentPositionTileId == installedFoot &&
            unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8;

        private IEnumerable<AutomationWait> RequireBlocked(AutomationRun run, Actor actor, string phase)
        {
            var mission = run.CurrentMission;
            var (start, accepted) = run.InSimulation(mission, () =>
            {
                var current = Read(actor);
                Require(current.Live && current.Region == groundRegion && Tiles.GetChimpLayer()[Destination] == 0,
                    $"invalid blocked check {phase} start: {current}");
                return (current, MoveToDestination(actor));
            });
            const int observationTicks = 160;
            Observation sample = default;
            yield return AutomationWait.Until($"{observationTicks} ticks without climb or crown entry",
                () => run.InSimulation(mission, () =>
                {
                    sample = Read(actor);
                    Require(sample.Live && !sample.Climbing && sample.Region == groundRegion,
                        $"{phase} actor acquired the restricted transition: {sample}");
                    return sample.Tick - start.Tick >= observationTicks;
                }));
            note($"BLOCKED phase={phase} actor={actor} commandAccepted={accepted} {sample}");
        }

        private IEnumerable<AutomationWait> Remove(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var approaching = run.InSimulation(mission, () =>
                Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 7, wallY - 3));
            yield return AutomationWait.Until("ground approach actor initialized",
                () => run.InSimulation(mission, () => Read(approaching).Live));
            var origin = run.InSimulation(mission, () =>
            {
                var actor = Read(approaching);
                Require(actor.Region == groundRegion && MoveToDestination(approaching),
                    "ordinary movement to the crown was rejected before the removal");
                return actor;
            });
            Observation removedAt = default;
            yield return AutomationWait.Until("remove ladder after actual ground movement",
                () => run.InSimulation(mission, () =>
                {
                    var state = Read(approaching);
                    Require(state.Live && !state.Climbing && state.Region == groundRegion && state.Tile != installedFoot,
                        $"actor left the ground approach before the removal trigger: {state}");
                    if (state.Tile == origin.Tile)
                        return false;
                    Require(Read(ladder).Live, "the test ladder was gone before removal");
                    Units.KillUnit(ladder.Id);
                    removedAt = state;
                    return true;
                }));
            note($"APPROACH_REMOVAL actor={approaching} {removedAt}");
            yield return AutomationWait.Until("retired ladder and abandoned ground approach",
                () => run.InSimulation(mission, () =>
                {
                    var state = Read(approaching);
                    Require(state.Live && !state.Climbing && state.Region == groundRegion,
                        $"actor acquired a transition after approach removal: {state}");
                    return state.Tick - removedAt.Tick >= 160 &&
                        (Tiles.GetTilePropertyFlag(installedFoot) & LadderFootMarker) == 0 &&
                        ReadPortals().SequenceEqual(before);
                }));
            note(run.InSimulation(mission, () => CheckPortals("removed", ladderExpected: false)));
            var fresh = run.InSimulation(mission, () => Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 5, wallY - 2));
            yield return AutomationWait.Until("fresh ground actor initialized",
                () => run.InSimulation(mission, () => Read(fresh).Live));
            foreach (var wait in RequireBlocked(run, fresh, "removed"))
                yield return wait;
        }

        private IEnumerable<AutomationWait> OpposingSpearman(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var hostile = run.InSimulation(mission, () =>
                Spawn(opponent, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 6, wallY + 4));
            int wardedHits = 0;
            using var projectile = UnitR3EventHooks.OnUnitTakeProjectileDamage.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.AttackedUnitId == hostile.Id && SameLiveActor(hostile))
                {
                    args.SkipOriginalFunction = true;
                    wardedHits++;
                }
            });
            using var melee = UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.DamagedUnitId == hostile.Id && SameLiveActor(hostile))
                {
                    args.SkipOriginalFunction = true;
                    wardedHits++;
                }
            });
            yield return AutomationWait.Until("opposing spearman initialized",
                () => run.InSimulation(mission, () => Read(hostile).Live));
            foreach (var wait in RequireBlocked(run, hostile, "opposing-spearman"))
                yield return wait;
            note(run.InSimulation(mission, () =>
            {
                Require(Read(ladder).Live && (Tiles.GetTilePropertyFlag(installedFoot) & LadderFootMarker) != 0,
                    "the access check lost its active ladder");
                Units.KillUnit(hostile.Id);
                return CheckPortals("after-opposing-spearman", ladderExpected: !expectSlotless) +
                    $" blockedIncidentalDamage={wardedHits}";
            }));
        }

        private static unsafe bool SameLiveActor(Actor actor) =>
            UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) &&
            unit->r_GlobalId == actor.GlobalId && UnitAccess.IsReallyAlive(unit);

        private IEnumerable<AutomationWait> RemoveDuringClimb(AutomationRun run)
        {
            var mission = run.CurrentMission;
            Actor retired = ladder;
            yield return AutomationWait.Until("replacement approaches a free tile", () => run.InSimulation(mission,
                () => Tiles.GetChimpLayer()[Tile(wallX - 2, wallY)] == 0));
            foreach (var wait in Install(run))
                yield return wait;
            Require(retired.GlobalId != ladder.GlobalId, "replacement ladder reused the retired object's identity");

            var climber = run.InSimulation(mission, () =>
                Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 5, wallY + 4));
            yield return AutomationWait.Until("replacement climber initialized",
                () => run.InSimulation(mission, () => Read(climber).Live));
            Require(run.InSimulation(mission, () => MoveToDestination(climber)),
                "ordinary move to the crown via the replacement ladder was rejected");
            string removalEvidence = null;
            yield return AutomationWait.Until("remove the ladder under a confirmed live climber",
                () => run.InSimulation(mission, () =>
                {
                    var state = Read(climber);
                    Require(state.Live && state.Region == groundRegion,
                        $"actor left the exterior before the removal trigger: {state}");
                    if (!state.Climbing || state.Progress <= 0)
                        return false;
                    removalEvidence = $"CLIMB_REMOVAL actor={climber} {state} " +
                        CheckPortals("before-mid-climb-removal", ladderExpected: !expectSlotless);
                    Units.KillUnit(ladder.Id);
                    return true;
                }));
            note(removalEvidence);
            yield return AutomationWait.Until("same climber enters the native falling action",
                () => run.InSimulation(mission, () => IsFalling(climber)));
            yield return WaitForRetirement(run);
            note(run.InSimulation(mission, () => CheckPortals("removed-mid-climb", ladderExpected: false)));
        }

        private AutomationWait WaitForRetirement(AutomationRun run) =>
            AutomationWait.Until("ladder marker and original native records restored", () => run.InSimulation(run.CurrentMission,
                () => (Tiles.GetTilePropertyFlag(installedFoot) & LadderFootMarker) == 0 &&
                      ReadPortals().SequenceEqual(before)));

        private IEnumerable<AutomationWait> ParallelLadders(AutomationRun run)
        {
            var mission = run.CurrentMission;
            int north = wallY - 2, south = wallY + 2;
            foreach (var wait in InstallAt(run, north)) yield return wait;
            Actor first = ladder;
            int firstFoot = installedFoot;
            foreach (var wait in InstallAt(run, south)) yield return wait;
            Actor second = ladder;
            int secondFoot = installedFoot;
            Require(firstFoot != secondFoot, "parallel ladders resolved to the same footing");

            Actor seeker = run.InSimulation(mission, () => Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 3, north));
            yield return AutomationWait.Until("closer-ladder seeker initialized",
                () => run.InSimulation(mission, () => Read(seeker).Live));
            int firstTarget = Tile(wallX, wallY - 4);
            Require(run.InSimulation(mission, () => IssueMove(seeker, wallX, wallY - 4)),
                "the ordinary move with two ladders was refused");
            foreach (var wait in ReachThrough(run, seeker, firstFoot, firstTarget)) yield return wait;
            Require(run.InSimulation(mission, () =>
            {
                if (!SlotlessLadderGeometry.TryReadInstalled(first.Id, first.GlobalId, out _) ||
                    !SlotlessLadderGeometry.TryReadInstalled(second.Id, second.GlobalId, out _))
                    return false;
                Units.KillUnit(first.Id);
                return true;
            }), "one of the two installed ladders disappeared before the controlled removal");
            yield return AutomationWait.Until("first ladder retires and second remains reachable",
                () => run.InSimulation(mission, () => (Tiles.GetTilePropertyFlag(firstFoot) & LadderFootMarker) == 0 &&
                    SlotlessLadderGeometry.TryReadInstalled(second.Id, second.GlobalId, out _)));

            Actor follower = run.InSimulation(mission, () => Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 3, south));
            yield return AutomationWait.Until("surviving-ladder seeker initialized",
                () => run.InSimulation(mission, () => Read(follower).Live));
            Require(run.InSimulation(mission, () => MoveToDestination(follower)),
                "the ordinary move via the remaining ladder was refused");
            foreach (var wait in ReachThrough(run, follower, secondFoot, Destination)) yield return wait;
            note(run.InSimulation(mission, () => CheckPortals("parallel-ladders", ladderExpected: false)));
        }

        private IEnumerable<AutomationWait> ReachThrough(AutomationRun run, Actor actor, int foot, int target)
        {
            var mission = run.CurrentMission;
            yield return AutomationWait.Until("expected ladder and original goal", () => run.InSimulation(mission, () =>
            {
                var state = Read(actor);
                Require(state.Live, $"parallel-ladder actor {actor} disappeared");
                if (!state.Climbing) return false;
                Require(state.Tile == foot && ReadPortals().SequenceEqual(before),
                    $"actor {actor} used an unexpected entry or a native portal: {state}");
                return true;
            }));
            yield return AutomationWait.Until("parallel-ladder actor finishes its original goal", () =>
                run.InSimulation(mission, () =>
                {
                    var state = Read(actor);
                    return state.Live && !state.Climbing && state.Tile == target && state.Region == crownRegion;
                }));
            note($"PARALLEL_LADDER actor={actor} foot={foot} requested={target} " +
                run.InSimulation(mission, () => Read(actor)));
        }

        private static unsafe bool IsFalling(Actor actor)
        {
            Require(UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) &&
                unit->r_GlobalId == actor.GlobalId, "the climber disappeared before the native fall was observed");
            Require(!IsCrown(unit->r_CurrentPositionTileId), "the climber reached the wall after removal");
            return unit->r_AIState == FallingAction && unit->r_IsKilledByProjectile != 0;
        }

        private static bool IsCrown(uint tile) =>
            tile <= int.MaxValue && Tiles.IsValidTileId((int)tile) &&
            (Tiles.GetTilePropertyFlag((int)tile) & TilePropertyFlag.IsWall) != 0;

        private int Destination => Tile(wallX, wallY + 3);
        private bool MoveToDestination(Actor actor) => IssueMove(actor, wallX, wallY + 3);
        private static bool IssueMove(Actor actor, int x, int y) =>
            Tribes.IssueMoveHereCommand(AssignTribe(actor), x, y);

        private static unsafe Actor Spawn(int player, eChimps type, int x, int y)
        {
            int tile = Tile(x, y);
            Require(Tiles.GetChimpLayer()[tile] == 0, $"spawn tile ({x},{y}) is occupied");
            int id = checked((int)Units.CreateUnitLocal(player, player, x, y, Tiles.GetHeightLayer()[tile], type));
            Require(id > 0, $"native creation refused {type} at ({x},{y})");
            Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                unit->r_GlobalId != 0 && unit->r_UnitChimp == type && unit->r_ControllableForPlayerId == player,
                $"could not resolve spawned {type} at ({x},{y})");
            return new Actor(id, unit->r_GlobalId);
        }

        private static unsafe int AssignTribe(Actor actor)
        {
            Require(UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) &&
                unit->r_AliveState == AliveState.IsAlive && unit->r_GlobalId == actor.GlobalId,
                $"actor {actor} cannot take a command");
            int previous = unit->r_TribeId;
            if (previous != 0 && Tribes.TryGetTribeById(previous, out GameTribe* group) && group != null &&
                group->r_LeaderUnitId == actor.Id && group->r_UnitsInGroup == 1)
            {
                SetHoldStance(previous, actor);
                return previous;
            }
            int tribe = checked((int)Tribes.Create(unit->r_ControllableForPlayerId));
            Require(tribe > 0 && (previous == 0 || Tribes.UnassignUnit(previous, actor.Id)) &&
                Tribes.AssignUnit(tribe, actor.Id) && unit->r_TribeId == tribe &&
                Tribes.GetLeaderUnitId(tribe) == actor.Id, $"could not isolate actor {actor} in a single-unit tribe");
            SetHoldStance(tribe, actor);
            return tribe;
        }

        private static void SetHoldStance(int tribe, Actor actor) =>
            Require(Tribes.SetStance(tribe, TribeStance.Hold) && Tribes.SetAttackNearestUnit(tribe, false),
                $"could not disable automatic combat for actor {actor}");

        private static Observation Read(Actor actor)
        {
            if (!TryActor(actor, out var state))
                return default;
            return new Observation(state.Climbing, Region(state.Tile), state.Tile, state.Height,
                GameTimeManagerAPI.Instance.GetElapsedMapTicks(), state.Progress);
        }

        private static unsafe bool TryActor(Actor actor,
            out (int Tile, int Action, int Height, bool Climbing, int Progress) state)
        {
            state = default;
            if (!UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) ||
                unit->r_GlobalId != actor.GlobalId || unit->r_AliveState != AliveState.IsAlive ||
                unit->r_IsKilledByProjectile != 0)
                return false;
            state = (checked((int)unit->r_CurrentPositionTileId), unit->r_AIState, unit->r_HeightElevation,
                unit->r_InterestingTodo1 == (int)PathConnectionClass.LadderClimb, unchecked((short)unit->N000000BF));
            return true;
        }

        private string CheckPortals(string label, bool ladderExpected)
        {
            var records = ReadPortals();
            bool IsSubject((int Slot, PathConnectionClass Class, uint Serial, int Subject, uint Identity) item) =>
                item.Class == PathConnectionClass.LadderClimb && item.Subject == ladder.Id && item.Identity == ladder.GlobalId;
            Require(records.Count(IsSubject) == (ladderExpected ? 1 : 0) &&
                records.Where(record => !IsSubject(record)).SequenceEqual(before),
                $"portal inventory mismatch for {label}. Baseline={PortalsToString(before)} actual={PortalsToString(records)}");
            return $"PORTALS phase={label} slotless={expectSlotless} ladder={ladder} active={PortalsToString(records)}";
        }

        private static unsafe (int Slot, PathConnectionClass Class, uint Serial, int Subject, uint Identity)[] ReadPortals()
        {
            var active = new List<(int, PathConnectionClass, uint, int, uint)>();
            var records = Pathing.GetPathConnectionRecords();
            Require(records.Length > GamePathingManagerAPI.LAST_PATH_CONNECTION_RECORD_ID,
                "native portal record span does not cover every usable slot");
            for (int slot = GamePathingManagerAPI.FIRST_PATH_CONNECTION_RECORD_ID;
                slot <= GamePathingManagerAPI.LAST_PATH_CONNECTION_RECORD_ID; slot++)
            {
                ref var record = ref records[slot];
                if (record.r_IsActive != 0)
                    active.Add((slot, record.r_ConnectionClass, record.r_RecordGlobalId,
                        record.r_UnitId != 0 ? record.r_UnitId : record.r_BuildingId, record.r_SubjectGlobalId));
            }
            return active.ToArray();
        }

        private static string PortalsToString(
            (int Slot, PathConnectionClass Class, uint Serial, int Subject, uint Identity)[] records) =>
            $"count={records.Length}[{string.Join(",", records.Select(r => $"{r.Slot}/{r.Class}/{r.Serial}/{r.Subject}/{r.Identity}"))}]";

        private static int Region(int tile)
        {
            var grid = Pathing.GetPathComponentGrid();
            return (uint)tile < (uint)grid.Length ? grid[tile] : 0;
        }

        private static int Tile(int x, int y) => Tiles.GetTileId(x, y);

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
