using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed class LadderAcceptanceFixture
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
        private readonly Action<string> note;
        private int owner, opponent, wallX, wallY, groundRegion, crownRegion, installedFoot;
        private Actor ladder, spearman, knight;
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

        private LadderAcceptanceFixture(bool expectSlotless, Action<string> note)
        {
            this.expectSlotless = expectSlotless;
            this.note = note;
        }

        internal static IEnumerable<AutomationStep> CreateSteps(bool expectSlotless, Action<string> note) =>
            new LadderAcceptanceFixture(expectSlotless, note).Steps();

        private IEnumerable<AutomationStep> Steps()
        {
            yield return new AutomationStep("fixed skirmish", TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep("plain wall and native portal baseline", TimeSpan.FromSeconds(45), Prepare, true);
            yield return new AutomationStep("ordinary move without ladder", TimeSpan.FromSeconds(30),
                run => RequireBlocked(run, spearman, "without-ladder"), true);
            yield return new AutomationStep("install ladder and inspect native occupancy", TimeSpan.FromSeconds(65), Install, true);
            yield return new AutomationStep("spearman climbs and reaches original destination", TimeSpan.FromSeconds(65), Cross, true);
            yield return new AutomationStep("knight cannot climb", TimeSpan.FromSeconds(35),
                run => RequireBlocked(run, knight, "knight"), true);
            yield return new AutomationStep("opposing spearman cannot use the ladder", TimeSpan.FromSeconds(40),
                OpposingSpearman, true);
            yield return new AutomationStep("remove ladder and test a fresh approach", TimeSpan.FromSeconds(65), Remove, true);
            yield return new AutomationStep("remove replacement ladder during a live climb", TimeSpan.FromSeconds(85),
                RemoveDuringClimb, true);
        }

        private static IEnumerable<AutomationWait> Start(AutomationRun run)
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "CustomLords", "DoNothing");
            var passive = new SkirmishAiSlot("DoNothing")
            {
                Placement = new SkirmishSlotPlacement(startPosition: 0, team: 2),
                Aivs = new[] { new SkirmishAiv(Path.Combine(directory, "DoNothing.aivjson")) },
                Aic = Path.Combine(directory, "DoNothing.lordjson"),
                AivRotationDegrees = 0
            };
            foreach (var wait in run.StartSkirmish(new SkirmishStartOptions(MapName, new[] { passive })
            {
                Human = new SkirmishSlotPlacement(startPosition: 1, team: 1),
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
                spearman = Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 5, wallY);
                knight = Spawn(owner, eChimps.CHIMP_TYPE_KNIGHT, wallX - 5, wallY + 2);
                return $"BASELINE ground={groundRegion} crown={crownRegion} portals={PortalsToString(before)}";
            }));
            yield return AutomationWait.Until("live spearman and knight", () => run.InSimulation(mission,
                () => Read(spearman).Live && Read(knight).Live));
        }

        private string BuildWall()
        {
            var players = GamePlayerManagerAPI.Instance;
            owner = players.GetLocalPlayerId();
            opponent = 2;
            Require(owner == 1 && players.IsAIPlayer(opponent) && !players.IsPlayerAlliedTo(owner, opponent),
                "unexpected human, passive opponent or team assignment");
            var ownKeep = players.GetPlayerKeepPosition(owner);
            var enemyKeep = players.GetPlayerKeepPosition(opponent);
            Require(Tiles.IsTileInsideMapBounds(ownKeep.X, ownKeep.Y) &&
                Tiles.IsTileInsideMapBounds(enemyKeep.X, enemyKeep.Y) &&
                (ownKeep.X != enemyKeep.X || ownKeep.Y != enemyKeep.Y), "keep anchors were not established");
            (wallX, wallY) = FindSite(enemyKeep.X, enemyKeep.Y, ownKeep.X, ownKeep.Y);
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            int needed = 2 * WallHalfLength + 1;
            int stock = players.GetGoodAmount(opponent, stone);
            if (stock < needed)
                players.TryAddGood(opponent, stone, needed - stock);
            Require(players.GetGoodAmount(opponent, stone) >= needed, "the wall builder needs native stone");
            var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
            int previous = range.GetValue();
            try
            {
                range.SetValue(Tiles.GetCurrentMapSize());
                for (int y = wallY - WallHalfLength; y <= wallY + WallHalfLength; y++)
                    GameBuildingManagerAPI.Instance.CreateWall(opponent, wallX, y, wallX, y, eMappers.MAPPER_WALL);
            }
            finally { range.SetValue(previous); }

            for (int y = wallY - WallHalfLength; y <= wallY + WallHalfLength; y++)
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

        private static (int X, int Y) FindSite(int keepX, int keepY, int ownX, int ownY)
        {
            for (int radius = 26; radius <= 90; radius += 4)
            for (int dy = -radius; dy <= radius; dy += 2)
            for (int dx = -radius; dx <= radius; dx += 2)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                    continue;
                int x = keepX + dx, y = keepY + dy;
                if (Math.Max(Math.Abs(x - ownX), Math.Abs(y - ownY)) >= 30 && IsFlatSite(x, y))
                    return (x, y);
            }
            throw new InvalidOperationException("No flat clear wall fixture site near the fixed opposing keep.");
        }

        private static bool IsFlatSite(int x, int y)
        {
            if (!Tiles.IsTileInsideMapBounds(x, y))
                return false;
            int elevation = Tiles.GetTileHeight(Tile(x, y));
            int region = Region(Tile(x, y));
            if (region <= 0)
                return false;
            for (int yy = y - WallHalfLength - 1; yy <= y + WallHalfLength + 1; yy++)
            for (int xx = x - 7; xx <= x + 3; xx++)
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

        private IEnumerable<AutomationWait> Install(AutomationRun run)
        {
            var mission = run.CurrentMission;
            ladder = run.InSimulation(mission, () => Spawn(owner, eChimps.CHIMP_TYPE_LADDERMAN, wallX - 2, wallY));
            yield return AutomationWait.Until("ladderman initialized", () => run.InSimulation(mission, () => Read(ladder).Live));
            Require(run.InSimulation(mission, () => Tribes.AttachLadderToWall(AssignTribe(ladder), Tile(wallX, wallY))),
                "ordinary AttachLadderToWall order rejected");
            yield return AutomationWait.Until("installed ladder and geometry",
                () => run.InSimulation(mission, () =>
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
            note(run.InSimulation(mission, () => CheckPortals("installed", ladderExpected: !expectSlotless)));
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

        private IEnumerable<AutomationWait> Cross(AutomationRun run)
        {
            var mission = run.CurrentMission;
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
            run.InSimulation(mission, () =>
            {
                Require(Read(ladder).Live, "the test ladder was gone before removal");
                Units.KillUnit(ladder.Id);
                return true;
            });
            yield return WaitForRetirement(run);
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
            yield return AutomationWait.Until("opposing spearman initialized",
                () => run.InSimulation(mission, () => Read(hostile).Live));
            foreach (var wait in RequireBlocked(run, hostile, "opposing-spearman"))
                yield return wait;
            note(run.InSimulation(mission, () =>
            {
                Require(Read(ladder).Live && (Tiles.GetTilePropertyFlag(installedFoot) & LadderFootMarker) != 0,
                    "the access check lost its active ladder");
                Units.KillUnit(hostile.Id);
                return CheckPortals("after-opposing-spearman", ladderExpected: !expectSlotless);
            }));
        }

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
