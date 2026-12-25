using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private static readonly PendingRescueSaveProbe PendingRescue = new PendingRescueSaveProbe();

        internal static void RegisterPendingRescueSaveChecks()
        {
            Runner.Register("PendingRescue.Arm", _ => GameSteps.Do(PendingRescue.Arm));
            Runner.Register("PendingRescue.WaitSaveWindow", _ => WaitForPendingRescue(PendingRescue, "the synchronized save request window", PendingRescue.AtSaveWindow));
            Runner.Register("PendingRescue.ReadArchive", s => GameSteps.Do(() => PendingRescue.ReadArchive(SaveName(s))));
            Runner.Register("PendingRescue.ExpectRestored", _ => WaitForPendingRescue(PendingRescue, "the reloaded actors to reach their original goals", PendingRescue.Finished));
            RegisterPendingRescueRepairChecks();
        }

        private static IEnumerable<Wait> WaitForPendingRescue(PendingRescueSaveProbe probe, string description, Func<bool> condition)
        {
            yield return new Until(description, () => { probe.CheckFault(); return condition(); });
        }

        private sealed unsafe partial class PendingRescueSaveProbe : IUnitMoveObserver, IUnitMoveInvocation
        {
            private const string RescueOwner = "BugfixesAndQoL_Serp";
            private const int Owner = 3, RequestTick = 550;
            private const int BridgeSide = 5, TribeCapacity = 32;
            // More than eight full production drain passes. The archive must prove the real Chore write tick.
            private const int Population = 65;
            private readonly bool repairMode;
            private string Registration => repairMode ? "pending-rescue-repair-mp" : "pending-rescue-save-mp";
            private int SpawnTick => repairMode ? 1900 : 520;
            private int BridgeTick => repairMode ? 2014 : 554;

            private sealed class Actor
            {
                internal int Id, Tribe, Source, GoalX, GoalY;
                internal uint Global, TribeGlobal, Health;
                internal int ReloadMoves;
                internal int RepairedMoveOrigin;
                internal bool AwaitedRepairMove;
            }

            private sealed class Tribe
            {
                internal int Id, GoalX, GoalY;
                internal uint Global;
                internal readonly List<Actor> Members = new List<Actor>();
            }

            private readonly Dictionary<int, Actor> actors = new Dictionary<int, Actor>();
            private readonly List<Tribe> tribes = new List<Tribe>();
            private int bridgeX, bridgeY, bridgeId, loadedAnchor;
            private long sourceSession, sourceWorld, loadedSession;
            private bool armed, prepared, sourceCaptured, passed;
            private string fault;

            internal PendingRescueSaveProbe(bool repairMode = false) => this.repairMode = repairMode;

            internal void Arm()
            {
                Runner.Require(!Volatile.Read(ref armed), "the pending rescue fixture is already armed");
                BindProofReaders();
                if (repairMode) ArmRepair();
                Runner.Require(UnitMoveEvents.TryRegister(FrameworkPlugin.Guid, Registration, this, out string reason,
                    enabled: () => Volatile.Read(ref armed) && !Volatile.Read(ref passed)), reason);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, Registration + "-source", SourceTick,
                    out reason, order: 1000), reason);
                Action<int> restoredTick = repairMode ? RepairTick : LoadedTick;
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, Registration + "-restored", restoredTick,
                    out reason, order: -1000), reason);
                Volatile.Write(ref armed, true);
            }

            internal bool AtSaveWindow()
            {
                if (!SimulationTickEvents.TryGetCurrentTick(out int tick) || tick < RequestTick) return false;
                Runner.Require(tick < BridgeTick && Volatile.Read(ref prepared),
                    $"missed save request window before the controlled bridge: tick={tick}");
                return true;
            }

            internal bool Finished() => Volatile.Read(ref passed);

            internal void CheckFault()
            {
                string error = Volatile.Read(ref fault);
                Runner.Require(error == null, error);
            }

            private void SourceTick(int tick)
            {
                if (!Volatile.Read(ref armed) || Volatile.Read(ref fault) != null || FrameworkPlugin.Missions.Current?.IsSave != false) return;
                try
                {
                    if (tick == SpawnTick) Prepare();
                    if (tick == BridgeTick) Trap();
                }
                catch (Exception error) { Volatile.Write(ref fault, $"source tick {tick}: {error}"); }
            }

            private void Prepare()
            {
                var mission = FrameworkPlugin.Missions.Current;
                Runner.Require(mission.Mode.IsRealMultiplayer && GamePlayerManagerAPI.Instance.IsAIPlayer(Owner),
                    "the bridge fixture requires the fixed AI slot in real multiplayer");
                Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out sourceSession, out sourceWorld) &&
                    sourceSession == mission.SessionId && sourceWorld != 0, "the fixture source has no current native world");
                var keep = PairedResyncSteps.KeepPosition(Owner);
                var site = FindSquare(keep.X, keep.Y, 12, 24, 136, 8, (x, y) =>
                    !repairMode || AwayFromRepairMoat(x, y, 12));
                bridgeX = site.X - 2;
                bridgeY = site.Y - 2;
                var tiles = GameTileManagerAPI.Instance;
                int height = tiles.GetTileHeight(tiles.GetTileId(bridgeX, bridgeY));
                var tribesApi = GameTribeManagerAPI.Instance;
                for (int first = 0; first < Population; first += TribeCapacity)
                {
                    var target = FindSquare(site.X, site.Y, 6, 24, 96, 12,
                        (x, y) => (!repairMode || AwayFromRepairMoat(x, y, 6)) &&
                            tribes.All(t => Math.Max(Math.Abs(x - t.GoalX), Math.Abs(y - t.GoalY)) >= 16));
                    var tribe = new Tribe { Id = checked((int)tribesApi.Create(Owner, false)), GoalX = target.X, GoalY = target.Y };
                    Runner.Require(tribesApi.TryGetTribeById(tribe.Id, out GameTribe* group) && group != null && group->r_GlobalId != 0,
                        "the ordinary test tribe was not created");
                    tribe.Global = group->r_GlobalId;
                    tribes.Add(tribe);
                    for (int i = first; i < Math.Min(first + TribeCapacity, Population); i++) Spawn(tribe, i, height);
                }
                Volatile.Write(ref prepared, true);
                AcceptLog.Info($"PENDING_RESCUE_SETUP tick={SpawnTick} owner={Owner} bridge=({bridgeX},{bridgeY}) population={actors.Count}");
            }

            private void Spawn(Tribe tribe, int index, int height)
            {
                int x = bridgeX + ((index & 1) == 0 ? 0 : BridgeSide - 1);
                int y = bridgeY + ((index & 2) == 0 ? 0 : BridgeSide - 1);
                int source = GameTileManagerAPI.Instance.GetTileId(x, y);
                int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Owner, Owner, x, y, height, eChimps.CHIMP_TYPE_SPEARMAN));
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId != 0 &&
                    unit->r_CurrentPositionTileId == source, "native spear spawn missed its bridge corner");
                var tribesApi = GameTribeManagerAPI.Instance;
                if (unit->r_TribeId > 0) tribesApi.UnassignUnit(unit->r_TribeId, id);
                Runner.Require(tribesApi.AssignUnit(tribe.Id, id), "native tribe assignment failed");
                var actor = new Actor { Id = id, Global = unit->r_GlobalId, Tribe = tribe.Id, TribeGlobal = tribe.Global, Source = source };
                actors.Add(id, actor);
                tribe.Members.Add(actor);
            }

            private static (int X, int Y) FindSquare(int cx, int cy, int halfSize, int minimum, int maximum, int step,
                Func<int, int, bool> allow)
            {
                for (int radius = minimum; radius <= maximum; radius += step)
                    for (int y = cy - radius; y <= cy + radius; y += step)
                        for (int x = cx - radius; x <= cx + radius; x += step)
                            if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) == radius && allow(x, y) && FlatClear(x, y, halfSize))
                                return (x, y);
                throw new StepFailure($"no flat ordinary clear test pad near ({cx},{cy}) with halfSize={halfSize}");
            }

            private static bool FlatClear(int x, int y, int radius)
            {
                var tiles = GameTileManagerAPI.Instance;
                if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
                for (int yy = y - radius; yy <= y + radius; yy++)
                    for (int xx = x - radius; xx <= x + radius; xx++)
                    {
                        if (!tiles.IsTileInsideMapBounds(xx, yy)) return false;
                        int tile = tiles.GetTileId(xx, yy);
                        if (!tiles.IsValidTileId(tile) || tiles.GetTileHeight(tile) != height ||
                            tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand || !tiles.IsTileWalkableAndUnoccupied(tile) ||
                            tiles.GetTileBuildingId(tile) != 0 || tiles.GetTileVegetationId(tile) != 0 || tiles.GetTileUnitId(tile) != 0) return false;
                    }
                return true;
            }

            private void Trap()
            {
                Runner.Require(actors.Count == Population && ReadPending().Length == 0, "the bridge source or its empty rescue baseline is missing");
                var tiles = GameTileManagerAPI.Instance;
                var targets = new HashSet<int>();
                foreach (var tribe in tribes)
                {
                    Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe.Id, tribe.GoalX, tribe.GoalY),
                        $"the native move was refused for tribe {tribe.Id}");
                    foreach (var actor in tribe.Members)
                    {
                        var unit = ReadActor(actor);
                        actor.Health = unit->r_CurrentHealth;
                        actor.GoalX = unit->r_TargetTilePositionX2;
                        actor.GoalY = unit->r_TargetTilePositionY2;
                        int goal = tiles.GetTileId(actor.GoalX, actor.GoalY);
                        Runner.Require(unit->r_CurrentPositionTileId == actor.Source && unit->r_PathPlanLength > 0 &&
                            (unit->r_PathPlanStateBitFlags == 2 || unit->r_PathPlanStateBitFlags == 4) &&
                            Math.Abs(actor.GoalX - tribe.GoalX) <= 6 && Math.Abs(actor.GoalY - tribe.GoalY) <= 6 &&
                            targets.Add(goal) && tiles.IsTileWalkableAndUnoccupied(goal),
                            $"unit {actor.Id} did not receive its own original route to an ordinary free goal");
                    }
                }
                var mapper = eMappers.MAPPER_DRAWBRIDGE;
                // variation: this type may read the value as its direction, so the tested 0 stays.
                GameBuildingManagerAPI.Instance.CreatePrefab(Owner, bridgeX, bridgeY, mapper, BuildingScales.GetScale(mapper), 0, true, true);
                bridgeId = tiles.GetTileBuildingId(tiles.GetTileId(bridgeX, bridgeY));
                Runner.Require(bridgeId != 0, "the original native drawbridge writer placed no building");
                for (int y = bridgeY; y < bridgeY + BridgeSide; y++)
                    for (int x = bridgeX; x < bridgeX + BridgeSide; x++)
                        Runner.Require(tiles.GetTileBuildingId(tiles.GetTileId(x, y)) == bridgeId, "the real bridge footprint differs");
                var pending = ReadPending();
                CheckRows(pending, requireAll: true);
                Volatile.Write(ref sourceCaptured, true);
                AcceptLog.Info($"PENDING_RESCUE_SOURCE tick={BridgeTick} bridge={bridgeId} pending={pending.Length}");
            }

            private static GameUnit* ReadActor(Actor actor)
            {
                bool sameTribe = GameTribeManagerAPI.Instance.TryGetTribeById(actor.Tribe, out GameTribe* group) &&
                    group != null && group->r_GlobalId == actor.TribeGlobal;
                Runner.Require(UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_GlobalId == actor.Global && unit->r_UnitChimp == eChimps.CHIMP_TYPE_SPEARMAN && unit->r_ControllableForPlayerId == Owner &&
                    unit->r_TribeId == actor.Tribe && (actor.Health == 0 || unit->r_CurrentHealth == actor.Health) && sameTribe,
                    $"unit {actor.Id}/{actor.Global} changed life or tribe");
                return unit;
            }

            IUnitMoveInvocation IUnitMoveObserver.TryBegin(UnitMoveContext context)
            {
                if (context.OriginOwnerGuid != RescueOwner) return null;
                if (repairMode && TrackRepairScopeAction(context.UnitId, "move")) return null;
                return context.SessionId == loadedSession && savedRows != null && savedRows.ContainsKey(context.UnitId) ? this : null;
            }

            void IUnitMoveInvocation.Complete(UnitMoveCompletion move)
            {
                try
                {
                    var actor = actors[move.Context.UnitId];
                    Runner.Require(move.IsCurrentWorld && (!repairMode || move.Context.WorldGeneration == repairedWorld) &&
                        move.NativeInvoked && move.NativeReturned && move.NativeResult == 1 &&
                        move.Context.X == actor.GoalX && move.Context.Y == actor.GoalY && ++actor.ReloadMoves == 1,
                        $"unit {actor.Id} did not receive one accepted owned continuation to its stored goal");
                    if (repairMode) actor.RepairedMoveOrigin = (int)ReadActor(actor)->r_CurrentPositionTileId;
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }
        }
    }
}
