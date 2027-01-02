using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using APIShared;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static RaidRetryProbe raidProbe;

        // Only the host places the second farm, using the game's synchronized mapper.
        private static IEnumerable<Wait> RaidSecondFarm(Step step)
        {
            RequireRole(host: true);
            var open = (X: step.Int(0), Y: step.Int(1));
            (int X, int Y) point;
            lock (Gate())
            {
                point = SecondFarmSite(open);
                AcceptLog.Info($"RAID_PARCEL x={point.X} y={point.Y}");
                PlaceMapper(eMappers.MAPPER_APPLEFARM, point.X, point.Y, 1);
            }
            yield return new Until("second apple farm", () => LogBuiltRaidFarm(point, 1));
        }

        private static unsafe (int X, int Y) SecondFarmSite((int X, int Y) open)
        {
            var tiles = GameTileManagerAPI.Instance;
            var organisms = tiles.GetOrganismLayer();
            for (int r = 17; r <= 110; r++)
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                int x = open.X + dx, y = open.Y + dy;
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int centre = tiles.GetTileId(x, y);
                if (tiles.GetTileType(centre) != TileType.OasisGrass) continue;
                int height = tiles.GetTileHeight(centre);
                bool clear = true;
                for (int j = -8; clear && j <= 7; j++)
                for (int i = -8; clear && i <= 7; i++)
                {
                    if (!tiles.IsTileInsideMapBounds(x+i, y+j)) { clear = false; break; }
                    int id = tiles.GetTileId(x+i, y+j);
                    bool edge = i < -5 || i > 4 || j < -5 || j > 4;
                    clear = tiles.GetTileHeight(id) == height && organisms[id] == 0 &&
                        tiles.GetTilePropertyFlag(id) == TilePropertyFlag.IsLand &&
                        (edge || tiles.GetTileType(id) == TileType.OasisGrass) && tiles.IsTileWalkableAndUnoccupied(id);
                }
                if (clear) return (x,y);
            }
            throw new StepFailure("no second farm parcel with a clear perimeter");
        }

        private static IEnumerable<Wait> ArmRaidRetry(Step step)
        {
            raidProbe = new RaidRetryProbe(step.Int(0), step.Int(1));
            raidProbe.Start();
            yield break;
        }

        private static IEnumerable<Wait> CheckRaidRing(Step step)
        {
            yield return new Until("closed wall around second farm", () => raidProbe.Ready || raidProbe.Error != null);
            Runner.Require(raidProbe.Ready && raidProbe.Error == null, raidProbe.Error ?? "ring not ready");
        }

        private static IEnumerable<Wait> ConfirmRaidRetry(Step step)
        {
            Runner.Require(raidProbe != null, "retry observer missing");
            Runner.Require(raidProbe.Error == null, raidProbe.Error ?? "");
            Runner.Require(raidProbe.Result != null, "no verified replacement before the farm hit");
            AcceptLog.Info(raidProbe.Result);
            yield break;
        }

        private sealed class RaidRetryProbe
        {
            private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;
            private readonly (int X, int Y) open;
            private object runtime, retry;
            private IDictionary pending;
            private FieldInfo selected;
            private int openId, sealedId, prior, tribe, orderedGroup, orderTick;
            private uint openGlobal, sealedGlobal, tribeGlobal;
            internal volatile string Error, Result;

            internal RaidRetryProbe(int x, int y) { open = (x,y); }

            internal void Start()
            {
                runtime = GameSteps.FindType("BugfixesAndQoL.BugfixesAndQoLRuntime")
                    .GetField("processAiRaidRetargetFixRuntime", Flags).GetValue(null);
                pending = (IDictionary)runtime.GetType().GetField("pendingRaidRetries", Flags).GetValue(runtime);
                selected = runtime.GetType().GetField("selectedCount", Flags);
                // The production handler runs at 500. Inspect the failed search before, and the actual replacement after processing.
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "raid-before", Before, out string why, 499), why);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "raid-after", After, out why, 501), why);
            }

            private void Fail(Exception ex)
            {
                Error = ex.Message;
                AcceptLog.Info("RAID_SETUP_FAILED " + Error);
            }

            private unsafe void Enclose()
            {
                Runner.Require(TryReadRaidFarmAtParcel(open, 1, out openId, out var first), "missing open farm");
                openGlobal = first->r_GlobalId;
                Runner.Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(1, out var player) &&
                    player != null && player->r_TrackedBuildingCount <= 100, "invalid target list");
                bool listed = false;
                int x = 0, y = 0;
                for (int i = 0; i < player->r_TrackedBuildingCount; i++)
                {
                    int id = player->r_BuildingIds[i];
                    if (id == openId) { listed = true; continue; }
                    if (id <= 0 || !TryReadRaidFarm(id, 1, out var farm) || farm->r_AliveState != AliveState.IsAlive) continue;
                    Runner.Require(listed && sealedId == 0, "unexpected farm order");
                    sealedId = id;
                    sealedGlobal = farm->r_GlobalId;
                    x = farm->r_TilePositionXBegin;
                    y = farm->r_TilePositionYBegin;
                }
                Runner.Require(sealedId != 0, "second farm missing from candidate list");
                var buildings = GameBuildingManagerAPI.Instance;
                var tiles = GameTileManagerAPI.Instance;
                var players = GamePlayerManagerAPI.Instance;
                var range = buildings.KeepProximityOverride;
                int saved = range.GetValue();
                try
                {
                    range.SetValue(tiles.GetCurrentMapSize());
                    // Keep the entire parcel and its work area free. Only accept a fully verified
                    // perimeter. A partial inner row cannot substitute for a closed outer one.
                    for (int margin = 3; margin <= 6; margin++)
                    {
                        int lo = -margin, hi = 9 + margin;
                        if (Math.Max(Math.Abs(open.X - (x+5)), Math.Abs(open.Y - (y+5))) < hi + 1) continue;
                        var ring = new List<(int X, int Y)>();
                        for (int j = lo; j <= hi; j++)
                        for (int i = lo; i <= hi; i++)
                            if (i == lo || i == hi || j == lo || j == hi) ring.Add((x+i, y+j));
                        if (!ring.TrueForAll(p => tiles.IsTileInsideMapBounds(p.X, p.Y) &&
                            tiles.GetTileBuildingId(tiles.GetTileId(p.X, p.Y)) == 0)) continue;
                        bool closed = true;
                        foreach (var p in ring)
                        {
                            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
                            for (int n = 0; n < 4 && players.GetGoodAmount(1, stone) < 20; n++)
                                players.TryAddGood(1, stone, 25);
                            buildings.CreateWall(1, p.X, p.Y, p.X, p.Y, eMappers.MAPPER_WALL);
                            if (HostWall(p)) continue;
                            int tile = tiles.GetTileId(p.X,p.Y);
                            AcceptLog.Info($"RAID_WALL_REFUSED tile={p} flags={tiles.GetTilePropertyFlag(tile)} stone={players.GetGoodAmount(1,stone)}");
                            closed = false;
                            break;
                        }
                        if (!closed || !ring.TrueForAll(HostWall)) continue;
                        perimeter = ring;
                        break;
                    }
                    Runner.Require(perimeter != null, "no complete perimeter around second farm");
                }
                finally { range.SetValue(saved); }
                AcceptLog.Info($"RAID_RING closed={sealedId}/{sealedGlobal} anchor={x},{y} walls={perimeter.Count} open={openId}/{openGlobal}");
            }

            private List<(int X, int Y)> perimeter;
            internal volatile bool Ready;

            private bool HostWall((int X, int Y) p)
            {
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(p.X, p.Y);
                return (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                    (tiles.GetWallOwnerLayer()[tile] & 7) == 0;
            }

            // Siege damage can open the test wall before the first knight is recruited.
            // Repair only missing cells, on both simulation peers, before issuing any order.
            private int lastRepair, firstMobileTick;
            private uint mobileGroup;
            private void MaintainWall(int tick)
            {
                if (perimeter.TrueForAll(HostWall)) return;
                var buildings = GameBuildingManagerAPI.Instance;
                var range = buildings.KeepProximityOverride;
                int saved = range.GetValue();
                try
                {
                    range.SetValue(GameTileManagerAPI.Instance.GetCurrentMapSize());
                    foreach (var p in perimeter)
                    {
                        if (HostWall(p)) continue;
                        const eGoods stone = eGoods.STORED_STONE_BLOCKS;
                        var players = GamePlayerManagerAPI.Instance;
                        if (players.GetGoodAmount(1, stone) < 20) players.TryAddGood(1, stone, 25);
                        buildings.CreateWall(1, p.X, p.Y, p.X, p.Y, eMappers.MAPPER_WALL);
                        if (HostWall(p)) AcceptLog.Info($"RAID_WALL_RESTORED tick={tick} tile={p}");
                    }
                }
                finally { range.SetValue(saved); }
                lastRepair = tick;
            }

            private T Read<T>(string name) => (T)retry.GetType().GetField(name, Flags).GetValue(retry);

            // Only prescribe the first, blocked target to an existing AI raid group.
            // Neither the failed search nor any replacement command is synthesized.
            private unsafe void RequestBlockedTarget(int tick)
            {
                var players = GamePlayerManagerAPI.Instance;
                // RAID_RETARGET.md: the production target-player RVA relative to the Extender
                // resource pointer is 0x379D9A4 - 0x379AE2C + 0x5C = 0x2BD4 (not the siege target).
                if (!players.TryGetPlayerResourcesById(3, out var ai) || ai == null || ai->N00004FF3 != 1) return;
                var tribes = GameTribeManagerAPI.Instance;
                if (!tribes.TryGetAITribeStorageRole(3, AITribeStorageRole16.HarassmentCombat0, out ushort group, out uint global) ||
                    group == 0 || !tribes.TryResolveAITribeStorageRole(3, AITribeStorageRole16.HarassmentCombat0, out var current) ||
                    current == null || current->r_GlobalId != global) return;
                var members = new List<int>();
                if (!tribes.GetUnits(group, members) || !members.Exists(id =>
                    UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_UnitChimp == eChimps.CHIMP_TYPE_KNIGHT && unit->r_TribeId == group && unit->r_AIState != 0)) return;
                // A just-recruited knight can be alive while the group is still initializing.
                if (mobileGroup != global)
                {
                    mobileGroup = global;
                    firstMobileTick = tick;
                }
                if (tick - firstMobileTick < 200) return;
                Runner.Require((bool)runtime.GetType().GetField("active", Flags).GetValue(runtime), "production raid handler inactive");
                Runner.Require(TryReadRaidFarm(sealedId, 1, out var blocked) && blocked->r_GlobalId == sealedGlobal &&
                    blocked->r_AliveState == AliveState.IsAlive, "enclosed farm identity changed");
                Runner.Require(perimeter.TrueForAll(HostWall), "broken perimeter at " + perimeter.Find(p => !HostWall(p)));
                Runner.Require(TryReadRaidFarmAtParcel(open, 1, out int live, out var available) &&
                    live == openId && available->r_GlobalId == openGlobal, "open farm missing");
                orderedGroup = group;
                orderTick = tick;
                int Count(string name) => (int)runtime.GetType().GetField(name, Flags).GetValue(runtime);
                int valid = Count("validCount"), negative = Count("negativeCount"), unknown = Count("unknownCount");
                Runner.Require(tribes.AttackBuildingEx(group, sealedId, unchecked((int)sealedGlobal)), "first command refused");
                AcceptLog.Info($"RAID_FIRST tick={tick} group={group}/{global} target={sealedId}/{sealedGlobal} pending={pending.Count} valid={Count("validCount")-valid} negative={Count("negativeCount")-negative} unknown={Count("unknownCount")-unknown}");
            }

            private void Before(int tick)
            {
                if (Error != null || Result != null) return;
                try
                {
                    if (tick == 600) Enclose();
                    if (tick == 650)
                    {
                        Runner.Require(GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(3, 2) &&
                            !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(3, 1), "expected AI allied to client against host");
                        Runner.Require(perimeter != null && perimeter.TrueForAll(HostWall), "incomplete settled wall");
                        Ready = true;
                    }
                    if (!Ready) return;
                    if (tick % 10 == 0 && orderedGroup == 0 && pending.Count == 0)
                    {
                        MaintainWall(tick);
                        if (tick - lastRepair >= 50) RequestBlockedTarget(tick);
                    }
                    if (pending.Count == 0) return;
                    foreach (object item in pending.Values)
                    {
                        retry = item;
                        if (Read<int>("PlayerId") == 3 && Read<int>("TargetPlayerId") == 1 &&
                            Read<int>("OriginalFailedId") == sealedId && Read<uint>("OriginalFailedGlobalId") == sealedGlobal)
                        {
                            if (orderedGroup != 0 && Read<int>("TribeId") != orderedGroup) { retry = null; continue; }
                            Runner.Require(Ready && perimeter.TrueForAll(HostWall), "wall breached before retry");
                            prior = (int)selected.GetValue(runtime);
                            tribe = Read<int>("TribeId");
                            tribeGlobal = Read<uint>("TribeGlobalId");
                            return;
                        }
                        retry = null;
                    }
                }
                catch (Exception ex) { Fail(ex); }
            }

            private unsafe void After(int tick)
            {
                if (retry == null || Error != null || Result != null) return;
                try
                {
                    var attempts = Read<List<string>>("Attempts");
                    AcceptLog.Info($"RAID_TRIAL tick={tick} tribe={tribe}/{tribeGlobal} attempts={string.Join(",", attempts)}");
                    if ((int)selected.GetValue(runtime) <= prior || attempts.Count == 0) return;
                    string last = attempts[attempts.Count-1];
                    if (!last.StartsWith($"{openId}/{openGlobal}/", StringComparison.Ordinal) || !last.Contains(":A{")) return;
                    Runner.Require(TryReadRaidFarmAtParcel(open, 1, out int id, out var farm) &&
                        id == openId && farm->r_GlobalId == openGlobal, "open farm identity changed");
                    var slot = ObserveSteps.FindRaidSlot(3, tribe, out uint global);
                    Runner.Require(slot.HasValue && global == tribeGlobal, "raid group replaced");
                    AcceptLog.Info($"RAID_SOURCE initialOrderTick={orderTick}");
                    Result = $"RAID_REPLACED tick={tick} group={tribe}/{global} slot={(int)slot.Value} blocked={sealedId}/{sealedGlobal} open={openId}/{openGlobal}";
                }
                catch (Exception ex) { Fail(ex); }
                finally { retry = null; }
            }
        }
    }
}
