using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace InGameTestFramework
{
    // Requirement checks TOR-01..03, ASS-01/03, TRP-01/02, GRB-01 and the productive hazard lock of GEF-01
    // (Pathfinding/Anforderungen.md). Every case builds its own fixture on a fresh flat site of the local
    // player's path component, gives the order through the real selection and map click (or, for AI and
    // the Stop button, through the same native/HUD entry Vanilla uses), observes positions on the
    // simulation tick and removes its actors. Controls with a fix switched off run in a separate match
    // (settings only change between matches); they assert only what the code comments name as the
    // Vanilla behaviour and log the rest as an observation.
    internal static partial class PathfindingHoverSteps
    {
        private const int ReqClimbHook = 126, ReqClimbLast = 129;
        private static readonly List<(int X0, int Y0, int X1, int Y1)> reqSites = new List<(int, int, int, int)>();
        private static long reqSitesSession;
        private static int reqHostile, reqAlly;
        private static int reqMarchSpreadOn = -1;
        private static ReqSavedClimb reqSavedClimb;

        private sealed class ReqSavedClimb
        {
            internal int Id;
            internal uint Global;
            internal (int X, int Y) Destination;
            internal int StateAtSave;
            internal string Path;
        }

        private static void RegisterGateAssassinTroopSteps()
        {
            Runner.Register("PathfindingReq.World", ReqWorld);
            Runner.Register("PathfindingReq.ExpectSettings", ReqExpectSettings);
            Runner.Register("PathfindingReq.GatePassage", ReqGatePassage);
            Runner.Register("PathfindingReq.GateClosing", ReqGateClosing);
            Runner.Register("PathfindingReq.Drawbridge", ReqDrawbridge);
            Runner.Register("PathfindingReq.AssassinGroup", ReqAssassinGroup);
            Runner.Register("PathfindingReq.AssassinInterrupt", ReqAssassinInterrupt);
            Runner.Register("PathfindingReq.ReloadClimb", ReqReloadClimb);
            Runner.Register("PathfindingReq.AssassinVerifyReloaded", ReqAssassinVerifyReloaded);
            Runner.Register("PathfindingReq.MixedMarch", ReqMixedMarch);
            Runner.Register("PathfindingReq.MountedStockpile", ReqMountedStockpile);
            Runner.Register("PathfindingReq.MoatWork", ReqMoatWork);
            Runner.Register("PathfindingReq.HazardLock", ReqHazardLock);
        }

        // ---------------------------------------------------------------- world and settings

        // Local player, one allied and one hostile AI (teams set here and verified), keeps logged.
        private static IEnumerable<Wait> ReqWorld(Step step)
        {
            RequireCursorLayout();
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                owner = WorldActions.Local();
                int[] others = players.GetAlivePlayerIds().Where(id => id != owner && players.GetPlayerKeepId(id) > 0)
                    .OrderBy(id => id).ToArray();
                Runner.Require(others.Length >= 2, "the requirement world needs an allied and a hostile AI with keeps");
                reqAlly = others[0];
                reqHostile = others[1];
                players.SetPlayerTeam(owner, 1);
                players.SetPlayerTeam(reqAlly, 1);
                players.SetPlayerTeam(reqHostile, 2);
                Runner.Require(players.IsPlayerAlliedTo(owner, reqAlly) && !players.IsPlayerAlliedTo(owner, reqHostile) &&
                    !players.IsPlayerAlliedTo(reqAlly, reqHostile), "the fixture teams were not applied");
                enemy = reqHostile;
                reqSites.Clear();
                reqSitesSession = Interlocked.Read(ref FrameworkPlugin.StartedSession);
                AcceptLog.Info($"PATHFINDING_REQ_WORLD local={owner}@{Keep(owner)} ally={reqAlly}@{Keep(reqAlly)} " +
                    $"hostile={reqHostile}@{Keep(reqHostile)} map={GameTileManagerAPI.Instance.GetCurrentMapSize()}");
            }
            yield break;

            string Keep(int player)
            {
                var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(player);
                return $"({keep.X},{keep.Y})";
            }
        }

        // args: Name=true|false ... Effective (host-synchronized) Pathfinding values of this match.
        private static IEnumerable<Wait> ReqExpectSettings(Step step)
        {
            var seen = new List<string>();
            foreach (string pair in step.Args)
            {
                string[] parts = pair.Split('=');
                Runner.Require(parts.Length == 2, "expected Name=value, got " + pair);
                bool value = ReqSetting(parts[0]);
                seen.Add(parts[0] + "=" + value);
                Runner.Require(value == bool.Parse(parts[1]), $"effective {parts[0]}={value}, expected {parts[1]}");
            }
            AcceptLog.Info("PATHFINDING_REQ_SETTINGS " + string.Join(" ", seen));
            yield break;
        }

        private static bool ReqSetting(string name)
        {
            object model = GameSteps.ResolveStatic("Pathfinding.PathfindingPlugin::processRoot.Settings");
            object value = model.GetType().GetProperty(name)?.GetValue(model, null);
            Runner.Require(value is bool, "Pathfinding setting " + name + " is missing");
            return (bool)value;
        }

        // ---------------------------------------------------------------- shared fixture helpers

        // A flat, free land square (half-size plus margin) in the local Lord's path component, away from
        // every keep and from earlier fixtures of this match. Caller holds the engine lock.
        private static (int X, int Y) ReqSite(int half, Func<(int X, int Y), string> reject = null, int player = 0)
        {
            var rejected = new List<string>();
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            if (reqSitesSession != session) { reqSites.Clear(); reqSitesSession = session; }
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            if (player == 0) player = owner;
            var keep = players.GetPlayerKeepPosition(player);
            int home = RegressionRegion(PathfindingShiftOrders.Tile(players.GetLordUnitId(player)));
            Runner.Require(home > 0, "the local Lord has no path component");
            var keeps = players.GetAlivePlayerIds().Where(id => players.GetPlayerKeepId(id) > 0)
                .Select(id => players.GetPlayerKeepPosition(id)).Select(k => (X: k.X, Y: k.Y)).ToArray();
            int margin = half + 2;
            // Series 23: a 160-tile window around the own keep ran out after eleven gate fixtures on
            // 4spielerkarte.map. The search now covers the whole tile grid, nearest candidates first.
            for (int distance = half + 16; distance <= 800; distance += 3)
            for (int along = -distance; along <= distance; along += 3)
            foreach (var c in new[] { (X: keep.X + along, Y: keep.Y - distance), (X: keep.X + along, Y: keep.Y + distance),
                (X: keep.X - distance, Y: keep.Y + along), (X: keep.X + distance, Y: keep.Y + along) })
            {
                if (c.X - margin < 0 || c.Y - margin < 0 || c.X + margin >= 800 || c.Y + margin >= 800) continue;
                if (keeps.Any(k => Math.Max(Math.Abs(k.X - c.X), Math.Abs(k.Y - c.Y)) < margin + 14)) continue;
                if (reqSites.Any(s => c.X + margin >= s.X0 && c.X - margin <= s.X1 && c.Y + margin >= s.Y0 && c.Y - margin <= s.Y1)) continue;
                if (!tiles.IsTileInsideMapBounds(c.X - margin, c.Y - margin) || !tiles.IsTileInsideMapBounds(c.X + margin, c.Y + margin) ||
                    !tiles.IsTileInsideMapBounds(c.X - margin, c.Y + margin) || !tiles.IsTileInsideMapBounds(c.X + margin, c.Y - margin)) continue;
                if (!IsFreeGround(c.X, c.Y) || RegressionRegion(c) != home) continue;
                int height = tiles.GetTileHeight(tiles.GetTileId(c.X, c.Y));
                bool flat = true;
                for (int y = c.Y - margin; y <= c.Y + margin && flat; y++)
                for (int x = c.X - margin; x <= c.X + margin && flat; x++)
                {
                    int tile = tiles.GetTileId(x, y);
                    flat = IsFreeGround(x, y) && tiles.GetTileVegetationId(tile) == 0 && tiles.GetTileUnitId(tile) == 0 &&
                        tiles.GetTileHeight(tile) == height && tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.IsLand;
                }
                if (!flat) continue;
                string reason = reject?.Invoke(c);
                if (reason != null) { if (rejected.Count < 12) rejected.Add($"({c.X},{c.Y}):{reason}"); continue; }
                reqSites.Add((c.X - margin - 2, c.Y - margin - 2, c.X + margin + 2, c.Y + margin + 2));
                AcceptLog.Info($"PATHFINDING_REQ_SITE center=({c.X},{c.Y}) half={half} component={home} height={height}" +
                    (rejected.Count > 0 ? $" rejected=[{string.Join(" ", rejected)}]" : ""));
                return c;
            }
            throw new StepFailure($"no free flat site of half-size {half} in the local component ({reqSites.Count} fixtures placed)" +
                (rejected.Count > 0 ? $" rejected=[{string.Join(" ", rejected)}]" : ""));
        }

        private static (int Id, uint Global) ReqSpawn(int player, (int X, int Y) tile, eChimps type)
        {
            lock (WorldActions.Engine())
            {
                int id = SpawnRegressionActor(player, tile, type);
                return (id, ReadRegressionActorIdentity(id));
            }
        }

        // Puts the live actors in one new native tribe of their owner (AI orders, hold stance of defenders).
        private static int ReqTribe(int player, IEnumerable<int> actors, bool hold)
        {
            lock (WorldActions.Engine())
            {
                var tribes = GameTribeManagerAPI.Instance;
                int tribe = checked((int)tribes.Create(player));
                Runner.Require(tribe > 0, "no native tribe for the fixture actors");
                foreach (int actor in actors)
                    Runner.Require(tribes.AssignUnit(tribe, actor) && RegressionTribe(actor) == tribe, $"actor {actor} did not join tribe {tribe}");
                if (hold) Runner.Require(tribes.SetStance(tribe, TribeStance.Hold), "the fixture defenders must hold their tiles");
                return tribe;
            }
        }

        private static void ReqWalls(int wallOwner, IEnumerable<(int X, int Y)> cells)
        {
            var list = cells.Distinct().ToList();
            var players = GamePlayerManagerAPI.Instance;
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            int stock = players.GetGoodAmount(wallOwner, stone);
            // Small portions: a large single addition was refused in earlier runs.
            for (int added = 0; players.GetGoodAmount(wallOwner, stone) < list.Count + 5 && added < 40; added++)
                players.TryAddGood(wallOwner, stone, 25);
            WithLadderBarrierBuildRange(() =>
            {
                foreach (var cell in list) GameBuildingManagerAPI.Instance.CreateWall(wallOwner, cell.X, cell.Y, cell.X, cell.Y, eMappers.MAPPER_WALL);
            });
            var tiles = GameTileManagerAPI.Instance;
            var owners = tiles.GetWallOwnerLayer();
            var missing = new List<string>();
            foreach (var cell in list)
            {
                int id = tiles.GetTileId(cell.X, cell.Y);
                if ((tiles.GetTilePropertyFlag(id) & TilePropertyFlag.IsWall) == 0 || (owners[id] & 7) + 1 != wallOwner)
                    missing.Add($"({cell.X},{cell.Y})");
            }
            Runner.Require(missing.Count == 0, $"{missing.Count}/{list.Count} fixture wall cells of player {wallOwner} are missing " +
                $"(stone {stock}->{players.GetGoodAmount(wallOwner, stone)}): {string.Join(",", Enumerable.Take(missing, 10))}");
        }

        private static IEnumerable<Wait> ReqRefreshTopology()
        {
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("fixture buildings published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine()) Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
            tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("portal records follow the rebuilt components", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 3);
        }

        private static IEnumerable<Wait> ReqWaitTicks(string what, int ticks, Func<bool> done = null)
        {
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until(what, () =>
            {
                if (done != null) lock (WorldActions.Engine()) if (done()) return true;
                return Volatile.Read(ref FrameworkPlugin.Ticks) >= start + ticks;
            });
        }

        private static int Chebyshev((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        private static bool ReqAcceptedMoveCursor((int File, int Image, int Command, int Detail) value) =>
            value.File == 0x6B && value.Detail == 0;

        private static bool ReqBlockedCursor((int File, int Image, int Command, int Detail) value) =>
            value.File == 0xAC && value.Image == 0x41 && value.Command == 0x11;

        private static IEnumerable<Wait> ReqClickMove(int[] actors, (int X, int Y) target, Action<(int File, int Image, int Command, int Detail)> cursor)
        {
            foreach (Wait wait in SelectRegressionActors(actors)) yield return wait;
            foreach (Wait wait in RegressionClick(target, () => true, cursor)) yield return wait;
        }

        // Positions, standing buildings, climb states and first arrival per actor, read on the simulation tick.
        private sealed class ReqWatch : IDisposable
        {
            internal readonly int[] Ids;
            internal readonly uint[] Globals;
            internal readonly bool[] OnBuilding, Climbed, Lost;
            internal readonly int[] Arrival;
            internal readonly (int X, int Y)[] Last;
            internal readonly List<(int X, int Y)>[] Trail;
            private readonly int building;
            private readonly Func<int, (int X, int Y), bool> arrived;
            private readonly Action<int> observe;
            private readonly bool[] seen;

            internal ReqWatch(int[] ids, uint[] globals, int building, Func<int, (int X, int Y), bool> arrived)
            {
                Ids = ids; Globals = globals; this.building = building; this.arrived = arrived;
                OnBuilding = new bool[ids.Length]; Climbed = new bool[ids.Length]; Lost = new bool[ids.Length];
                Arrival = new int[ids.Length]; Last = new (int, int)[ids.Length];
                // Sized for the 400-tile cap so the tick observer never grows a list (no allocation per tick).
                Trail = ids.Select(_ => new List<(int X, int Y)>(400)).ToArray();
                seen = new bool[ids.Length];
                observe = Observe;
                GameTimeManagerAPI.Instance.OnTick += observe;
            }

            private unsafe void Observe(int tick)
            {
                lock (this)
                    for (int i = 0; i < Ids.Length; i++)
                    {
                        if (!UnitAccess.TryGetById(Ids[i], out GameUnit* unit, out _) || unit == null) { Lost[i] |= seen[i]; continue; }
                        // Series 23: a fresh spawn is still NeedsInit for its first ticks; that is not a loss.
                        if (!UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != Globals[i]) { Lost[i] |= seen[i]; continue; }
                        seen[i] = true;
                        var position = ((int)unit->r_CurrentTilePositionX, (int)unit->r_CurrentTilePositionY);
                        if (Last[i] != position && Trail[i].Count < 400) Trail[i].Add(position);
                        Last[i] = position;
                        if (building != 0 && BuildingIdAtRegressionTile(position) == building) OnBuilding[i] = true;
                        if (unit->r_AIState >= ReqClimbHook && unit->r_AIState <= ReqClimbLast) Climbed[i] = true;
                        if (Arrival[i] == 0 && arrived != null && arrived(i, position)) Arrival[i] = Volatile.Read(ref FrameworkPlugin.Ticks);
                    }
            }

            internal bool AllArrived(Func<int, bool> which = null)
            {
                lock (this)
                    for (int i = 0; i < Ids.Length; i++)
                        if ((which == null || which(i)) && (Arrival[i] == 0 || Lost[i])) return false;
                return true;
            }

            // Copies under the lock and formats outside it: the simulation tick waits on this lock.
            internal string Describe()
            {
                var last = new (int X, int Y)[Ids.Length];
                var flags = new (bool OnBuilding, bool Climbed, bool Lost, int Arrival)[Ids.Length];
                var trails = new (int X, int Y)[Ids.Length][];
                lock (this)
                    for (int i = 0; i < Ids.Length; i++)
                    {
                        last[i] = Last[i];
                        flags[i] = (OnBuilding[i], Climbed[i], Lost[i], Arrival[i]);
                        trails[i] = Trail[i].GetRange(0, Math.Min(60, Trail[i].Count)).ToArray();
                    }
                return string.Join(" | ", Enumerable.Range(0, Ids.Length).Select(i =>
                    $"{Ids[i]}/{Globals[i]} last={last[i]} onBuilding={flags[i].OnBuilding} climbed={flags[i].Climbed} arrival={flags[i].Arrival} " +
                    $"lost={flags[i].Lost} trail=[{string.Join(" ", trails[i])}]"));
            }

            public void Dispose() => GameTimeManagerAPI.Instance.OnTick -= observe;
        }

        // ---------------------------------------------------------------- gates (TOR-01..03)

        private sealed class ReqGate
        {
            internal readonly LadderBarrierFixture Fixture = new LadderBarrierFixture { Kind = "gate" };
            internal int Owner, Size, EntryDepth;
            internal (int X, int Y) Center, Dir, Outside, Inside;
            internal (int X, int Y) P(int depth, int side) =>
                (Center.X + Dir.X * depth - Dir.Y * side, Center.Y + Dir.Y * depth + Dir.X * side);
        }

        // Small stone gatehouse of gateOwner inside a wall enclosure (Pathfinding's ladder barrier fixture);
        // bypass leaves a dry opening on the far side. Outside lies three tiles in front of the outer entry.
        private static IEnumerable<Wait> ReqBuildGate(ReqGate gate, int gateOwner, bool bypass)
        {
            gate.Owner = gateOwner;
            lock (WorldActions.Engine())
            {
                var site = ReqSite(12);
                gate.Fixture.Approach = (site.X - 16, site.Y);
                WithLadderBarrierBuildRange(() => PlaceLadderBarrierGate(gate.Fixture, site, gateOwner));
            }
            yield return new Until("fixture gatehouse endpoints initialized", () => LadderBarrierGateGeometryReady(gate.Fixture));
            lock (WorldActions.Engine())
            {
                var stone = eGoods.STORED_STONE_BLOCKS;
                for (int added = 0; GamePlayerManagerAPI.Instance.GetGoodAmount(gateOwner, stone) < 60 && added < 10; added++)
                    GamePlayerManagerAPI.Instance.TryAddGood(gateOwner, stone, 25);
                WithLadderBarrierBuildRange(() => BuildLadderBarrierGateEnclosure(gate.Fixture, gateOwner, bypass));
                ReadReqGateGeometry(gate);
            }
            foreach (Wait wait in ReqRefreshTopology()) yield return wait;
            lock (WorldActions.Engine())
            {
                int outside = RegressionRegion(gate.Outside), inside = RegressionRegion(gate.Inside);
                Runner.Require(IsFreeGround(gate.Outside.X, gate.Outside.Y) && IsFreeGround(gate.Inside.X, gate.Inside.Y) &&
                    outside > 0 && inside > 0 && (bypass ? outside == inside : outside != inside),
                    $"gate fixture components outside={outside} inside={inside} bypass={bypass} do not match the layout");
                AcceptLog.Info($"PATHFINDING_GATES_FIXTURE gate={gate.Fixture.Gate}/{gate.Fixture.GateGlobal} owner={gateOwner} " +
                    $"bypass={bypass} center={gate.Center} dir={gate.Dir} size={gate.Size} outside={gate.Outside}/{outside} inside={gate.Inside}/{inside}");
            }
        }

        private static unsafe void ReadReqGateGeometry(ReqGate gate)
        {
            PathConnectionRecord* record = null;
            GameBuilding* building = null;
            Runner.Require(GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(gate.Fixture.Gate, out record) &&
                record != null && BuildingAccess.TryGetById(gate.Fixture.Gate, out building, out _) && building != null,
                "gate fixture record missing");
            // Series 23: an own side choice (Chebyshev) differed from the enclosure's (Manhattan) on a tie and put
            // "outside" inside the enclosure. The orientation now comes from the enclosure itself: its depth
            // direction points inward and Start lies six tiles deep on the centre line.
            gate.Dir = gate.Fixture.GateDepthDirection;
            Runner.Require(Math.Abs(gate.Dir.X) + Math.Abs(gate.Dir.Y) == 1, "the gate enclosure published no depth direction");
            gate.Center = (gate.Fixture.Start.X - 6 * gate.Dir.X, gate.Fixture.Start.Y - 6 * gate.Dir.Y);
            gate.Size = (int)building->r_OccupyTileGridSize;
            gate.EntryDepth = (gate.Size + 1) / 2;
            var outerEntry = gate.P(-gate.EntryDepth, 0);
            var entries = new[] { ((int)record->r_EntryTilePositionX, (int)record->r_EntryTilePositionY),
                ((int)record->r_ExitTilePositionX, (int)record->r_ExitTilePositionY) };
            Runner.Require(entries.Any(e => e.Item1 == outerEntry.X && e.Item2 == outerEntry.Y),
                $"outer entry {outerEntry} is not a portal endpoint {entries[0]}/{entries[1]}");
            gate.Outside = gate.P(-(gate.EntryDepth + 3), 0);
            gate.Inside = gate.Fixture.Start;
        }

        private static unsafe bool ReqGateClosed(ReqGate gate) =>
            BuildingAccess.TryGetById(gate.Fixture.Gate, out GameBuilding* building, out _) && building != null &&
            building->r_GlobalId == gate.Fixture.GateGlobal && building->r_GateState == 2;

        // Series 25: Pathfinding answered "close" twelve times and the gate counted as open throughout.
        // The former test combined r_GateState with r_GateState2; AssassinKeepTest's checked closed state is
        // r_GateState == 2 alone. Both bytes and the reopen timer are now logged with every closing result.
        private static unsafe string ReqGateStateText(ReqGate gate) =>
            BuildingAccess.TryGetById(gate.Fixture.Gate, out GameBuilding* building, out _) && building != null &&
            building->r_GlobalId == gate.Fixture.GateGlobal
                ? $"state={building->r_GateState} state2={building->r_GateState2} noCloseTicks={building->r_GateDoNotCloseForTicks} " +
                    $"capturer={building->r_CapturedByPlayerId}"
                : "gate missing";

        // GATE_BRIDGE_AUTOMATION.md names close delays of 100 and 1200 ticks; the window covers the longer one,
        // for the "stays open" result as well (Series 25 used 600 ticks).
        private const int ReqClosingWindow = 1500;

        private static string ReqStates(List<string> states)
        {
            lock (states) return string.Join(" | ", states);
        }

        private static unsafe bool ReqGateOpen(ReqGate gate) =>
            BuildingAccess.TryGetById(gate.Fixture.Gate, out GameBuilding* building, out _) && building != null &&
            building->r_GlobalId == gate.Fixture.GateGlobal && building->r_AliveState == AliveState.IsAlive &&
            building->r_GateState != 2 &&
            GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(gate.Fixture.Gate, out PathConnectionRecord* portal) &&
            portal != null && portal->r_SubjectGlobalId == gate.Fixture.GateGlobal && portal->r_IsEnabledOrOpen != 0;

        private static unsafe int ReqGateCapturer(ReqGate gate) =>
            BuildingAccess.TryGetById(gate.Fixture.Gate, out GameBuilding* building, out _) && building != null &&
            building->r_GlobalId == gate.Fixture.GateGlobal ? building->r_CapturedByPlayerId : -1;

        // Passage permission is the subject of TOR-01; automatic closing is TOR-03 and kept out here.
        private static IDisposable KeepReqGateOpen(ReqGate gate) =>
            BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(args =>
            {
                if (args.BuildingId == gate.Fixture.Gate) args.ShouldClose = false;
            });

        // Native capture: own soldiers on the gatehouse surface and no defender (GATEHOUSE_LIVING_CAPTURE.md).
        private static IEnumerable<Wait> ReqCaptureGate(ReqGate gate)
        {
            var squad = new List<(int Id, uint Global)>();
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                for (int dy = -3; dy <= 3 && squad.Count < 3; dy++)
                for (int dx = -3; dx <= 3 && squad.Count < 3; dx++)
                {
                    var tile = (gate.Center.X + dx, gate.Center.Y + dy);
                    int id = tiles.GetTileId(tile.Item1, tile.Item2);
                    if (BuildingIdAtRegressionTile(tile) != gate.Fixture.Gate || UnitIdAtRegressionTile(tile) != 0 ||
                        (tiles.GetTilePropertyFlag(id) & (TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated)) == 0) continue;
                    int unit = SpawnRegressionActor(owner, tile, eChimps.CHIMP_TYPE_MACEMAN, onBuilding: gate.Fixture.Gate);
                    squad.Add((unit, ReadRegressionActorIdentity(unit)));
                }
            }
            Runner.Require(squad.Count > 0, "no free gatehouse surface tile for the capture squad");
            // Vanilla soldiers belong to a tribe; a tribe-less capturer reads tribe 0 in Fixes' capture handler.
            yield return new Until("capture squad alive", () => { lock (WorldActions.Engine()) return squad.All(a => IsRegressionActorAlive(a.Id, a.Global)); });
            ReqTribe(owner, squad.Select(a => a.Id), hold: true);
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            try
            {
                yield return new Until("native gatehouse capture by the local player", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        if (ReqGateCapturer(gate) == owner) return true;
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 900,
                            $"capture precondition: gate {gate.Fixture.Gate} not captured after 900 ticks " +
                            $"(capturer={ReqGateCapturer(gate)} squad={string.Join(" | ", squad.Select(a => DescribeRegressionActor(a.Id)))})");
                        return false;
                    }
                });
                // The Extender raises the capture Post event 100 ms game time (4 ticks) after the capture and passes
                // the capturer's unit ID unchecked (BulkBuildingDetours AddDelayedAction(100)). Removing the squad
                // earlier left a cleared slot with tribe 0, and Fixes' OnBuildingCapture then logged an Extender
                // error for TryGetTribeById(0) (runs 025-027). Keep the squad until the Post event has passed.
                foreach (Wait wait in ReqWaitTicks("capture Post event delivered to the live squad", 5)) yield return wait;
            }
            finally { ReleaseRegressionActors(squad.ToArray()); }
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
            lock (WorldActions.Engine())
                Runner.Require(ReqGateCapturer(gate) == owner, "the capture did not persist after the squad was removed");
            AcceptLog.Info($"PATHFINDING_GATES_CAPTURED gate={gate.Fixture.Gate}/{gate.Fixture.GateGlobal} owner={gate.Owner} capturer={owner} " +
                $"ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - start}");
        }

        // TOR-01. args: own|ally|enemy|captured, sealed|detour, in|out.
        // own/ally/captured: the actor passes the open gate (stands on its footprint) and arrives on the other side.
        // enemy with EnableEnemyGatePathfindingFix: never on the gate footprint; arrives over the detour or not at all.
        // enemy without the fix (control): observation only, the Vanilla route choice is documented as open
        // (HunterGateAcceptance.md, ENEMY_GATE_VANILLA_EVIDENCE.md).
        private static IEnumerable<Wait> ReqGatePassage(Step step)
        {
            string relation = step.Arg(0), layout = step.Arg(1, "sealed"), direction = step.Arg(2, "in");
            Runner.Require(new[] { "own", "ally", "enemy", "captured" }.Contains(relation) && (layout == "sealed" || layout == "detour") &&
                (direction == "in" || direction == "out"), "usage: own|ally|enemy|captured sealed|detour in|out");
            Runner.Require(reqHostile > 0 && reqAlly > 0, "run PathfindingReq.World first");
            bool fix = ReqSetting("EnableEnemyGatePathfindingFix");
            int gateOwner = relation == "own" ? owner : relation == "ally" ? reqAlly : reqHostile;
            var gate = new ReqGate();
            foreach (Wait wait in ReqBuildGate(gate, gateOwner, layout == "detour")) yield return wait;
            using (KeepReqGateOpen(gate))
            {
                if (relation == "captured")
                    foreach (Wait wait in ReqCaptureGate(gate)) yield return wait;
                yield return new Until("fixture gate open", () => { lock (WorldActions.Engine()) return ReqGateOpen(gate); });
                var start = direction == "in" ? gate.Outside : gate.Inside;
                var target = direction == "in" ? gate.Inside : gate.Outside;
                Runner.Require(Chebyshev(start, target) >= 6, $"test precondition: start {start} and target {target} coincide");
                var actor = ReqSpawn(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
                int startRegion;
                lock (WorldActions.Engine()) startRegion = RegressionRegion(start);
                (int File, int Image, int Command, int Detail) cursor = default;
                bool control = relation == "enemy" && !fix;
                bool expectArrival = relation != "enemy" || layout == "detour";
                using (var watch = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, gate.Fixture.Gate, (i, p) => Chebyshev(p, target) <= 1))
                {
                    foreach (Wait wait in ReqClickMove(new[] { actor.Id }, target, value => cursor = value)) yield return wait;
                    int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                    foreach (Wait wait in ReqWaitTicks("gate passage outcome", control || !expectArrival ? 600 : 1200,
                        () => watch.AllArrived())) yield return wait;
                    if (!control && !expectArrival)
                        foreach (Wait wait in ReqWaitTicks("blocked actor stays out", 150)) yield return wait;
                    bool onGate, arrived;
                    (int X, int Y) last;
                    lock (watch) { onGate = watch.OnBuilding[0]; arrived = watch.Arrival[0] > 0; last = watch.Last[0]; }
                    lock (watch) Runner.Require(!watch.Lost[0], "the fixture actor was lost: " + watch.Describe());
                    int lastRegion;
                    lock (WorldActions.Engine()) lastRegion = RegressionRegion(last);
                    string detail = $"relation={relation} layout={layout} direction={direction} fix={fix} gateOwner={gateOwner} " +
                        $"cursor={cursor} onGate={onGate} arrived={arrived} ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - clicked} " +
                        $"lastRegion={lastRegion} startRegion={startRegion} watch={watch.Describe()}";
                    AcceptLog.Info((control ? "PATHFINDING_GATES_PASSAGE_CONTROL " : "PATHFINDING_GATES_PASSAGE ") + detail);
                    lock (WorldActions.Engine()) Runner.Require(ReqGateOpen(gate), "the fixture gate did not stay open: " + detail);
                    if (!control)
                    {
                        if (relation != "enemy")
                            Runner.Require(onGate && arrived, "the actor must pass the permitted gate and arrive: " + detail);
                        else if (layout == "detour")
                            Runner.Require(arrived && !onGate, "the actor must take the dry detour around the hostile gate: " + detail);
                        else
                            Runner.Require(!onGate && !arrived && lastRegion == startRegion,
                                "the hostile gate must not be used as a passage: " + detail);
                    }
                }
                ReleaseRegressionActors(actor);
            }
        }

        // TOR-03. args: entrance|detour|isolated, close|open.
        // A hostile soldier near the own gate: at the outer entrance, in a walled pocket with a dry opening, or
        // in a closed pocket. With RequireReachableEnemyForAutomaticGateClosing only a soldier that can reach an
        // entrance closes the gate; "open" also requires repeated native gate queries for that soldier, so the
        // candidate demonstrably stood within Vanilla's closing range.
        private static IEnumerable<Wait> ReqGateClosing(Step step)
        {
            string placement = step.Arg(0), expect = step.Arg(1);
            Runner.Require((placement == "entrance" || placement == "detour" || placement == "isolated") && (expect == "close" || expect == "open"),
                "usage: entrance|detour|isolated close|open");
            bool rule = ReqSetting("RequireReachableEnemyForAutomaticGateClosing");
            var gate = new ReqGate();
            foreach (Wait wait in ReqBuildGate(gate, owner, bypass: false)) yield return wait;
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("own fixture gate open without enemies", () =>
            {
                lock (WorldActions.Engine())
                {
                    if (ReqGateOpen(gate)) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 300, "the own fixture gate never opened");
                    return false;
                }
            });
            (int X, int Y) post;
            lock (WorldActions.Engine())
            {
                if (placement == "entrance") post = gate.Outside;
                else
                {
                    // 3x3 pocket beside the outer entry; the detour variant leaves the far wall cell open.
                    post = gate.P(-(gate.EntryDepth + 2), -5);
                    var open = gate.P(-(gate.EntryDepth + 2), -7);
                    var walls = new List<(int X, int Y)>();
                    for (int depth = -2; depth <= 2; depth++)
                    for (int side = -2; side <= 2; side++)
                        if (Math.Abs(depth) == 2 || Math.Abs(side) == 2)
                        {
                            var cell = gate.P(-(gate.EntryDepth + 2) + depth, -5 + side);
                            if (placement == "detour" && cell == open) continue;
                            walls.Add(cell);
                        }
                    ReqWalls(owner, walls);
                }
            }
            if (placement != "entrance") foreach (Wait wait in ReqRefreshTopology()) yield return wait;
            int postRegion, outsideRegion;
            lock (WorldActions.Engine())
            {
                postRegion = RegressionRegion(post);
                outsideRegion = RegressionRegion(gate.Outside);
                Runner.Require(IsFreeGround(post.X, post.Y), $"enemy post {post} is not free ground");
                Runner.Require(placement == "isolated" ? postRegion != outsideRegion : postRegion == outsideRegion && postRegion > 0,
                    $"enemy post component {postRegion} vs outer entry component {outsideRegion} does not match {placement}");
            }
            var foe = ReqSpawn(reqHostile, post, eChimps.CHIMP_TYPE_SPEARMAN);
            yield return new Until("hostile soldier alive", () => { lock (WorldActions.Engine()) return IsRegressionActorAlive(foe.Id, foe.Global); });
            ReqTribe(reqHostile, new[] { foe.Id }, hold: true);
            int queries = 0, closedTick = 0;
            bool lastShouldClose = false;
            var states = new List<string>();
            Action<int> watchGate = _ =>
            {
                string text = ReqGateStateText(gate);
                lock (states) if (states.Count == 0 || states[states.Count - 1] != text && states.Count < 40) states.Add(text);
                if (Volatile.Read(ref closedTick) == 0 && ReqGateClosed(gate)) Volatile.Write(ref closedTick, Volatile.Read(ref FrameworkPlugin.Ticks));
            };
            int armed = Volatile.Read(ref FrameworkPlugin.Ticks);
            GameTimeManagerAPI.Instance.OnTick += watchGate;
            try
            {
                using (BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(args =>
                {
                    if (args.BuildingId != gate.Fixture.Gate || args.UnitId != foe.Id) return;
                    Interlocked.Increment(ref queries);
                    lastShouldClose = args.ShouldClose == true;
                }))
                {
                    if (expect == "close")
                        yield return new Until("own gate closes for the reachable/control enemy", () =>
                        {
                            if (Volatile.Read(ref closedTick) != 0) return true;
                            Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < armed + ReqClosingWindow,
                                $"gate stayed open for {ReqClosingWindow} ticks: placement={placement} rule={rule} queries={Volatile.Read(ref queries)} " +
                                $"lastShouldClose={lastShouldClose} states=[{ReqStates(states)}]");
                            return false;
                        });
                    else
                        foreach (Wait wait in ReqWaitTicks("isolated enemy observation window", ReqClosingWindow)) yield return wait;
                }
            }
            finally { GameTimeManagerAPI.Instance.OnTick -= watchGate; }
            string detail = $"placement={placement} expect={expect} rule={rule} gate={gate.Fixture.Gate}/{gate.Fixture.GateGlobal} " +
                $"foe={foe.Id}/{foe.Global}@{post} postRegion={postRegion} outsideRegion={outsideRegion} queries={queries} " +
                $"lastShouldClose={lastShouldClose} closedAfter={(closedTick == 0 ? -1 : closedTick - armed)} states=[{ReqStates(states)}]";
            AcceptLog.Info("PATHFINDING_GATES_CLOSING " + detail);
            if (expect == "open")
            {
                Runner.Require(queries >= 3, "test precondition: no repeated native gate query for the isolated enemy (outside closing range?): " + detail);
                Runner.Require(closedTick == 0, "the gate closed for an enemy that cannot reach any entrance: " + detail);
            }
            ReleaseRegressionActors(foe);
        }

        // TOR-02. args: enemy-deck | own-through | own-destroyed, [orientation 0|2|4|6, default 0].
        // A drawbridge of the gate owner over a moat in front of the outer entry. EnableEnemyDrawbridgeClosure
        // makes a lowered deck count as raised for players the gate does not admit (DrawbridgeDeckClosure.cs):
        // enemy-deck: with the option the hostile soldier never stands on the deck, without it (control) the
        // lowered deck is ordinary ground and he arrives there. own-through: the owner crosses deck and gate in
        // both directions. own-destroyed: after removing the bridge the moat cuts the enclosure off again.
        private static IEnumerable<Wait> ReqDrawbridge(Step step)
        {
            string mode = step.Arg(0);
            // "auto" (or no argument) tries the native orientations 0, 2, 4, 6 in order; a number pins one.
            string orientationArg = step.Arg(1, "auto");
            int[] orientations = orientationArg == "auto" ? new[] { 0, 2, 4, 6 } : new[] { int.Parse(orientationArg) };
            int orientation = orientations[0];
            Runner.Require(mode == "enemy-deck" || mode == "own-through" || mode == "own-destroyed", "usage: enemy-deck|own-through|own-destroyed [orientation]");
            bool option = ReqSetting("EnableEnemyDrawbridgeClosure") && ReqSetting("EnableEnemyGatePathfindingFix");
            int gateOwner = mode == "enemy-deck" ? reqHostile : owner;
            var gate = new ReqGate();
            foreach (Wait wait in ReqBuildGate(gate, gateOwner, bypass: false)) yield return wait;
            int bridge = 0;
            uint bridgeGlobal = 0;
            (int X, int Y) deck;
            var brushCells = new List<(int X, int Y)>();
            foreach (int depth in new[] { -(gate.EntryDepth + 1), -(gate.EntryDepth + 3) })
            foreach (int side in new[] { -6, -3, 0, 3, 6 })
                brushCells.Add(gate.P(depth, side));
            foreach (Wait wait in ReqPlaceMoat(eMappers.MAPPER_DUGMOAT, gateOwner, brushCells)) yield return wait;
            (int X, int Y) anchor, entry;
            lock (WorldActions.Engine())
            {
                int e = gate.EntryDepth;
                int deckMoat = ReqMoatCells(gate.P(-(e + 2), 0), gateOwner, dug: true).Count;
                Runner.Require(deckMoat >= 9, $"drawbridge precondition: only {deckMoat} dug moat tiles of player {gateOwner} under the deck");
                var corners = new[] { gate.P(-e, -2), gate.P(-(e + 4), 2) };
                anchor = (Math.Min(corners[0].X, corners[1].X), Math.Min(corners[0].Y, corners[1].Y));
                deck = gate.P(-(e + 2), 0);
                entry = gate.P(-e, 0);
            }
            var placed = new ReqBridgeResult();
            foreach (Wait wait in ReqPlaceBridge(placed, gateOwner, anchor, orientations, entry, deck)) yield return wait;
            bridge = placed.Id;
            orientation = placed.Orientation;
            lock (WorldActions.Engine())
            {
                bridgeGlobal = ReqBridgeGlobal(bridge, gateOwner);
                Runner.Require(bridgeGlobal != 0 && BuildingIdAtRegressionTile(entry) == bridge && BuildingIdAtRegressionTile(deck) == bridge,
                    $"drawbridge precondition: bridge {bridge} is not live over the outer entry {entry} and deck {deck} (orientation={orientation})");
            }
            foreach (Wait wait in ReqRefreshTopology()) yield return wait;
            using (KeepReqGateOpen(gate))
            {
                yield return new Until("fixture gate open", () => { lock (WorldActions.Engine()) return ReqGateOpen(gate); });
                var start = gate.P(-(gate.EntryDepth + 9), 0);
                lock (WorldActions.Engine())
                    Runner.Require(IsFreeGround(start.X, start.Y), $"drawbridge approach {start} is not free ground");
                var actor = ReqSpawn(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
                (int File, int Image, int Command, int Detail) cursor = default;
                var target = mode == "enemy-deck" ? deck : gate.Inside;
                using (var watch = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, bridge, (i, p) => Chebyshev(p, target) <= 1))
                {
                    foreach (Wait wait in ReqClickMove(new[] { actor.Id }, target, value => cursor = value)) yield return wait;
                    bool expectDeck = mode != "enemy-deck" || !option;
                    foreach (Wait wait in ReqWaitTicks("drawbridge outcome", expectDeck ? 1200 : 600, () => watch.AllArrived())) yield return wait;
                    bool onDeck, arrived;
                    lock (watch) { onDeck = watch.OnBuilding[0]; arrived = watch.Arrival[0] > 0; }
                    string detail = $"mode={mode} option={option} bridge={bridge}/{bridgeGlobal} orientation={orientation} cursor={cursor} " +
                        $"onDeck={onDeck} arrived={arrived} watch={watch.Describe()}";
                    AcceptLog.Info("PATHFINDING_DRAWBRIDGE_FIRST " + detail);
                    // Control (run 027): Vanilla lets the soldier onto the lowered hostile deck; whether he also reaches
                    // the deck target tile behind the gate entry is not part of TOR-02.
                    if (mode == "enemy-deck")
                        Runner.Require(option ? !onDeck && !arrived : onDeck,
                            (option ? "a lowered hostile deck must not be entered: " : "control: Vanilla lets the soldier onto the lowered deck: ") + detail);
                    else
                        Runner.Require(onDeck && arrived, "the gate owner must cross the own lowered deck and gate: " + detail);
                }
                if (mode == "own-through")
                    using (var back = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, bridge, (i, p) => Chebyshev(p, start) <= 1))
                    {
                        foreach (Wait wait in ReqClickMove(new[] { actor.Id }, start, value => cursor = value)) yield return wait;
                        foreach (Wait wait in ReqWaitTicks("drawbridge return", 1200, () => back.AllArrived())) yield return wait;
                        AcceptLog.Info($"PATHFINDING_DRAWBRIDGE_RETURN cursor={cursor} watch={back.Describe()}");
                        lock (back) Runner.Require(back.OnBuilding[0] && back.Arrival[0] > 0, "the return over the own deck failed: " + back.Describe());
                    }
                if (mode == "own-destroyed")
                {
                    lock (WorldActions.Engine())
                        Runner.Require(GameBuildingManagerAPI.Instance.DeleteBuildingSafe(bridge), "the drawbridge could not be removed");
                    foreach (Wait wait in ReqRefreshTopology()) yield return wait;
                    lock (WorldActions.Engine())
                        Runner.Require(BuildingIdAtRegressionTile(deck) != bridge, "the removed drawbridge still occupies its deck");
                    // Run 027: the actor walked straight over the former deck, so the removal left no moat there.
                    // TOR-02 asks for the moat that cuts the enclosure off; restore it under the deck before the check.
                    int deckMoatAfter;
                    lock (WorldActions.Engine()) deckMoatAfter = ReqMoatCells(deck, gateOwner, dug: true).Count;
                    AcceptLog.Info($"PATHFINDING_DRAWBRIDGE_DECK_MOAT afterRemoval={deckMoatAfter}");
                    if (deckMoatAfter < 9)
                    {
                        foreach (Wait wait in ReqPlaceMoat(eMappers.MAPPER_DUGMOAT, gateOwner, brushCells.Concat(new[] { deck }).ToList())) yield return wait;
                        foreach (Wait wait in ReqRefreshTopology()) yield return wait;
                        lock (WorldActions.Engine()) deckMoatAfter = ReqMoatCells(deck, gateOwner, dug: true).Count;
                        Runner.Require(deckMoatAfter >= 9, $"test precondition: the moat under the removed deck could not be restored ({deckMoatAfter} tiles)");
                    }
                    using (var cut = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => Chebyshev(p, start) <= 1))
                    {
                        foreach (Wait wait in ReqClickMove(new[] { actor.Id }, start, value => cursor = value)) yield return wait;
                        foreach (Wait wait in ReqWaitTicks("no way out after the bridge was destroyed", 600, () => cut.AllArrived())) yield return wait;
                        AcceptLog.Info($"PATHFINDING_DRAWBRIDGE_DESTROYED cursor={cursor} watch={cut.Describe()}");
                        lock (cut) Runner.Require(cut.Arrival[0] == 0, "the actor left the enclosure without the destroyed bridge: " + cut.Describe());
                    }
                }
                ReleaseRegressionActors(actor);
            }
        }

        private sealed class ReqBridgeResult
        {
            internal int Id, Orientation;
        }

        // Series 25: the bridge covered the deck but not the outer entry. Series 26: no bridge was found at all,
        // because the lookup demanded AliveState.IsAlive in the very call that created it (a new building is not
        // yet live). Now: find the drawbridge of the owner on the expected tiles in any allocated state, wait up
        // to 40 ticks until it is live, read its real footprint, shift once by the measured offset, and try the
        // next orientation (0, 2, 4, 6) when nothing appears. Every attempt is logged.
        private static IEnumerable<Wait> ReqPlaceBridge(ReqBridgeResult result, int bridgeOwner, (int X, int Y) anchor,
            int[] orientations, (int X, int Y) entry, (int X, int Y) deck)
        {
            var failures = new List<string>();
            foreach (int orientation in orientations)
            {
                var request = anchor;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    lock (WorldActions.Engine())
                        WithLadderBarrierBuildRange(() => GameBuildingManagerAPI.Instance.CreatePrefab(bridgeOwner, request.X, request.Y,
                            eMappers.MAPPER_DRAWBRIDGE, BuildingScales.GetScale(eMappers.MAPPER_DRAWBRIDGE), orientation, true, true));
                    int id = 0, start = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("drawbridge allocated and live", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            id = ReqFindBridge(bridgeOwner, request, out bool live);
                            return id != 0 && live || Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 40;
                        }
                    });
                    string text;
                    (int X, int Y) begin;
                    bool covers;
                    lock (WorldActions.Engine())
                    {
                        text = ReqDescribeBridge(id, out begin);
                        covers = id != 0 && BuildingIdAtRegressionTile(entry) == id && BuildingIdAtRegressionTile(deck) == id;
                    }
                    AcceptLog.Info($"PATHFINDING_DRAWBRIDGE_PLACED orientation={orientation} attempt={attempt} request={request} {text} " +
                        $"entry={entry}/{BuildingIdAtRegressionTile(entry)} deck={deck}/{BuildingIdAtRegressionTile(deck)} covers={covers}");
                    if (covers && ReqBridgeGlobal(id, bridgeOwner) != 0)
                    {
                        result.Id = id;
                        result.Orientation = orientation;
                        yield break;
                    }
                    failures.Add($"o{orientation}/a{attempt}:{text}");
                    if (id == 0) break; // Nothing allocated with this orientation; try the next one.
                    lock (WorldActions.Engine()) GameBuildingManagerAPI.Instance.DeleteBuildingSafe(id);
                    if (attempt == 0 && begin.X != int.MinValue) request = (request.X + anchor.X - begin.X, request.Y + anchor.Y - begin.Y);
                    int removed = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("misplaced drawbridge removed", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= removed + 5);
                }
            }
            throw new StepFailure("drawbridge precondition: no orientation produced a live bridge over the outer entry and deck: " +
                string.Join(" | ", failures));
        }

        private static unsafe int ReqFindBridge(int bridgeOwner, (int X, int Y) around, out bool live)
        {
            live = false;
            for (int dy = -4; dy <= 8; dy++)
            for (int dx = -4; dx <= 8; dx++)
            {
                int id = BuildingIdAtRegressionTile((around.X + dx, around.Y + dy));
                if (id == 0 || !BuildingAccess.TryGetById(id, out GameBuilding* b, out _) || b == null ||
                    b->r_BuildingType != eStructs.STRUCT_DRAWBRIDGE || b->r_PlayerIdOwner != bridgeOwner || b->r_AliveState == AliveState.None) continue;
                live = b->r_AliveState == AliveState.IsAlive;
                return id;
            }
            return 0;
        }

        private static unsafe string ReqDescribeBridge(int id, out (int X, int Y) begin)
        {
            begin = (int.MinValue, int.MinValue);
            if (id == 0 || !BuildingAccess.TryGetById(id, out GameBuilding* b, out _) || b == null) return "bridge=none";
            begin = (b->r_TilePositionXBegin, b->r_TilePositionYBegin);
            return $"bridge={id}/{b->r_GlobalId} alive={b->r_AliveState} begin={begin} size={b->r_OccupyTileGridSize}";
        }

        // Places moat brushes and keeps the extended build range until the posted chore has run
        // (Series 25: moat brushes far from the own keep were dropped once the range was restored).
        private static IEnumerable<Wait> ReqPlaceMoat(eMappers mapper, int moatOwner, List<(int X, int Y)> brushCells)
        {
            var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
            int previous;
            lock (WorldActions.Engine())
            {
                previous = range.GetValue();
                range.SetValue(GameTileManagerAPI.Instance.GetCurrentMapSize());
            }
            try
            {
                lock (WorldActions.Engine())
                {
                    int brush = (int)mapper;
                    Runner.Require(EngineInterface.StartMapperItem(brush) == brush, mapper + " brush unavailable");
                    try
                    {
                        foreach (var cell in brushCells) EngineInterface.PlaceMapperItem(brush, cell.X, cell.Y, 0, moatOwner, true, false, 1);
                    }
                    finally { EngineInterface.StartMapperItem(0); }
                }
                foreach (Wait wait in ReqRefreshTopology()) yield return wait;
            }
            finally { lock (WorldActions.Engine()) range.SetValue(previous); }
        }

        private static unsafe uint ReqBridgeGlobal(int id, int bridgeOwner) =>
            BuildingAccess.TryGetById(id, out GameBuilding* building, out _) && building != null &&
            building->r_AliveState == AliveState.IsAlive && building->r_BuildingType == eStructs.STRUCT_DRAWBRIDGE &&
            building->r_PlayerIdOwner == bridgeOwner ? building->r_GlobalId : 0;

        // ---------------------------------------------------------------- assassins (ASS-01, ASS-03)

        private sealed class ReqRing
        {
            internal (int X, int Y) Center;
            internal int Half;
            internal int West => Center.X - Half;
            internal bool Inside((int X, int Y) p) => Math.Abs(p.X - Center.X) < Half && Math.Abs(p.Y - Center.Y) < Half;
        }

        // Closed hostile wall square; only climbing leads inside.
        private static IEnumerable<Wait> ReqBuildRing(ReqRing ring, int half = 3)
        {
            lock (WorldActions.Engine())
            {
                ring.Half = half;
                // Run 027 ass01-mixed: the whole north row y=419 of the ring at (307,422) was refused (7/24 cells, stone
                // 76->68) while the other rows stood - the row nearest the local castle. Same Vanilla enemy-proximity
                // validation as for the hostile moat (ReqMoatWork); the ring site keeps that clearance for player 3.
                // Each corner can be farther from the center than a side. Leave the unit
                // clearance around the entire ring before attempting any wall placement.
                int unitClearance = ReqMoatUnitClearance + (int)Math.Ceiling(half * Math.Sqrt(2));
                ring.Center = ReqSite(half + 9, c => ReqForeignNear(c, reqHostile, unitClearance, ReqMoatStructureClearance + half));
                var cells = new List<(int X, int Y)>();
                for (int d = -half; d <= half; d++)
                {
                    cells.Add((ring.Center.X + d, ring.Center.Y - half)); cells.Add((ring.Center.X + d, ring.Center.Y + half));
                    cells.Add((ring.Center.X - half, ring.Center.Y + d)); cells.Add((ring.Center.X + half, ring.Center.Y + d));
                }
                ReqWalls(reqHostile, cells);
            }
            foreach (Wait wait in ReqRefreshTopology()) yield return wait;
            lock (WorldActions.Engine())
            {
                int inside = RegressionRegion(ring.Center), outside = RegressionRegion((ring.West - 5, ring.Center.Y));
                Runner.Require(outside > 0 && inside != outside, $"the hostile ring did not separate inside {inside} from outside {outside}");
                AcceptLog.Info($"PATHFINDING_ASSASSIN_RING center={ring.Center} half={half} owner={reqHostile} inside={inside} outside={outside}");
            }
        }

        private static object ReqAssassinClimbRuntime()
        {
            var plugin = GameSteps.FindType("Pathfinding.PathfindingPlugin") ?? throw new StepFailure("Pathfinding was not loaded");
            object runtime = GameSteps.Read(plugin, null, "runtime", BindingFlags.Static) ?? throw new StepFailure("Pathfinding runtime missing");
            return GameSteps.Read(runtime.GetType(), runtime, "assassinClimbRuntime", BindingFlags.Instance);
        }

        private static bool ReqClimbAllowed(int player)
        {
            object runtime = ReqAssassinClimbRuntime();
            var states = (bool[])GameSteps.Read(runtime.GetType(), runtime, "climbingAllowed", BindingFlags.Instance);
            lock (WorldActions.Engine()) return states[player];
        }

        // The selected Assassins' climb action in APIShared's troop action overlay (real HUD click).
        private static IEnumerable<Wait> ReqSetClimb(int[] assassins, bool allowed)
        {
            if (ReqClimbAllowed(owner) == allowed) yield break;
            object runtime = ReqAssassinClimbRuntime();
            object model = GameSteps.Read(runtime.GetType(), runtime, "buttonViewModel", BindingFlags.Instance);
            foreach (Wait wait in SelectRegressionActors(assassins)) yield return wait;
            Noesis.Button button = null;
            yield return new Until("visible Assassin climb action", () =>
            {
                var overlay = ReqTroopActionOverlay(MainViewModel.Instance.HUDRoot);
                button = overlay == null ? null : ReqFindButton(overlay, model);
                return button != null && button.IsVisible && button.IsEnabled && button.ActualWidth > 0;
            });
            foreach (Wait wait in InputSteps.ClickElement(button, "Assassin climb action")) yield return wait;
            yield return new Until("climb permission " + allowed, () => ReqClimbAllowed(owner) == allowed);
            AcceptLog.Info($"PATHFINDING_ASSASSIN_TOGGLE player={owner} allowed={allowed}");
        }

        private static Noesis.Canvas ReqTroopActionOverlay(Noesis.DependencyObject hudRoot)
        {
            for (Noesis.DependencyObject node = hudRoot; node != null; node = Noesis.VisualTreeHelper.GetParent(node))
                if (node is IngameUIScreens screens && screens.Content is Noesis.Grid root)
                    return root.Children.OfType<Noesis.Canvas>().FirstOrDefault(canvas => canvas.Name == "APISharedTroopActionsOverlay");
            return null;
        }

        private static Noesis.Button ReqFindButton(Noesis.DependencyObject root, object model)
        {
            if (root is Noesis.Button button && ReferenceEquals(button.DataContext, model)) return button;
            for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var found = ReqFindButton(Noesis.VisualTreeHelper.GetChild(root, i), model);
                if (found != null) return found;
            }
            return null;
        }

        // ASS-01. args: pure|mixed, allowed|forbidden, human|ai, [assassins, default 2].
        // pure/human/allowed: every Assassin climbs and arrives inside. forbidden: none climbs or arrives.
        // mixed: the Assassin climbs in, the Maceman neither climbs nor changes position or target (GRP-01).
        // ai: an AI-owned Assassin group gets a native move without a player frame and climbs in
        // (EnableImprovedAssassinPathfindingAI is logged with the human switch).
        private static IEnumerable<Wait> SelectAssassinGroup(int[] actors)
        {
            // The Extender replays press, drag and release over separate frames.
            // Pace only this setup gesture. The command itself runs at the requested speed.
            var director = Director.instance;
            int speed = director.EngineFrameRate;
            bool pace = speed == 250 && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer;
            try
            {
                if (pace) director.SetEngineFrameRate(60);
                foreach (Wait wait in SelectRegressionActors(actors)) yield return wait;
            }
            finally
            {
                if (pace) director.SetEngineFrameRate(speed);
            }
            if (!pace) yield break;
            Runner.Require(director.EngineFrameRate == speed, "assassin group speed not restored");
            string unmet = RegressionSelectionUnmet(actors);
            Runner.Require(unmet == null, "selection lost after speed restoration: " + unmet);
            AcceptLog.Info($"ASSASSIN_SETUP members={actors.Length} selectionSpeed=60 commandSpeed={speed}");
        }

        private static IEnumerable<Wait> ReqAssassinGroup(Step step)
        {
            string composition = step.Arg(0), climb = step.Arg(1, "allowed"), side = step.Arg(2, "human");
            int count = step.Int(3, 2);
            Runner.Require((composition == "pure" || composition == "mixed") && (climb == "allowed" || climb == "forbidden") &&
                (side == "human" || side == "ai") && count >= 1 && count <= 6, "usage: pure|mixed allowed|forbidden human|ai [count]");
            Runner.Require(side == "human" || climb == "allowed", "the climb action belongs to the local human player");
            var ring = new ReqRing();
            foreach (Wait wait in ReqBuildRing(ring)) yield return wait;
            int player = side == "human" ? owner : reqAlly;
            var actors = new List<(int Id, uint Global)>();
            for (int i = 0; i < count; i++) actors.Add(ReqSpawn(player, (ring.West - 6, ring.Center.Y - 1 + i), eChimps.CHIMP_TYPE_ARAB_ASSASIN));
            (int Id, uint Global) mace = default;
            if (composition == "mixed") mace = ReqSpawn(player, (ring.West - 7, ring.Center.Y), eChimps.CHIMP_TYPE_MACEMAN);
            var all = actors.Concat(composition == "mixed" ? new[] { mace } : Array.Empty<(int Id, uint Global)>()).ToArray();
            yield return new Until("fixture actors alive", () => { lock (WorldActions.Engine()) return all.All(a => IsRegressionActorAlive(a.Id, a.Global)); });
            bool human = ReqSetting("EnableImprovedAssassinPathfinding"), ai = ReqSetting("EnableImprovedAssassinPathfindingAI");
            if (side == "human") foreach (Wait wait in ReqSetClimb(actors.Select(a => a.Id).ToArray(), climb == "allowed")) yield return wait;
            var maceBefore = composition == "mixed" ? ReadRegressionOrder(mace.Id, mace.Global) : default;
            (int File, int Image, int Command, int Detail) cursor = default;
            // Runs 028/034: the AI-owned Assassins left the fixture tribe (034: 6 -> 4498 about 18 ticks after the order)
            // and later went to a fixed AI home point ((392,421) in 028, (403,283) in 034), even after arriving. Cause
            // (Vanilla, FBCB9319): the AI pass 0x2AE40 -> 0x29520 classifies every military unit of an AI player whose
            // r_AITribeRole (+0x426) is 0 through 0x291F0/0x29360 and moves it into an AI group (0x11D370); the AI
            // controllers then send that group home periodically. 027 only passed because the climb finished first.
            // The fixture therefore sets role 65535 (no automatic classification) before the order. Every order and
            // target/tribe change is still recorded, and a member re-targeted before its arrival is a disturbed fixture.
            var aiOrders = new List<string>();
            var aiTrack = new List<string>();
            var lastTrack = new string[all.Length];
            var retargeted = new int[all.Length];
            int aiTribe = 0;
            Action<int> trackAi = tick =>
            {
                lock (aiTrack)
                    for (int i = 0; i < all.Length; i++)
                    {
                        string text = ReqUnitTargetText(all[i].Id);
                        int tribeNow = RegressionTribe(all[i].Id);
                        string key = text.Substring(text.IndexOf(' ') + 1) + $" tribe={tribeNow}";
                        if (key == lastTrack[i]) continue;
                        lastTrack[i] = key;
                        if (aiTrack.Count < 80) aiTrack.Add($"{all[i].Id}:{text} tribe={tribeNow}");
                        (int X, int Y) target = ReqUnitTarget(all[i].Id);
                        if (retargeted[i] == 0 && aiTribe != 0 && (tribeNow != aiTribe || target != default && Chebyshev(target, ring.Center) > ring.Half + 4))
                            retargeted[i] = Volatile.Read(ref FrameworkPlugin.Ticks);
                    }
            };
            using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (side != "ai" || args.TribeId != Volatile.Read(ref aiTribe)) return;
                lock (aiOrders) if (aiOrders.Count < 20) aiOrders.Add($"t{Volatile.Read(ref FrameworkPlugin.Ticks)} {args.Phase}:({args.TileX},{args.TileY}) " +
                    $"new={args.IsNewOrder} type={args.MoveType} skip={args.SkipOriginalFunction} result={args.ReturnValue}");
            }))
            using (var watch = new ReqWatch(all.Select(a => a.Id).ToArray(), all.Select(a => a.Global).ToArray(), 0, (i, p) => ring.Inside(p)))
            {
                if (side == "human")
                {
                    foreach (Wait wait in SelectAssassinGroup(all.Select(a => a.Id).ToArray())) yield return wait;
                    foreach (Wait wait in RegressionClick(ring.Center, () => true, value => cursor = value)) yield return wait;
                }
                else
                {
                    int tribe = ReqTribe(player, all.Select(a => a.Id), hold: false);
                    lock (WorldActions.Engine())
                    {
                        // Keep Vanilla's AI military pass (0x29520 requires role 0) from adopting the fixture (see above).
                        foreach (var actor in all) ReqExcludeFromAiMilitary(actor.Id, actor.Global);
                        Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, ring.Center.X, ring.Center.Y),
                            "the native AI move was refused");
                    }
                    Volatile.Write(ref aiTribe, tribe);
                    GameTimeManagerAPI.Instance.OnTick += trackAi;
                }
                bool expectIn = climb == "allowed";
                try
                {
                    foreach (Wait wait in ReqWaitTicks("assassin group outcome", expectIn ? 1500 : 700,
                        () => watch.AllArrived(i => i < actors.Count))) yield return wait;
                }
                finally { if (side == "ai") GameTimeManagerAPI.Instance.OnTick -= trackAi; }
                if (composition == "mixed") foreach (Wait wait in ReqWaitTicks("excluded member settles", 60)) yield return wait;
                string detail = $"composition={composition} climb={climb} side={side} player={player} humanSwitch={human} aiSwitch={ai} " +
                    $"cursor={cursor} watch={watch.Describe()}";
                AcceptLog.Info("PATHFINDING_ASSASSIN_GROUP " + detail);
                if (side == "ai")
                {
                    string aiDetail;
                    lock (aiOrders) lock (aiTrack)
                        aiDetail = $"tribe={aiTribe} retargeted=[{string.Join(",", retargeted)}] orders=[{string.Join(" | ", aiOrders)}] " +
                            $"track=[{string.Join(" | ", aiTrack)}]";
                    AcceptLog.Info("PATHFINDING_ASSASSIN_GROUP_AI " + aiDetail);
                    lock (watch)
                        for (int i = 0; i < actors.Count; i++)
                            Runner.Require(watch.Arrival[i] > 0 || retargeted[i] == 0,
                                $"test fixture disturbed: Assassin {actors[i].Id} was re-targeted away from the ring (or left tribe {aiTribe}) " +
                                $"at tick {retargeted[i]} before it arrived; see PATHFINDING_ASSASSIN_GROUP_AI: " + aiDetail);
                }
                lock (watch)
                {
                    for (int i = 0; i < actors.Count; i++)
                        Runner.Require(expectIn ? watch.Arrival[i] > 0 && watch.Climbed[i] : watch.Arrival[i] == 0 && !watch.Climbed[i],
                            $"Assassin {actors[i].Id} {(expectIn ? "did not climb in" : "climbed although climbing is forbidden")}: " + detail);
                    if (composition == "mixed")
                        Runner.Require(watch.Arrival[actors.Count] == 0 && !watch.Climbed[actors.Count], "the Maceman must not get a climbing route: " + detail);
                }
                if (composition == "mixed")
                {
                    var maceAfter = ReadRegressionOrder(mace.Id, mace.Global);
                    Runner.Require(maceAfter.Position == maceBefore.Position && maceAfter.Target == maceBefore.Target,
                        $"the excluded Maceman changed position or target {maceBefore} -> {maceAfter}");
                }
            }
            if (side == "human" && climb == "forbidden") foreach (Wait wait in ReqSetClimb(actors.Select(a => a.Id).ToArray(), true)) yield return wait;
            ReleaseRegressionActors(all);
        }

        // ASS-03 combat: Assassin-to-guard distance on every simulation tick. Run 037 ass03-combat-resume logged
        // contact=[none] although the trail (384..392,512) passed the guard tile (390,512); the former frame poll gives
        // no per-tick guarantee and did not show where the guards stood. The first tick with a guard within range is
        // latched with all guards in range; every guard's last tile and the closest approach stay for the report.
        private sealed class ReqContactWatch : IDisposable
        {
            private readonly int actorId;
            private readonly uint actorGlobal;
            private readonly (int Id, uint Global)[] guards;
            private readonly (int X, int Y)[] guardAt;
            private readonly bool[] near;
            private readonly int range;
            private readonly Action<int> observe;
            private int contactTick = -1, contactState, closest = int.MaxValue;
            private bool taken;
            private (int X, int Y) contactAt, closestAt;

            internal ReqContactWatch((int Id, uint Global) actor, (int Id, uint Global)[] guards, int range)
            {
                actorId = actor.Id;
                actorGlobal = actor.Global;
                this.guards = guards;
                this.range = range;
                guardAt = new (int X, int Y)[guards.Length];
                near = new bool[guards.Length];
                observe = Observe;
                GameTimeManagerAPI.Instance.OnTick += observe;
            }

            // Simulation thread; fixed-size arrays only, no allocation.
            private unsafe void Observe(int tick)
            {
                if (!UnitAccess.TryGetById(actorId, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_GlobalId != actorGlobal) return;
                var at = ((int)unit->r_CurrentTilePositionX, (int)unit->r_CurrentTilePositionY);
                int state = unit->r_AIState;
                lock (this)
                {
                    bool latched = contactTick >= 0, any = false;
                    for (int i = 0; i < guards.Length; i++)
                    {
                        if (!UnitAccess.TryGetById(guards[i].Id, out GameUnit* guard, out _) || guard == null ||
                            !UnitAccess.IsReallyAlive(guard) || guard->r_GlobalId != guards[i].Global) continue;
                        var p = ((int)guard->r_CurrentTilePositionX, (int)guard->r_CurrentTilePositionY);
                        guardAt[i] = p;
                        int distance = Chebyshev(p, at);
                        if (distance < closest) { closest = distance; closestAt = at; }
                        if (!latched && distance <= range) near[i] = any = true;
                    }
                    if (any)
                    {
                        contactAt = at;
                        contactState = state;
                        contactTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    }
                }
            }

            // Once: the latched contact with the indices of the guards in range on that tick.
            internal bool TryTakeContact(out int tick, out (int X, int Y) at, out int state, out int[] nearGuards)
            {
                lock (this)
                {
                    tick = contactTick; at = contactAt; state = contactState; nearGuards = null;
                    if (taken || contactTick < 0) return false;
                    taken = true;
                    nearGuards = Enumerable.Range(0, guards.Length).Where(i => near[i]).ToArray();
                    return true;
                }
            }

            internal string Describe()
            {
                (int X, int Y)[] last;
                int minimum;
                (int X, int Y) minimumAt;
                lock (this) { last = ((int X, int Y)[])guardAt.Clone(); minimum = closest; minimumAt = closestAt; }
                return $"closest={(minimum == int.MaxValue ? "none" : minimum + "@" + minimumAt)} " +
                    $"guardsLast=[{string.Join(" ", Enumerable.Range(0, guards.Length).Select(i => $"{guards[i].Id}@{last[i]}"))}]";
            }

            public void Dispose() => GameTimeManagerAPI.Instance.OnTick -= observe;
        }

        // ASS-03. args: stop|reorder|combat|save.
        // stop: Vanilla's Stop button during the climb ends the climb state (AssassinClimbCancellationRuntime) and
        //       the Assassin stays put outside the ring interior.
        // reorder: a move issued during the climb takes effect upon a safe landing. The Assassin reaches the
        //       new target while the old interior target remains unvisited. HUD Stop and a new order are
        //       verified separately.
        // combat: hostile slaves block the climb spot; after the fight the original order continues
        //       (EnableAssassinCombatResumeFix; without it the outcome is logged as a control).
        // save: saves the world after replacing the move during the climb and verifies that the replacement survives a reload.
        private static IEnumerable<Wait> ReqAssassinInterrupt(Step step)
        {
            string kind = step.Arg(0);
            Runner.Require(new[] { "stop", "reorder", "reorder-descend", "combat", "save" }.Contains(kind),
                "usage: stop|reorder|reorder-descend|combat|save");
            var ring = new ReqRing();
            foreach (Wait wait in ReqBuildRing(ring)) yield return wait;
            var actor = ReqSpawn(owner, (ring.West - 7, ring.Center.Y), eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            bool mixedReorder = kind == "reorder" && step.Arg(1, "") == "mixed-formation";
            var companion = mixedReorder ? ReqSpawn(owner, (ring.West - 8, ring.Center.Y - 3), eChimps.CHIMP_TYPE_MACEMAN) : default;
            var guards = new List<(int Id, uint Global)>();
            // Run 035 ass03-combat-resume: three slaves at (West-1, Y-1..Y+1) with AttackUnit right after the order left
            // their line; the straight route (384..392,512) passed without melee (guard health 18000->18000) and arrived
            // 563 ticks after the click instead of 683/684/683 with a fight (runs 027/028/034). The holding line now
            // covers the whole west face plus both corners, so any approach from the west passes a guard tile.
            // Run 037 (fix on): the Assassin walked the straight line y=Center.Y from its spawn (West-7) and climbed the
            // west wall at (West,Center.Y) from the guard tile (West-1,Center.Y); the line stands on that route. Any
            // other climb tile (west face or a corner detour) also passes within three tiles of a line guard.
            var guardSpawns = new List<(int X, int Y)>();
            if (kind == "combat")
                for (int dy = -ring.Half - 1; dy <= ring.Half + 1; dy++)
                {
                    guardSpawns.Add((ring.West - 1, ring.Center.Y + dy));
                    guards.Add(ReqSpawn(reqHostile, guardSpawns[guardSpawns.Count - 1], eChimps.CHIMP_TYPE_ARAB_SLAVE));
                }
            yield return new Until("fixture actors alive", () =>
            {
                lock (WorldActions.Engine()) return IsRegressionActorAlive(actor.Id, actor.Global) && guards.All(g => IsRegressionActorAlive(g.Id, g.Global));
            });
            int guardTribe = guards.Count > 0 ? ReqTribe(reqHostile, guards.Select(g => g.Id), hold: true) : 0;
            // Run 038: the guards stood in line at the click and were 40+ tiles away afterwards - Vanilla's AI military
            // pass (0x29520, role 0) adopted them and sent them home, as with the ASS-01 AI Assassins.
            lock (WorldActions.Engine()) foreach (var g in guards) ReqExcludeFromAiMilitary(g.Id, g.Global);
            uint guardHealth = 0;
            lock (WorldActions.Engine()) foreach (var g in guards) guardHealth += ReadRegressionUnitHealth(g.Id);
            foreach (Wait wait in ReqSetClimb(new[] { actor.Id }, true)) yield return wait;
            bool resume = ReqSetting("EnableAssassinCombatResumeFix");
            (int File, int Image, int Command, int Detail) cursor = default;
            if (kind == "combat")
            {
                // The holding line must stand on its spawn tiles when the order is given (fixture precondition, not chance).
                string line;
                lock (WorldActions.Engine())
                {
                    var tiles = guards.Select(g => MatrixUnitTile(g.Id, g.Global)).ToList();
                    line = string.Join(" ", guards.Select((g, i) => $"{g.Id}@{tiles[i]?.ToString() ?? "dead"}"));
                    Runner.Require(tiles.Select((tile, i) => tile == guardSpawns[i]).All(onSpawn => onSpawn),
                        $"test fixture disturbed: the holding line left its spawn tiles x={ring.West - 1} " +
                        $"y={ring.Center.Y - ring.Half - 1}..{ring.Center.Y + ring.Half + 1} before the order: [{line}]");
                }
                AcceptLog.Info($"PATHFINDING_ASSASSIN_GUARDS_READY holdTribe={guardTribe} assassin={actor.Id}/{actor.Global}@{(ring.West - 7, ring.Center.Y)} " +
                    $"ring={ring.Center}/{ring.Half} line=[{line}]");
            }
            using (var watch = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => ring.Inside(p)))
            using (var contactWatch = kind == "combat" ? new ReqContactWatch(actor, guards.ToArray(), 3) : null)
            {
                // Run 036 ass03-combat-resume: contact=[none] although the straight route (384..392,512) crosses the guard
                // tile (390,512) - at speed 250 one frame covers many ticks, so the frame poll missed the whole approach
                // (the climb itself also ends between two frames, see below). Contact is now latched per tick
                // (ReqContactWatch); normal speed until contact keeps the attack order within a tick or two of it.
                if (kind == "combat") Director.instance.SetEngineFrameRate(40);
                foreach (Wait wait in ReqClickMove(new[] { actor.Id }, ring.Center, value => cursor = value)) yield return wait;
                if (kind == "combat")
                {
                    // Run 027 ctl-ass03-combat: with the guards only holding, Vanilla picked the free climb tile y=280 next to
                    // them and climbed in without a fight (guard health 18000->18000); hence the attack order. It is given
                    // only on contact (Assassin within three tiles of a guard) and only to the guards within three tiles, which
                    // move into a new tribe: the line keeps blocking until then and the Assassin is not swarmed by all nine.
                    // Fix and control use the same fixture; only the resume setting decides what follows the fight.
                    int start = Volatile.Read(ref FrameworkPlugin.Ticks), contactTick = -1;
                    string contact = "none";
                    var actorStates = new SortedSet<int>();
                    yield return new Until("contact, combat and resumed climb", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            int state = ReqUnitState(actor.Id);
                            if (state >= 0) actorStates.Add(state);
                            // Contact is latched on the simulation tick (ReqContactWatch); the order follows in this frame.
                            if (contactTick < 0 && contactWatch.TryTakeContact(out int tick, out var at, out int atState, out int[] inRange))
                            {
                                contactTick = tick;
                                var near = inRange.Select(i => guards[i]).ToList();
                                int strike = ReqTribe(reqHostile, near.Select(g => g.Id), hold: false);
                                Runner.Require(GameTribeManagerAPI.Instance.AttackUnit(strike, actor.Id),
                                    "the near guards' attack order on the Assassin was refused");
                                int ordered = Volatile.Read(ref FrameworkPlugin.Ticks);
                                contact = $"tick={contactTick} afterClick={contactTick - start} orderTick={ordered} assassin={at} state={atState} " +
                                    $"strikeTribe={strike} guards=[{string.Join(" ", near.Select(g => $"{g.Id}@{MatrixUnitTile(g.Id, g.Global)}"))}]";
                                AcceptLog.Info($"PATHFINDING_ASSASSIN_GUARDS_ATTACK holdTribe={guardTribe} target={actor.Id}/{actor.Global} {contact}");
                                Director.instance.SetEngineFrameRate(250);
                            }
                            if (watch.AllArrived()) return true;
                        }
                        return Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 2400;
                    });
                    Director.instance.SetEngineFrameRate(250);
                    uint after = 0;
                    lock (WorldActions.Engine()) foreach (var g in guards) after += ReadRegressionUnitHealth(g.Id);
                    string detail = $"resumeFix={resume} guardHealth={guardHealth}->{after} contact=[{contact}] " +
                        $"assassinStates=[{string.Join(",", actorStates)}] cursor={cursor} guards=[{contactWatch.Describe()}] watch={watch.Describe()}";
                    AcceptLog.Info((resume ? "PATHFINDING_ASSASSIN_RESUME " : "PATHFINDING_ASSASSIN_RESUME_CONTROL ") + detail);
                    Runner.Require(after < guardHealth, "test precondition: the Assassin was not drawn into melee: " + detail);
                    lock (watch)
                        if (resume) Runner.Require(watch.Arrival[0] > 0 && watch.Climbed[0] && !watch.Lost[0],
                            "the Assassin did not resume its climbing order after the fight: " + detail);
                    ReleaseRegressionActors(guards.Concat(new[] { actor }).ToArray());
                    yield break;
                }
                // Normal speed for the interrupt window only; at 250 the climb can end between two frames.
                Director.instance.SetEngineFrameRate(40);
                int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("Assassin enters the climb", () =>
                {
                    lock (watch) if (watch.Climbed[0]) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < clicked + 900, "the Assassin never started climbing: " + watch.Describe());
                    return false;
                });
                if (kind == "stop")
                {
                    MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                    Director.instance.SetEngineFrameRate(250);
                    foreach (Wait wait in ReqWaitTicks("climb cancelled", 60)) yield return wait;
                    var state = ReqUnitState(actor.Id);
                    (int X, int Y) settled;
                    lock (watch) settled = watch.Last[0];
                    foreach (Wait wait in ReqWaitTicks("stopped Assassin stays", 300)) yield return wait;
                    (int X, int Y) end;
                    bool inside;
                    lock (watch) { end = watch.Last[0]; inside = watch.Arrival[0] > 0; }
                    string detail = $"stateAfterStop={state} settled={settled} end={end} inside={inside} watch={watch.Describe()}";
                    AcceptLog.Info("PATHFINDING_ASSASSIN_STOP " + detail);
                    Runner.Require(state < ReqClimbHook || state > ReqClimbLast, "the Assassin is still climbing after Stop: " + detail);
                    Runner.Require(!inside && Chebyshev(settled, end) <= 1, "the stopped Assassin continued its order: " + detail);
                }
                else if (kind == "reorder-descend")
                {
                    var first = (ring.West - 8, ring.Center.Y + 2);
                    var last = (ring.West - 6, ring.Center.Y - 5);
                    foreach (Wait wait in RegressionClick(first, () => true, value => cursor = value)) yield return wait;
                    int searchUntil = Volatile.Read(ref FrameworkPlugin.Ticks) + 600;
                    yield return new Until("Assassin starts to descend on its replacement route", () =>
                    {
                        if (ReqAssassinDescending(actor.Id)) return true;
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < searchUntil,
                            "Assassin never started the descent: " + ReqClimbingMoveState(actor.Id));
                        return false;
                    });
                    var orderStates = new List<int>();
                    int tribe;
                    lock (WorldActions.Engine()) tribe = RegressionTribe(actor.Id);
                    using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                    {
                        if (args.TribeId == tribe && args.Phase == EventHookPhase.Pre &&
                            args.IsNewOrder && (args.TileX, args.TileY) == last)
                        {
                            lock (orderStates) orderStates.Add(ReqUnitState(actor.Id));
                        }
                    }))
                    using (var firstWatch = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => Chebyshev(p, first) <= 1))
                    using (var lastWatch = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => Chebyshev(p, last) <= 1))
                    {
                        foreach (Wait wait in RegressionClick(last, () => true, value => cursor = value)) yield return wait;
                        Director.instance.SetEngineFrameRate(250);
                        foreach (Wait wait in ReqWaitTicks("Assassin applies the Move given during descent", 1200, () => lastWatch.AllArrived()))
                            yield return wait;
                        lock (firstWatch) lock (lastWatch) lock (orderStates)
                        {
                            string detail = $"first={firstWatch.Describe()} last={lastWatch.Describe()} " +
                                $"states=[{string.Join(",", orderStates)}] cursor={cursor}";
                            AcceptLog.Info("PATHFINDING_ASSASSIN_REORDER_DESCENT " + detail);
                            Runner.Require(orderStates.Any(state => state == ReqClimbLast - 1 || state == ReqClimbLast),
                                "the replacement was not dispatched during descent: " + detail);
                            Runner.Require(firstWatch.Arrival[0] == 0 && lastWatch.Arrival[0] > 0,
                                "the descending Assassin did not apply the replacement: " + detail);
                        }
                    }
                }
                else if (kind == "reorder")
                {
                    var away = (ring.West - 10, ring.Center.Y + 2);
                    // Vanilla skips the unit while its climb flag is set. The normal player Move must produce
                    // a new route after landing without requiring a second click or a HUD Stop.
                    var orders = new List<string>();
                    var targets = new List<string>();
                    if (mixedReorder)
                        foreach (Wait wait in SelectRegressionActors(new[] { companion.Id, actor.Id })) yield return wait;
                    int tribe;
                    string roster;
                    lock (WorldActions.Engine()) { tribe = RegressionTribe(actor.Id); roster = CaptureRegressionRoster(out _); }
                    Action<int> trackTarget = _ =>
                    {
                        string t = ReqClimbingMoveState(actor.Id);
                        lock (targets) if ((targets.Count == 0 || targets[targets.Count - 1] != t) && targets.Count < 40) targets.Add(t);
                    };
                    GameTimeManagerAPI.Instance.OnTick += trackTarget;
                    try
                    {
                        using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                        {
                            if (args.TribeId == tribe)
                                lock (orders) if (orders.Count < 20) orders.Add($"{args.Phase}:({args.TileX},{args.TileY}) new={args.IsNewOrder} " +
                                    $"type={args.MoveType} patrol={args.IsPatrolPath} skip={args.SkipOriginalFunction} result={args.ReturnValue} " +
                                    ReqClimbingMoveState(actor.Id));
                        }))
                        using (var second = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => Chebyshev(p, away) <= 1))
                        {
                            int stateAtClick = ReqUnitState(actor.Id);
                            if (mixedReorder)
                            {
                                foreach (Wait wait in EditorFormationClick(away, 0, climbing: true)) yield return wait;
                                foreach (Wait wait in ExpectClimbingMarker(actor.Id, away, () =>
                                    ReqUnitState(actor.Id) >= ReqClimbHook && ReqUnitState(actor.Id) <= ReqClimbLast, actor.Global)) yield return wait;
                            }
                            else
                                foreach (Wait wait in RegressionClick(away, () => true, value => cursor = value)) yield return wait;
                            Director.instance.SetEngineFrameRate(250);
                            foreach (Wait wait in ReqWaitTicks("new order completes after the climb", 1800, () => second.AllArrived())) yield return wait;
                            string detail;
                            bool accepted;
                            lock (orders) lock (targets)
                            {
                                // When all selected members are deferred the accepted Pre consumes
                                // the native call. The Extender sends no Post for that case.
                                accepted = orders.Any(o => o.Contains(" result=1 ") &&
                                    (o.StartsWith("Post:", StringComparison.Ordinal) ||
                                     (o.StartsWith("Pre:", StringComparison.Ordinal) && o.Contains(" skip=True "))));
                                detail = $"cursor={cursor} stateAtClick={stateAtClick} tribe={tribe} roster={roster} " +
                                    $"orders=[{string.Join(" | ", orders)}] targets=[{string.Join(" | ", targets)}] new={second.Describe()} old={watch.Describe()}";
                            }
                            AcceptLog.Info("PATHFINDING_ASSASSIN_REORDER_LANDING " + detail);
                            Runner.Require(stateAtClick >= ReqClimbHook && stateAtClick <= ReqClimbLast,
                                "test precondition: the second click did not happen during the climb: " + detail);
                            Runner.Require(accepted, "the move during the climb was not accepted: " + detail);
                            lock (second) lock (watch)
                                Runner.Require(watch.Arrival[0] == 0 && second.Arrival[0] > 0,
                                    "the climbing Assassin did not take the replacement order after landing: " + detail);
                        }
                    }
                    finally { GameTimeManagerAPI.Instance.OnTick -= trackTarget; }
                    foreach (Wait wait in ReqReorderAfterStop(ring, away)) yield return wait;
                }
                else
                {
                    var replacement = (ring.West - 10, ring.Center.Y + 2);
                    foreach (Wait wait in RegressionClick(replacement, () => true, value => cursor = value)) yield return wait;
                    foreach (Wait wait in ReqSaveDuringClimb(actor, replacement)) yield return wait;
                    yield break; // The actor stays for the reload check.
                }
            }
            if (mixedReorder) ReleaseRegressionActors(companion);
            ReleaseRegressionActors(actor);
        }

        // Role 65535 prevents Vanilla's automatic AI military classification (AI_MILITARY_ADMISSION.md); the unit
        // stays in its current tribe and receives no AI group orders. Test fixtures are released afterwards.
        private static unsafe void ReqExcludeFromAiMilitary(int id, uint global)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit) &&
                unit->r_GlobalId == global, $"fixture actor {id} is not alive for the AI role exclusion");
            unit->r_AITribeRole = ushort.MaxValue;
            Runner.Require(unit->r_AITribeRole == ushort.MaxValue, $"fixture actor {id} did not keep AI role 65535");
        }

        // ASS-03 phase 2: the player's path for a new order during a climb. Stop (HUD, AssassinClimbCancellationRuntime)
        // ends the climb; the following move is then admitted like any other and the old interior target stays unreached.
        private static IEnumerable<Wait> ReqReorderAfterStop(ReqRing ring, (int X, int Y) away)
        {
            var actor = ReqSpawn(owner, (ring.West - 7, ring.Center.Y), eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            yield return new Until("stop-reorder actor alive", () => { lock (WorldActions.Engine()) return IsRegressionActorAlive(actor.Id, actor.Global); });
            foreach (Wait wait in ReqSetClimb(new[] { actor.Id }, true)) yield return wait;
            (int File, int Image, int Command, int Detail) cursor = default, cursorAfterStop = default;
            var targets = new List<string>();
            Action<int> trackTarget = _ =>
            {
                string t = ReqUnitTargetText(actor.Id);
                lock (targets) if ((targets.Count == 0 || targets[targets.Count - 1] != t) && targets.Count < 40) targets.Add(t);
            };
            using (var watch = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => ring.Inside(p)))
            using (var second = new ReqWatch(new[] { actor.Id }, new[] { actor.Global }, 0, (i, p) => Chebyshev(p, away) <= 1))
            {
                foreach (Wait wait in ReqClickMove(new[] { actor.Id }, ring.Center, value => cursor = value)) yield return wait;
                // Normal speed for the interrupt window only; at 250 the climb can end between two frames.
                Director.instance.SetEngineFrameRate(40);
                GameTimeManagerAPI.Instance.OnTick += trackTarget;
                try
                {
                    int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("stop-reorder Assassin enters the climb", () =>
                    {
                        lock (watch) if (watch.Climbed[0]) return true;
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < clicked + 900, "the Assassin never started climbing: " + watch.Describe());
                        return false;
                    });
                    int stateAtStop = ReqUnitState(actor.Id);
                    MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                    foreach (Wait wait in ReqWaitTicks("climb cancelled before the new order", 60)) yield return wait;
                    int stateAfterStop = ReqUnitState(actor.Id);
                    Runner.Require(stateAfterStop < ReqClimbHook || stateAfterStop > ReqClimbLast,
                        $"the Assassin is still climbing after Stop: stateAtStop={stateAtStop} stateAfterStop={stateAfterStop} watch={watch.Describe()}");
                    foreach (Wait wait in RegressionClick(away, () => true, value => cursorAfterStop = value)) yield return wait;
                    Director.instance.SetEngineFrameRate(250);
                    foreach (Wait wait in ReqWaitTicks("new order after Stop reached", 1200, () => second.AllArrived())) yield return wait;
                    // A late resumption of the old order would show up here.
                    foreach (Wait wait in ReqWaitTicks("old interior target stays unreached", 120)) yield return wait;
                    string detail;
                    lock (targets)
                        detail = $"cursor={cursor} stateAtStop={stateAtStop} stateAfterStop={stateAfterStop} cursorAfterStop={cursorAfterStop} " +
                            $"targets=[{string.Join(" | ", targets)}] new={second.Describe()} old={watch.Describe()}";
                    AcceptLog.Info("PATHFINDING_ASSASSIN_REORDER_AFTER_STOP " + detail);
                    lock (second) lock (watch)
                        Runner.Require(second.Arrival[0] > 0 && watch.Arrival[0] == 0,
                            "after Stop the Assassin did not follow the new order (or reached the old target): " + detail);
                }
                finally
                {
                    GameTimeManagerAPI.Instance.OnTick -= trackTarget;
                    Director.instance.SetEngineFrameRate(250);
                }
            }
            ReleaseRegressionActors(actor);
        }

        private static bool ReqAssassinDescending(int id)
        {
            int state = ReqUnitState(id);
            return state == ReqClimbLast - 1 || state == ReqClimbLast;
        }

        private static unsafe string ReqClimbingMoveState(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null
                ? $"state={unit->r_AIState} at=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) " +
                    $"next=({unit->r_NextTilePositionX2},{unit->r_NextTilePositionY2}) height={unit->r_HeightElevation} " +
                    $"step={unit->r_MovementSubstep} target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2})"
                : "missing";

        private static unsafe string ReqUnitTargetText(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null
                ? $"t{Volatile.Read(ref FrameworkPlugin.Ticks)} state={unit->r_AIState} at=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) " +
                    $"target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2}) order={unit->r_AI_LastIssuedTribeCommand}"
                : "missing";

        private static unsafe (int X, int Y) ReqUnitTarget(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null
                ? ((int)unit->r_TargetTilePositionX2, (int)unit->r_TargetTilePositionY2)
                : (0, 0);

        private static unsafe int ReqUnitState(int id)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null ? unit->r_AIState : -1;
        }

        private static IEnumerable<Wait> ReqSaveDuringClimb((int Id, uint Global) actor, (int X, int Y) replacement)
        {
            string path = PatrolSavePath();
            Runner.Require(!System.IO.File.Exists(path), "the fixture save already exists");
            // Native pause keeps the climb state fixed while the game writes the save.
            EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 1, 1);
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            int state = ReqUnitState(actor.Id);
            Runner.Require(state >= ReqClimbHook && state <= ReqClimbLast, $"test precondition: the climb ended before the save (state {state})");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                "the game rejected the climb save");
            yield return new Until("climb save written", () => System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 0);
            EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 0, 0);
            Director.instance.SetEngineFrameRate(250);
            reqSavedClimb = new ReqSavedClimb { Id = actor.Id, Global = actor.Global, Destination = replacement, StateAtSave = state, Path = path };
            AcceptLog.Info($"PATHFINDING_ASSASSIN_SAVED path={path} actor={actor.Id}/{actor.Global} state={state} replacement={replacement}");
        }

        // Loads the run-owned save written during the climb (new mission session).
        private static IEnumerable<Wait> ReqReloadClimb(Step step)
        {
            var saved = reqSavedClimb ?? throw new StepFailure("no saved climb (PathfindingReq.AssassinInterrupt save)");
            Runner.Require(System.IO.File.Exists(saved.Path), "the climb save is missing");
            long before = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { saved.Path } })) yield return wait;
            Runner.Require(Interlocked.Read(ref FrameworkPlugin.StartedSession) != before, "the reload did not start a new mission session");
        }

        // A pending Move survives the reload and reaches the replacement target after landing.
        private static IEnumerable<Wait> ReqAssassinVerifyReloaded(Step step)
        {
            var saved = reqSavedClimb ?? throw new StepFailure("no saved climb (PathfindingReq.AssassinInterrupt save)");
            lock (WorldActions.Engine())
                Runner.Require(IsRegressionActorAlive(saved.Id, saved.Global), $"the saved Assassin {saved.Id}/{saved.Global} is missing after the reload");
            using (var watch = new ReqWatch(new[] { saved.Id }, new[] { saved.Global }, 0,
                (i, p) => Chebyshev(p, saved.Destination) <= 1))
            {
                foreach (Wait wait in ReqWaitTicks("reloaded climb takes the saved replacement", 1800, () => watch.AllArrived())) yield return wait;
                AcceptLog.Info($"PATHFINDING_ASSASSIN_RELOADED stateAtSave={saved.StateAtSave} replacement={saved.Destination} watch={watch.Describe()}");
                lock (watch) Runner.Require(watch.Arrival[0] > 0,
                    "the reloaded Assassin did not follow its saved replacement after landing: " + watch.Describe());
            }
            ReleaseRegressionActors((saved.Id, saved.Global));
            reqSavedClimb = null;
        }

        // ---------------------------------------------------------------- troops (TRP-01, TRP-02)

        // TRP-01. Spearmen and Pikemen in one selection march 24 tiles. With EnableTroopMovementFix the
        // arrivals stay together (spread at most a quarter of the march, at least 40 ticks); without it
        // (control, later match) the spread must exceed the spread measured with the fix in this process.
        // args: [click|native]. "native" issues the same group move through GameTribeManagerAPI with
        // TribeMoveType.DefaultInSync (no player frame). The fix synchronizes a normal march only, i.e. while the
        // tribe's fast-march field +0x56C is clear (TroopMovementFixRuntime.OnTribeIssueOrderMoveHere); the test
        // click arrives as a fast march (run 028), so the click case expects own speeds and the native case the sync.
        private static IEnumerable<Wait> ReqMixedMarch(Step step)
        {
            if (step.Arg(0, "") == "loses-slowest")
            {
                foreach (Wait wait in ReqMarchLoss()) yield return wait;
                yield break;
            }
            if (step.Arg(0, "") is "excluded" or "monitor" or "mixed-click" or "mixed-sync")
            {
                bool click = step.Arg(0) == "mixed-click";
                bool reselect = click || step.Arg(0) == "mixed-sync";
                foreach (Wait wait in ReqMarchWithBlockedSwordsman(step.Arg(0) == "monitor" || reselect, click, reselect))
                    yield return wait;
                yield break;
            }
            string input = step.Arg(0, "click");
            Runner.Require(input == "click" || input == "native", "usage: [click|native]");
            bool fix = ReqSetting("EnableTroopMovementFix");
            (int X, int Y) site;
            // Run 035: the native case follows the click case directly; its released site still held the marchers
            // that RemoveRegressionActor retires a few ticks later. Wait for the ground instead of failing at once.
            bool siteFound = false;
            string siteFailure = null;
            site = default;
            for (int attempt = 0; attempt < 10 && !siteFound; attempt++)
            {
                lock (WorldActions.Engine()) siteFound = ReqTrySite(16, out site, out siteFailure);
                if (!siteFound) foreach (Wait wait in ReqWaitTicks("previous fixture actors retired", 20)) yield return wait;
            }
            Runner.Require(siteFound, siteFailure);
            var target = (site.X + 12, site.Y);
            var actors = new List<(int Id, uint Global)>();
            for (int i = 0; i < 3; i++) actors.Add(ReqSpawn(owner, (site.X - 12, site.Y - 2 + i), eChimps.CHIMP_TYPE_SPEARMAN));
            for (int i = 0; i < 3; i++) actors.Add(ReqSpawn(owner, (site.X - 13, site.Y - 2 + i), eChimps.CHIMP_TYPE_PIKEMAN));
            (int File, int Image, int Command, int Detail) cursor = default;
            using (var watch = new ReqWatch(actors.Select(a => a.Id).ToArray(), actors.Select(a => a.Global).ToArray(), 0,
                (i, p) => Chebyshev(p, target) <= 4))
            {
                var orders = new List<string>();
                int tribe = 0, clicked;
                bool synchronized = false;
                ushort fastFlag = 0;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.TribeId != Volatile.Read(ref tribe)) return;
                    lock (orders) if (orders.Count < 20) orders.Add($"{args.Phase}:({args.TileX},{args.TileY}) new={args.IsNewOrder} " +
                        $"type={args.MoveType} skip={args.SkipOriginalFunction} result={args.ReturnValue}");
                }))
                {
                    if (input == "click")
                    {
                        foreach (Wait wait in SelectRegressionActors(actors.Select(a => a.Id).ToArray())) yield return wait;
                        lock (WorldActions.Engine()) Volatile.Write(ref tribe, RegressionTribe(actors[0].Id));
                        foreach (Wait wait in RegressionClick(target, () => true, value => cursor = value)) yield return wait;
                    }
                    else
                    {
                        yield return new Until("marchers alive", () => { lock (WorldActions.Engine()) return actors.All(a => IsRegressionActorAlive(a.Id, a.Global)); });
                        Volatile.Write(ref tribe, ReqTribe(owner, actors.Select(a => a.Id), hold: false));
                        lock (WorldActions.Engine())
                            Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, target.Item1, target.Item2,
                                tribeMoveType: TribeMoveType.DefaultInSync), "the native synchronized move was refused");
                    }
                    clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                    foreach (Wait wait in ReqWaitTicks("synchronization registered", 5)) yield return wait;
                    synchronized = ReqTroopSynchronized(tribe);
                    lock (WorldActions.Engine()) fastFlag = ReqTribeFastFlag(tribe);
                    foreach (Wait wait in ReqWaitTicks("mixed march arrives", 3000, () => watch.AllArrived())) yield return wait;
                }
                string orderText;
                lock (orders) orderText = string.Join(" | ", orders);
                int[] arrivals;
                lock (watch) arrivals = watch.Arrival.ToArray();
                Runner.Require(arrivals.All(a => a > 0), "not every marcher arrived: " + watch.Describe());
                int spread = arrivals.Max() - arrivals.Min(), duration = arrivals.Max() - clicked;
                int fastFirst = Enumerable.Take(arrivals, 3).Min(), slowLast = arrivals.Skip(3).Max();
                string detail = $"input={input} fix={fix} cursor={cursor} tribe={tribe} synchronized={synchronized} spread={spread} duration={duration} " +
                    $"spearFirst={fastFirst - clicked} pikeLast={slowLast - clicked} onSpread={reqMarchSpreadOn} fastFlag={fastFlag} orders=[{orderText}]";
                AcceptLog.Info((fix ? "PATHFINDING_TROOPS_MARCH " : "PATHFINDING_TROOPS_MARCH_CONTROL ") + detail);
                // Run 027: the march leaves no fixture behind, but its 37x37 reservation exhausted the flat ground for
                // the following native march. Released before the verdict, so a failed case does not starve the next.
                lock (WorldActions.Engine()) reqSites.RemoveAll(s => s.X0 <= site.X && site.X <= s.X1 && s.Y0 <= site.Y && site.Y <= s.Y1);
                // Run 028: the test click arrives with the tribe's fast-march field +0x56C set (0x196100, input bit 7),
                // i.e. Vanilla's fast march; TRP-01 keeps its own speeds for that and synchronizes only a normal march.
                if (fix && fastFlag != 0)
                    Runner.Require(!synchronized, "a fast march must keep the members' own speeds: " + detail);
                else if (fix)
                {
                    Runner.Require(synchronized && spread <= Math.Max(40, duration / 4), "the mixed group did not march together: " + detail);
                    reqMarchSpreadOn = spread;
                }
                else if (reqMarchSpreadOn >= 0 && fastFlag == 0)
                    Runner.Require(spread > reqMarchSpreadOn, "control: without the fix the fast units should arrive ahead: " + detail);
            }
            ReleaseRegressionActors(actors.ToArray());
        }

        private static IEnumerable<Wait> ReqMarchLoss()
        {
            var ring = new ReqRing();
            foreach (Wait wait in ReqBuildRing(ring)) yield return wait;
            var assassin = ReqSpawn(owner, (ring.West - 3, ring.Center.Y), eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            var active = ReqSpawn(owner, (ring.West - 3, ring.Center.Y + 1), eChimps.CHIMP_TYPE_SWORDSMAN);
            var blocked = ReqSpawn(owner, ring.Center, eChimps.CHIMP_TYPE_SWORDSMAN);
            try
            {
                var target = ReqLongMarchTarget((ring.West - 3, ring.Center.Y));
                foreach (Wait wait in SelectRegressionActors(new[] { assassin.Id, active.Id, blocked.Id })) yield return wait;
                int tribe;
                int slow = ReqMarchBaseDelay(active.Id), fast = ReqMarchBaseDelay(assassin.Id);
                lock (WorldActions.Engine())
                {
                    tribe = RegressionTribe(assassin.Id);
                    Runner.Require(slow > fast && RegressionTribe(active.Id) == tribe && RegressionTribe(blocked.Id) == tribe,
                        "the active and the blocked swordsmen must both be selected");
                    ProbeSteps.IssuePlayerMove(tribe, target.X, target.Y, (int)TribeMoveType.DefaultInSync);
                }
                foreach (Wait wait in ReqWaitTicks("mixed approach", 80)) yield return wait;
                lock (WorldActions.Engine())
                {
                    var before = ReqLogMarchPace("before-loss", 80, assassin.Id, active.Id, blocked.Id);
                    Runner.Require(before.First == slow && before.Second == slow && PathfindingShiftOrders.Tile(blocked.Id) == ring.Center,
                        "only the marching swordsman must set the initial pace");
                }
                RemoveRegressionActor(active.Id, active.Global);
                yield return new Until("the participating swordsman is gone", () => RegressionIdentityRemoved(active.Id, active.Global));
                foreach (Wait wait in ReqWaitTicks("remaining approach", 100)) yield return wait;
                lock (WorldActions.Engine())
                {
                    int delay = AttackDelay(assassin.Id, assassin.Global);
                    AcceptLog.Info($"MARCH_LOSS tribe={tribe} slow={slow} fast={fast} observed={delay}");
                    Runner.Require(delay == fast && PathfindingShiftOrders.Tile(blocked.Id) == ring.Center &&
                        Chebyshev(PathfindingShiftOrders.Tile(assassin.Id), target) > 2,
                        "the blocked swordsman must not cap the surviving Assassin after the moving swordsman is gone");
                }
            }
            finally { ReleaseRegressionActors(assassin, active, blocked); }
        }

        private static RouteTileRuleSet reqMarchVetoRules;

        private static IEnumerable<Wait> ReqMarchWithBlockedSwordsman(bool monitor, bool click, bool reselect)
        {
            var ring = new ReqRing();
            foreach (Wait wait in ReqBuildRing(ring)) yield return wait;
            var first = ReqSpawn(owner, (ring.West - 3, ring.Center.Y), eChimps.CHIMP_TYPE_MACEMAN);
            var second = ReqSpawn(owner, (ring.West - 3, ring.Center.Y + 1),
                reselect ? eChimps.CHIMP_TYPE_ARAB_ASSASIN : eChimps.CHIMP_TYPE_MACEMAN);
            var sword = ReqSpawn(owner, ring.Center, eChimps.CHIMP_TYPE_SWORDSMAN);
            var target = monitor ? ReqLongMarchTarget((ring.West - 3, ring.Center.Y)) : (X: ring.West - 8, Y: ring.Center.Y - 6);
            var members = new[] { first, second, sword };
            try
            {
                Runner.Require(ReqMarchBaseDelay(sword.Id) > ReqMarchBaseDelay(first.Id),
                    "the blocked swordsman must be slower than the marchers");
                foreach (Wait wait in SelectRegressionActors(members.Select(member => member.Id).ToArray())) yield return wait;
                int tribe;
                ushort firstBase = ReqMarchBaseDelay(first.Id), secondBase = ReqMarchBaseDelay(second.Id);
                ushort swordBase = ReqMarchBaseDelay(sword.Id);
                Runner.Require(swordBase > Math.Max(firstBase, secondBase), "the swordsman must be slower than both marchers");
                lock (WorldActions.Engine())
                {
                    tribe = RegressionTribe(first.Id);
                    Runner.Require(members.All(member => RegressionTribe(member.Id) == tribe),
                        "the march needs both Macemen and the swordsman in one native tribe");
                    Runner.Require(RegressionRegion(target) == RegressionRegion(PathfindingShiftOrders.Tile(first.Id)),
                        "both Macemen need a dry route to the destination");
                    if (!click)
                    {
                        ProbeSteps.IssuePlayerMove(tribe, target.X, target.Y, (int)TribeMoveType.DefaultInSync);
                        Runner.Require(ReqTribeFastFlag(tribe) == 0, "the native player Move must enter synchronized march mode");
                        if (reselect)
                            RequireMarchRecipients(ReqTroopSynchronizations()[tribe], Math.Max(firstBase, secondBase),
                                0, first.Id, second.Id);
                        else
                            RequireNativeMarchRecipients(ReqTroopSynchronizations()[tribe], first.Id, second.Id);
                        AcceptLog.Info($"PATHFINDING_TROOPS_EXCLUDED_MARCH tribe={tribe} excluded={sword.Id}");
                    }
                }
                bool freeSpeed = false;
                if (click)
                {
                    int accepted = 0;
                    using var orders = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && (args.TileX, args.TileY) == target && args.ReturnValue == 1)
                            accepted = args.TribeId;
                    });
                    foreach (Wait wait in RegressionClick(target, () => true, _ => { })) yield return wait;
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(accepted > 0 && accepted == RegressionTribe(first.Id) && accepted == RegressionTribe(second.Id),
                            "the real map click did not move both marchers in the same tribe");
                        tribe = accepted;
                        freeSpeed = ReqTribeFastFlag(tribe) != 0;
                        AcceptLog.Info($"PATHFINDING_TROOPS_CLICK_MARCH tribe={tribe} freeSpeed={freeSpeed} blockedDelay={swordBase}");
                    }
                }
                if (monitor)
                {
                    var samples = new List<(ushort First, ushort Second)>();
                    int previousTick = 0;
                    int firstDistanceBeforeReselection = 0, secondDistanceBeforeReselection = 0;
                    foreach (int tick in reselect ? new[] { 0, 40, 100, 160, 220, 280 } : new[] { 0, 40, 100, 160 })
                    {
                        if (tick != 0)
                            foreach (Wait wait in ReqWaitTicks("march pace checkpoint", tick - previousTick)) yield return wait;
                        lock (WorldActions.Engine())
                        {
                            var sample = ReqLogMarchPace("selected", tick, first.Id, second.Id, sword.Id);
                            if (tick != 0) samples.Add(sample);
                            if (reselect)
                            {
                                Runner.Require(PathfindingShiftOrders.Tile(sword.Id) == ring.Center,
                                    "the blocked swordsman changed tile during the march");
                                if (tick == 160)
                                {
                                    firstDistanceBeforeReselection = Chebyshev(PathfindingShiftOrders.Tile(first.Id), target);
                                    secondDistanceBeforeReselection = Chebyshev(PathfindingShiftOrders.Tile(second.Id), target);
                                }
                                if (tick == 280)
                                    Runner.Require(Chebyshev(PathfindingShiftOrders.Tile(first.Id), target) < firstDistanceBeforeReselection &&
                                        Chebyshev(PathfindingShiftOrders.Tile(second.Id), target) < secondDistanceBeforeReselection,
                                        "both units must make visible progress after reselection");
                            }
                            if (!reselect && tick == 40)
                            {
                                if (reqMarchVetoRules == null)
                                    Runner.Require(RouteTileRules.TryRegister("InGameTestFramework_Serp", "march-veto", out reqMarchVetoRules, out _),
                                        "register the single-player test's temporary route rule");
                                var rejected = (X: target.X, Y: target.Y + 1);
                                var before = ReqTroopSynchronizations()[tribe];
                                Runner.Require(reqMarchVetoRules.Set(rejected.X, rejected.Y, RouteTileEffect.Forbidden),
                                    "install a deterministic Move veto");
                                try
                                {
                                    ProbeSteps.IssuePlayerMove(tribe, rejected.X, rejected.Y, (int)TribeMoveType.DefaultInSync);
                                    Runner.Require(Equals(before, ReqTroopSynchronizations()[tribe]),
                                        "a completely rejected Move changed the ongoing march recipients");
                                }
                                finally { reqMarchVetoRules.Clear(rejected.X, rejected.Y); }
                            }
                            if (!reselect && tick == 100)
                            {
                                var inside = (X: ring.Center.X + 1, Y: ring.Center.Y);
                                ProbeSteps.IssuePlayerMove(tribe, inside.X, inside.Y, (int)TribeMoveType.DefaultInSync);
                                RequireNativeMarchRecipients(ReqTroopSynchronizations()[tribe], first.Id, second.Id, sword.Id);
                            }
                        }
                        if (reselect && tick == 160)
                        {
                            int previousTribe = tribe;
                            foreach (Wait wait in SelectRegressionActors(members.Select(member => member.Id).ToArray())) yield return wait;
                            yield return new Until("native selection chore assigns a fresh tribe", () =>
                            {
                                lock (WorldActions.Engine())
                                    return (tribe = RegressionTribe(first.Id)) > 0 && tribe != previousTribe &&
                                        RegressionTribe(second.Id) == tribe && RegressionTribe(sword.Id) == tribe;
                            });
                            lock (WorldActions.Engine())
                            {
                                Runner.Require((ReqTribeFastFlag(tribe) != 0) == freeSpeed,
                                    "reselecting the moving group changed its native march mode");
                                if (!click)
                                    RequireMarchRecipients(ReqTroopSynchronizations()[tribe], Math.Max(firstBase, secondBase),
                                        0, first.Id, second.Id);
                            }
                        }
                        previousTick = tick;
                    }
                    lock (WorldActions.Engine())
                        Runner.Require(Chebyshev(PathfindingShiftOrders.Tile(first.Id), target) > 2, "the route must continue past the selection change");
                    int lord = GamePlayerManagerAPI.Instance.GetLordUnitId(owner);
                    foreach (Wait wait in SelectRegressionActors(new[] { lord })) yield return wait;
                    foreach (Wait wait in ReqWaitTicks("selection change settles during the march", 40)) yield return wait;
                    lock (WorldActions.Engine()) samples.Add(ReqLogMarchPace("changed", previousTick + 40, first.Id, second.Id, sword.Id));
                    ushort firstExpected = freeSpeed ? firstBase : Math.Max(firstBase, secondBase);
                    ushort secondExpected = freeSpeed ? secondBase : firstExpected;
                    Runner.Require(samples.All(sample => sample.First == firstExpected && sample.Second == secondExpected),
                        $"effective march delay must be {firstExpected}/{secondExpected}: [{string.Join(",", samples)}]");
                }
                foreach (Wait wait in ReqWaitTicks("both moving units finish the march", 2200,
                    () => Chebyshev(PathfindingShiftOrders.Tile(first.Id), target) <= 2 &&
                        Chebyshev(PathfindingShiftOrders.Tile(second.Id), target) <= 2)) yield return wait;
                Runner.Require(Chebyshev(PathfindingShiftOrders.Tile(first.Id), target) <= 2 &&
                    Chebyshev(PathfindingShiftOrders.Tile(second.Id), target) <= 2 &&
                    (monitor && !reselect ? PathfindingShiftOrders.Tile(sword.Id) == (ring.Center.X + 1, ring.Center.Y) :
                        PathfindingShiftOrders.Tile(sword.Id) == ring.Center),
                    "the moving units must finish their original march and the swordsman must obey only a legal Move");
            }
            finally { ReleaseRegressionActors(members); }
        }

        private static void RequireNativeMarchRecipients(object pace, params int[] recipients) =>
            RequireMarchRecipients(pace, null, 2, recipients);

        private static void RequireMarchRecipients(object pace, ushort? expectedDelay, byte? expectedCadence, params int[] recipients)
        {
            Runner.Require(pace != null, "the restricted march has no pace record");
            var members = (Array)pace.GetType().GetProperty("Members").GetValue(pace);
            Runner.Require(members != null && members.Length == recipients.Length, "unexpected size of the march cohort");
            foreach (object member in members)
            {
                Type type = member.GetType();
                int id = (ushort)type.GetField("UnitId").GetValue(member);
                ushort delay = (ushort)type.GetField("Delay").GetValue(member);
                byte cadence = (byte)type.GetField("Cadence").GetValue(member);
                Runner.Require(recipients.Contains(id) && delay == (expectedDelay ?? ReqMarchBaseDelay(id)) &&
                    (!expectedCadence.HasValue || cadence == expectedCadence.Value),
                    $"march receipt for unit {id} has a different delay or cadence: {delay}/{cadence}");
            }
        }

        private static (int X, int Y) ReqLongMarchTarget((int X, int Y) start)
        {
            lock (WorldActions.Engine())
            {
                int region = RegressionRegion(start);
                foreach (var direction in new[] { (X: -1, Y: 0), (X: 0, Y: 1), (X: 0, Y: -1), (X: -1, Y: 1), (X: -1, Y: -1) })
                {
                    bool valid = true;
                    for (int step = 1; step <= 56 && valid; step++)
                    {
                        var tile = (X: start.X + step * direction.X, Y: start.Y + step * direction.Y);
                        valid = GameTileManagerAPI.Instance.IsTileInsideMapBounds(tile.X, tile.Y) &&
                            RegressionRegion(tile) == region && IsFreeGround(tile.X, tile.Y);
                    }
                    if (valid) return (start.X + 56 * direction.X, start.Y + 56 * direction.Y);
                }
            }
            throw new StepFailure("no free 56-tile marching lane beside the isolated swordsman");
        }

        private static unsafe (ushort First, ushort Second) ReqLogMarchPace(string selection, int tick, int first, int second, int sword)
        {
            int tribe = RegressionTribe(first);
            var tribes = GameTribeManagerAPI.Instance;
            Runner.Require(tribes.TryGetTribeById(tribe, out GameTribe* record) && record != null, "march tribe disappeared");
            ushort slowest = (ushort)(record->N00000700 >> 16);
            ushort nativeDelay = (ushort)record->N00000700;
            if (!UnitAccess.TryGetById(first, out GameUnit* unit, out _) || unit == null ||
                !UnitAccess.TryGetById(second, out GameUnit* secondUnit, out _) || secondUnit == null)
                throw new StepFailure("a march sample unit disappeared");
            var manager = tribes.GetTribeManager();
            AcceptLog.Info($"PATHFINDING_TROOPS_PACE selection={selection} checkpoint={tick} selectedTribe={manager.Pointer->CurrentSelectedTribeId} " +
                $"marchTribe={tribe} secondTribe={RegressionTribe(second)} swordTribe={RegressionTribe(sword)} synchronized={ReqTroopSynchronizations().Contains(tribe)} " +
                $"tribeDelay={slowest} nativeDelay={nativeDelay} fast={ReqTribeFastFlag(tribe)} baseDelay={unit->r_CurrentSpeed}/{secondUnit->r_CurrentSpeed} " +
                $"movementDelay={unit->r_CurrentSpeed2}/{secondUnit->r_CurrentSpeed2} " +
                $"tile={PathfindingShiftOrders.Tile(first)} secondTile={PathfindingShiftOrders.Tile(second)} swordTile={PathfindingShiftOrders.Tile(sword)}");
            return (unit->r_CurrentSpeed2, secondUnit->r_CurrentSpeed2);
        }

        private static unsafe ushort ReqMarchBaseDelay(int unitId) =>
            UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && unit != null ? unit->r_CurrentSpeed : (ushort)0;

        // GameTribe +0x542 (native tribe +0x56C): Vanilla's fast-march field, read by 0x19B260's speed sync.
        private static unsafe ushort ReqTribeFastFlag(int tribe) =>
            GameTribeManagerAPI.Instance.TryGetTribeById(tribe, out GameTribe* record) && record != null ? record->N00000564_2 : (ushort)0;

        private static bool ReqTrySite(int half, out (int X, int Y) site, out string failure)
        {
            try { site = ReqSite(half); failure = null; return true; }
            catch (StepFailure ex) { site = default; failure = ex.Message; return false; }
        }

        // TroopMovementFixRuntime.synchronizationByTribeId: did the fix register this tribe's synchronized march?
        private static bool ReqTroopSynchronized(int tribe)
        {
            lock (WorldActions.Engine()) return ReqTroopSynchronizations().Contains(tribe);
        }

        private static System.Collections.IDictionary ReqTroopSynchronizations()
        {
            object runtime = GameSteps.Read(GameSteps.FindType("Pathfinding.PathfindingPlugin"), null, "runtime", BindingFlags.Static);
            object troops = GameSteps.Read(runtime.GetType(), runtime, "troopMovementFixRuntime", BindingFlags.Instance);
            var map = GameSteps.Read(troops.GetType(), troops, "synchronizationByTribeId", BindingFlags.Instance) as System.Collections.IDictionary;
            Runner.Require(map != null, "TroopMovementFixRuntime.synchronizationByTribeId is not readable");
            return map;
        }

        // TRP-02. args: pure|mixed. A Knight (with a Maceman for mixed) ordered onto a passable tile of the
        // own stockpile. With EnableMountedStockpileMovementFix he stands on the stockpile; without it (control)
        // Vanilla's endpoint wall test rejects the order (MountedStockpileMovementPatch.cs).
        private static IEnumerable<Wait> ReqMountedStockpile(Step step)
        {
            string composition = step.Arg(0, "pure");
            bool fix = ReqSetting("EnableMountedStockpileMovementFix");
            int yard;
            (int X, int Y) tile, start;
            lock (WorldActions.Engine()) (yard, tile, start) = ReqStockpileTarget();
            // Series 26: the chosen tile (walkable=False) showed the blocked cursor for the mixed selection as well,
            // i.e. it was not passable for anyone. The fix only lifts the mounted endpoint test for a target Vanilla
            // already classifies as ordinary movement (MountedStockpileMovementPolicy). An infantry probe now has
            // to get the accepted move cursor on the stockpile tile before the Knight is tested.
            var candidates = ReqStockpileCandidates(start);
            var probe = ReqSpawn(owner, ReqNearFree(start), eChimps.CHIMP_TYPE_MACEMAN);
            foreach (Wait wait in SelectRegressionActors(new[] { probe.Id })) yield return wait;
            var probed = new List<string>();
            bool found = false;
            foreach (var candidate in candidates)
            {
                (int File, int Image, int Command, int Detail) seen = default;
                foreach (Wait wait in ReqHoverCursor(candidate.Tile, value => seen = value)) yield return wait;
                string info;
                lock (WorldActions.Engine()) info = ReqStockpileTileInfo(candidate.Tile);
                probed.Add($"{candidate.Tile}:{seen}:{info}");
                if (!ReqAcceptedMoveCursor(seen)) continue;
                (yard, tile) = candidate;
                found = true;
                break;
            }
            ReleaseRegressionActors(probe);
            AcceptLog.Info($"PATHFINDING_TROOPS_STOCKPILE_PROBE found={found} yard={yard} tile={tile} probed=[{string.Join(" ", probed)}]");
            Runner.Require(found, "test precondition: no own stockpile tile accepts an infantry move: " + string.Join(" ", probed));
            var actors = new List<(int Id, uint Global)> { ReqSpawn(owner, start, eChimps.CHIMP_TYPE_KNIGHT) };
            if (composition == "mixed") actors.Add(ReqSpawn(owner, ReqNearFree(start), eChimps.CHIMP_TYPE_MACEMAN));
            (int File, int Image, int Command, int Detail) cursor = default;
            // The passable target is a building-0 connection tile, so "on the stockpile" means standing on one of the
            // yard's Goodsyard tiles, not on its building ID.
            HashSet<(int X, int Y)> goods;
            lock (WorldActions.Engine()) goods = ReqStockpileGoodsTiles(yard);
            using (var watch = new ReqWatch(actors.Select(a => a.Id).ToArray(), actors.Select(a => a.Global).ToArray(), 0,
                (i, p) => goods.Contains(p)))
            {
                foreach (Wait wait in ReqClickMove(actors.Select(a => a.Id).ToArray(), tile, value => cursor = value)) yield return wait;
                foreach (Wait wait in ReqWaitTicks("rider outcome", fix ? 900 : 500, () => watch.AllArrived(i => i == 0))) yield return wait;
                string detail = $"composition={composition} fix={fix} yard={yard} tile={tile} cursor={cursor} " +
                    $"acceptedCursor={ReqAcceptedMoveCursor(cursor)} blockedCursor={ReqBlockedCursor(cursor)} watch={watch.Describe()}";
                AcceptLog.Info((fix ? "PATHFINDING_TROOPS_STOCKPILE " : "PATHFINDING_TROOPS_STOCKPILE_CONTROL ") + detail);
                lock (watch)
                    Runner.Require(fix ? watch.Arrival[0] > 0 : watch.Arrival[0] == 0,
                        (fix ? "the Knight did not move onto the passable stockpile tile: " : "control: Vanilla let the Knight onto the stockpile: ") + detail);
            }
            ReleaseRegressionActors(actors.ToArray());
        }

        // Own goods yard tile that infantry can stand on: same path component as a free ground neighbour
        // (Series 23: the former native-edge test found no tile; stockpile cells carry IsWall and the free-ground
        // filter rejected GoodsyardRelated neighbours). Start: free ground 6..12 tiles away in that component.
        private static unsafe (int Yard, (int X, int Y) Tile, (int X, int Y) Start) ReqStockpileTarget()
        {
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            var tiles = GameTileManagerAPI.Instance;
            var report = new List<string>();
            var steps = new[] { (X: 1, Y: 0), (X: -1, Y: 0), (X: 0, Y: 1), (X: 0, Y: -1) };
            for (int pass = 0; pass < 2; pass++)
            for (int index = 0; index < buildings.Length; index++)
            {
                GameBuilding* b = buildings.GetValuePointer(index);
                if (b->r_AliveState != AliveState.IsAlive || b->r_BuildingType != eStructs.STRUCT_GOODS_YARD || b->r_PlayerIdOwner != owner) continue;
                int id = index + 1, size = Math.Max(1, (int)b->r_OccupyTileGridSize), cellsSeen = 0, connected = 0;
                for (int dy = 0; dy < size; dy++)
                for (int dx = 0; dx < size; dx++)
                {
                    var tile = (X: b->r_TilePositionXBegin + dx, Y: b->r_TilePositionYBegin + dy);
                    if (BuildingIdAtRegressionTile(tile) != id) continue;
                    cellsSeen++;
                    // Series 25: stockpile cells have no ground component of their own (connected=0 for all 16
                    // cells), so the component comes from the free neighbour. Cells without a goods pile
                    // (walkable for infantry) come first.
                    bool walkable = tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(tile.X, tile.Y));
                    if (UnitIdAtRegressionTile(tile) != 0 || pass == 0 && !walkable) continue;
                    foreach (var s in steps)
                    {
                        var from = (X: tile.X + s.X, Y: tile.Y + s.Y);
                        int fromId = tiles.GetTileId(from.X, from.Y);
                        int region = RegressionRegion(from);
                        if (region <= 0 || BuildingIdAtRegressionTile(from) != 0 || UnitIdAtRegressionTile(from) != 0 ||
                            (tiles.GetTilePropertyFlag(fromId) & (TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated)) != 0) continue;
                        connected++;
                        for (int r = 6; r <= 12; r++)
                        for (int oy = -r; oy <= r; oy++)
                        for (int ox = -r; ox <= r; ox++)
                        {
                            if (Math.Max(Math.Abs(ox), Math.Abs(oy)) != r) continue;
                            var start = (X: tile.X + ox, Y: tile.Y + oy);
                            if (!IsFreeGround(start.X, start.Y) || UnitIdAtRegressionTile(start) != 0 || RegressionRegion(start) != region) continue;
                            AcceptLog.Info($"PATHFINDING_TROOPS_STOCKPILE_FIXTURE yard={id} tile={tile} walkable={walkable} entry={from} start={start} region={region}");
                            return (id, tile, start);
                        }
                    }
                }
                if (pass == 1) report.Add($"yard={id} at=({b->r_TilePositionXBegin},{b->r_TilePositionYBegin}) size={size} cells={cellsSeen} connected={connected}");
            }
            throw new StepFailure("test precondition: no own stockpile tile in a ground component with a free start; yards=[" +
                string.Join(" | ", report) + "]");
        }

        // Tiles of own goods yards with the GoodsyardRelated flag (the fix's target condition). Runs 027/028: all 16
        // probed tiles carried the yard's building ID (the goods piles) and showed the blocked cursor (0xAC,0x41,0x11)
        // even for a Maceman; the lanes x=284 / y=393 of the 5x5 yard were never probed. Vanilla's passable stockpile
        // tiles are the connection tiles with flags 0x102 and building ID 0 (0xDCD60 predicate R, baseline
        // MOVEMENT_SURFACE_PROFILES.md / ASSASSIN_STOCKPILE_CLIMB.md). Footprint plus one ring, building-0 tiles first.
        private static unsafe List<(int Yard, (int X, int Y) Tile)> ReqStockpileCandidates((int X, int Y) start)
        {
            var result = new List<(int Yard, (int X, int Y) Tile, bool Lane)>();
            lock (WorldActions.Engine())
            {
                var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
                var tiles = GameTileManagerAPI.Instance;
                for (int index = 0; index < buildings.Length; index++)
                {
                    GameBuilding* b = buildings.GetValuePointer(index);
                    if (b->r_AliveState != AliveState.IsAlive || b->r_BuildingType != eStructs.STRUCT_GOODS_YARD || b->r_PlayerIdOwner != owner) continue;
                    int size = Math.Max(1, (int)b->r_OccupyTileGridSize);
                    for (int dy = -1; dy <= size; dy++)
                    for (int dx = -1; dx <= size; dx++)
                    {
                        var tile = (X: b->r_TilePositionXBegin + dx, Y: b->r_TilePositionYBegin + dy);
                        int building = BuildingIdAtRegressionTile(tile);
                        if (building != 0 && building != index + 1 || UnitIdAtRegressionTile(tile) != 0 ||
                            (tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) & TilePropertyFlag.GoodsyardRelated) == 0) continue;
                        if (result.Any(r => r.Tile == tile)) continue;
                        result.Add((index + 1, tile, building == 0));
                    }
                }
            }
            return result.OrderBy(c => c.Lane ? 0 : 1).ThenBy(c => Chebyshev(c.Tile, start)).Take(24)
                .Select(c => (c.Yard, c.Tile)).ToList();
        }

        private static string ReqStockpileTileInfo((int X, int Y) tile)
        {
            var tiles = GameTileManagerAPI.Instance;
            return $"flags=0x{(uint)tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)):X} building={BuildingIdAtRegressionTile(tile)}";
        }

        // Stockpile tiles the rider may end on: the GoodsyardRelated tiles of the yard's footprint plus one ring.
        private static unsafe HashSet<(int X, int Y)> ReqStockpileGoodsTiles(int yard)
        {
            var result = new HashSet<(int X, int Y)>();
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            var tiles = GameTileManagerAPI.Instance;
            GameBuilding* b = buildings.GetValuePointer(yard - 1);
            int size = Math.Max(1, (int)b->r_OccupyTileGridSize);
            for (int dy = -1; dy <= size; dy++)
            for (int dx = -1; dx <= size; dx++)
            {
                var tile = (X: b->r_TilePositionXBegin + dx, Y: b->r_TilePositionYBegin + dy);
                int building = BuildingIdAtRegressionTile(tile);
                if ((building == 0 || building == yard) &&
                    (tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) & TilePropertyFlag.GoodsyardRelated) != 0) result.Add(tile);
            }
            return result;
        }

        // Hover only: the settled native cursor feedback over a map tile for the current selection.
        private static IEnumerable<Wait> ReqHoverCursor((int X, int Y) target, Action<(int File, int Image, int Command, int Detail)> record)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            try
            {
                int start = Volatile.Read(ref FrameworkPlugin.Ticks), settledTick = 0;
                (int File, int Image, int Command, int Detail)? settled = null;
                yield return new Until("hover cursor settled", () =>
                {
                    int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                    if (now - start < 4) return false;
                    var feedback = ReadCursorFeedback();
                    if (settled != feedback) { settled = feedback; settledTick = now; return false; }
                    return now - settledTick >= 3 || now - start >= 120;
                });
                record(ReadCursorFeedback());
            }
            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
        }

        private static (int X, int Y) ReqNearFree((int X, int Y) around)
        {
            lock (WorldActions.Engine())
                for (int r = 1; r <= 3; r++)
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    var p = (around.X + dx, around.Y + dy);
                    if (IsFreeGround(p.Item1, p.Item2) && UnitIdAtRegressionTile(p) == 0 && RegressionRegion(p) == RegressionRegion(around)) return p;
                }
            throw new StepFailure("no free tile next to " + around);
        }

        // ---------------------------------------------------------------- moat work (GRB-01)

        // args: dig-mixed | fill-occupied | dig-cancel.
        // dig-mixed: Maceman and Knight click an own planned moat; the Maceman digs, the Knight keeps tile and target.
        // fill-occupied: two Spearmen click the same tile of a hostile dug moat; with EnableImprovedMoatFilling
        //   the second takes another free work place (at least two tiles progress); control logs the count.
        // dig-cancel: Stop during digging; the work progress stays unchanged afterwards.
        private static IEnumerable<Wait> ReqMoatWork(Step step)
        {
            string kind = step.Arg(0);
            Runner.Require(kind == "dig-mixed" || kind == "fill-occupied" || kind == "dig-cancel", "usage: dig-mixed|fill-occupied|dig-cancel");
            bool fill = kind == "fill-occupied", improved = ReqSetting("EnableImprovedMoatFilling");
            int moatOwner = fill ? reqHostile : owner;
            (int X, int Y) site;
            List<(int X, int Y)> cells;
            // Runs 027/028: the hostile moat (player 3) was accepted at (294,348) and (273,375) but not at (306,405) and
            // (279,372) (0 tasks), all four flat and free at selection. Vanilla's build validation rejects a brush near
            // units (0xEE640, includes civilian workers; radii 30/15, brush-adjusted elsewhere) or buildings/walls of
            // the placing player's enemies (0xEE320/0xEB9A0) - baseline ENEMY_BUILD_PROXIMITY.md. The two rejected
            // sites lie by the local castle where the local workers move. For the hostile moat the site now keeps
            // the foreign-structure and foreign-unit clearance below; which check fired is logged if it still fails.
            Func<(int X, int Y), string> clearance = null;
            if (fill) clearance = c => ReqForeignNear(c, moatOwner, ReqMoatUnitClearance, ReqMoatStructureClearance);
            lock (WorldActions.Engine()) site = ReqSite(8, clearance);
            var brushes = new List<(int X, int Y)> { (site.X, site.Y - 3), site, (site.X, site.Y + 3) };
            // Series 23/25: the mapper path posts a chore; the range stays extended until it ran.
            foreach (Wait wait in ReqPlaceMoat(fill ? eMappers.MAPPER_DUGMOAT : eMappers.MAPPER_MOAT, moatOwner, brushes)) yield return wait;
            lock (WorldActions.Engine())
            {
                cells = ReqMoatCells(site, moatOwner, fill);
                if (cells.Count < 9)
                    AcceptLog.Info($"PATHFINDING_MOATWORK_PLACE_REJECTED site={site} moatOwner={moatOwner} cells={cells.Count} " +
                        $"near=[{string.Join(" ", brushes.Select(b => $"{b}:{ReqForeignNear(b, moatOwner, ReqMoatUnitClearance, ReqMoatStructureClearance) ?? "clear"}"))}]");
                Runner.Require(cells.Count >= 9, $"moat work precondition: only {cells.Count} {(fill ? "dug" : "planned")} moat tasks of player {moatOwner}");
            }
            var before = ReqMoatProgress(cells);
            var actors = new List<(int Id, uint Global)>();
            if (fill)
            {
                actors.Add(ReqSpawn(owner, (site.X - 5, site.Y), eChimps.CHIMP_TYPE_SPEARMAN));
                actors.Add(ReqSpawn(owner, (site.X - 5, site.Y + 1), eChimps.CHIMP_TYPE_SPEARMAN));
            }
            else
            {
                actors.Add(ReqSpawn(owner, (site.X - 5, site.Y), eChimps.CHIMP_TYPE_MACEMAN));
                if (kind == "dig-mixed") actors.Add(ReqSpawn(owner, (site.X - 5, site.Y + 1), eChimps.CHIMP_TYPE_KNIGHT));
            }
            yield return new Until("moat workers alive", () => { lock (WorldActions.Engine()) return actors.All(a => IsRegressionActorAlive(a.Id, a.Global)); });
            var knightBefore = kind == "dig-mixed" ? ReadRegressionOrder(actors[1].Id, actors[1].Global) : default;
            int digOrders = 0;
            (int File, int Image, int Command, int Detail) cursor = default;
            int tribeOf = 0;
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Post && args.AICommand == TribeAICommand.DigMoatTileId && args.TribeId == Volatile.Read(ref tribeOf))
                    Interlocked.Increment(ref digOrders);
            }))
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(a => a.Id).ToArray())) yield return wait;
                lock (WorldActions.Engine()) Volatile.Write(ref tribeOf, RegressionTribe(actors[0].Id));
                foreach (Wait wait in RegressionClick(site, () => true, value => cursor = value)) yield return wait;
                foreach (Wait wait in ReqWaitTicks("moat work progresses", fill ? 1500 : 900,
                    () => ReqProgressedTiles(cells, before) >= (fill && improved ? 2 : 1))) yield return wait;
            }
            int progressed = ReqProgressedTiles(cells, before);
            string detail = $"kind={kind} improved={improved} moatOwner={moatOwner} site={site} cursor={cursor} digOrders={digOrders} " +
                $"progressedTiles={progressed} workers={string.Join(" | ", actors.Select(a => DescribeRegressionActor(a.Id)))}";
            AcceptLog.Info("PATHFINDING_MOATWORK_START " + detail);
            Runner.Require(progressed >= 1, "no moat work progressed after the click: " + detail);
            if (kind == "dig-mixed")
            {
                // Series 25: the Knight received a move next to the moat (order 3). A moat tile as target is the
                // named exception "Grabenfeld als Bewegungsziel" of GRP-03 (member exclusion still open), so
                // only the observation is logged; GRB-01's "geeignete Mitglieder" is checked by the dig progress.
                var knightAfter = ReadRegressionOrder(actors[1].Id, actors[1].Global);
                AcceptLog.Info($"PATHFINDING_MOATWORK_KNIGHT_GRP03_EXCEPTION before={knightBefore} after={knightAfter}");
            }
            else if (fill)
            {
                if (improved) Runner.Require(progressed >= 2, "the second filler did not take another free work place: " + detail);
                else AcceptLog.Info("PATHFINDING_MOATWORK_FILL_CONTROL " + detail);
            }
            else
            {
                MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                foreach (Wait wait in ReqWaitTicks("stop settles", 40)) yield return wait;
                var stopped = ReqMoatProgress(cells);
                foreach (Wait wait in ReqWaitTicks("no work after the stop", 300)) yield return wait;
                int changed = ReqProgressedTiles(cells, stopped);
                AcceptLog.Info($"PATHFINDING_MOATWORK_CANCEL changedAfterStop={changed} worker={DescribeRegressionActor(actors[0].Id)}");
                Runner.Require(changed == 0, $"moat work continued on {changed} tiles after the Stop: " + detail);
            }
            ReleaseRegressionActors(actors.ToArray());
        }

        // Conservative clearances for a moat brush of another player: the largest ordinary unit radius of 0xEE640 (30)
        // and a Chebyshev square of 10 around foreign buildings and walls (0xEE320 radius 7 + brush/2).
        private const int ReqMoatUnitClearance = 30, ReqMoatStructureClearance = 10;

        internal static bool HasForeignMoatClearance((int X, int Y) center, int placer, int halfWidth, int halfHeight)
        {
            int radius = (int)Math.Ceiling(Math.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight));
            return ReqForeignNear(center, placer, ReqMoatUnitClearance + radius,
                ReqMoatStructureClearance + Math.Max(halfWidth, halfHeight)) == null;
        }

        // First unit of another player within the Euclidean unit radius, or first building/wall tile not owned by
        // the placing player within the structure square (any wall counts: conservative), else null. Engine lock held.
        private static unsafe string ReqForeignNear((int X, int Y) center, int placer, int unitRadius, int structureRadius)
        {
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit == null || !UnitAccess.IsReallyAlive(unit)) continue;
                int player = unit->r_ControllableForPlayerId;
                if (player == 0 || player == placer) continue;
                int dx = unit->r_CurrentTilePositionX - center.X, dy = unit->r_CurrentTilePositionY - center.Y;
                if (dx * dx + dy * dy < unitRadius * unitRadius)
                    return $"unit={index + 1}/{unit->r_UnitChimp}/player={player}@({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY})";
            }
            var tiles = GameTileManagerAPI.Instance;
            for (int y = center.Y - structureRadius; y <= center.Y + structureRadius; y++)
            for (int x = center.X - structureRadius; x <= center.X + structureRadius; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int tile = tiles.GetTileId(x, y);
                TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
                if ((flags & (TilePropertyFlag.IsWall | TilePropertyFlag.IsBuilding)) == 0) continue;
                int id = tiles.GetTileBuildingId(tile);
                if (id != 0 && BuildingAccess.TryGetById(id, out GameBuilding* building, out _) && building != null &&
                    building->r_PlayerIdOwner == placer) continue;
                return $"structure=({x},{y})/{flags}/building={id}";
            }
            return null;
        }

        private static unsafe List<(int X, int Y)> ReqMoatCells((int X, int Y) site, int moatOwner, bool dug)
        {
            var tiles = GameTileManagerAPI.Instance;
            var cells = new List<(int X, int Y)>();
            for (int y = site.Y - 5; y <= site.Y + 5; y++)
            for (int x = site.X - 2; x <= site.X + 2; x++)
            {
                var flags = tiles.GetTilePropertyFlag(tiles.GetTileId(x, y));
                bool shape = dug ? (flags & TilePropertyFlag.IsMoat) != 0 : (flags & TilePropertyFlag.PlannedMoat) != 0;
                if (shape && tiles.TryGetMoatWorkTaskAtTile(x, y, out var task) && !task.IsNull && task.Pointer->r_OwnerPlayerId == moatOwner)
                    cells.Add((x, y));
            }
            return cells;
        }

        private static unsafe Dictionary<(int X, int Y), int> ReqMoatProgress(List<(int X, int Y)> cells)
        {
            var result = new Dictionary<(int X, int Y), int>();
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var cell in cells)
                    result[cell] = tiles.TryGetMoatWorkTaskAtTile(cell.X, cell.Y, out var task) && !task.IsNull ? (int)task.Pointer->r_Progress : int.MinValue;
            }
            return result;
        }

        private static int ReqProgressedTiles(List<(int X, int Y)> cells, Dictionary<(int X, int Y), int> before)
        {
            var now = ReqMoatProgress(cells);
            return cells.Count(cell => now[cell] != before[cell]);
        }

        // ---------------------------------------------------------------- hazards (GEF-01)

        // The scenario opts in to AvoidFire/AvoidPlague (like an old preset); EngineOptions.Capture must keep both
        // off for the mission and the fire/plague rules must stay unbound.
        private static IEnumerable<Wait> ReqHazardLock(Step step)
        {
            Runner.Require(ReqSetting("AvoidFire") && ReqSetting("AvoidPlague"), "the scenario must opt in to AvoidFire and AvoidPlague first");
            object provider = GameSteps.ResolveStatic("Pathfinding.Engine.EngineHost::runtime");
            object options = GameSteps.Read(provider.GetType(), provider, "settings", BindingFlags.Instance) ??
                throw new StepFailure("no mission engine options");
            bool avoidFire = (bool)GameSteps.Read(options.GetType(), options, "AvoidFire", BindingFlags.Instance);
            bool avoidPlague = (bool)GameSteps.Read(options.GetType(), options, "AvoidPlague", BindingFlags.Instance);
            bool fireRules = (bool)GameSteps.Read(provider.GetType(), provider, "fireRulesActive", BindingFlags.Instance);
            bool plagueRules = (bool)GameSteps.Read(provider.GetType(), provider, "plagueRulesActive", BindingFlags.Instance);
            string detail = $"settingAvoidFire=True settingAvoidPlague=True missionAvoidFire={avoidFire} missionAvoidPlague={avoidPlague} " +
                $"fireRules={fireRules} plagueRules={plagueRules}";
            AcceptLog.Info("PATHFINDING_HAZARD_LOCK " + detail);
            Runner.Require(!avoidFire && !avoidPlague && !fireRules && !plagueRules, "the productive hazard lock let an opt-in through: " + detail);
            yield break;
        }
    }
}
