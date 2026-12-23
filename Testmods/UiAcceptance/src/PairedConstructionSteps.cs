using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PairedResyncSteps
    {
        private const int ConstructionHost = 1;
        private const int QuarryWidth = 6;
        private const int QuarryQuietTicks = 80;
        private const int MoatLength = 3;
        private static readonly eGoods[] QuarryMaterials =
        {
            eGoods.STORED_WOOD_PLANKS, eGoods.STORED_STONE_BLOCKS, eGoods.STORED_IRON_INGOTS,
            eGoods.STORED_PITCH_RAW, eGoods.STORED_GOLD
        };
        private static long[] quarryBalance, quarryPrice;
        private static QuarryBaselineCapture pendingQuarryBaseline;
        private static bool quarryBaselineRegistered;
        private static bool quarryPlanned, moatLinePlanned;
        private static int firstHutGlobal, secondHutGlobal, untouchedKeep;

        private static void RegisterConstruction()
        {
            Runner.Register("Construction.SelectFixtures", SelectConstructionFixtures);
            Runner.Register("Construction.LocalBudget", LocalBudget);
            Runner.Register("Construction.QuarryBaseline", QuarryBaseline);
            Runner.Register("Construction.SubmitQuarries", SubmitQuarries);
            Runner.Register("Construction.ExpectQuarries", ExpectQuarries);
            Runner.Register("Construction.BuildHuts", BuildDemolitionFixture);
            Runner.Register("Construction.HutBaseline", DemolitionBaseline);
            Runner.Register("Construction.SubmitDemolition", SubmitDemolition);
            Runner.Register("Construction.ExpectDemolition", ExpectDemolition);
            Runner.Register("Construction.ArchivedRefundBaseline", ArchivedRefundBaseline);
            Runner.Register("Construction.SubmitArchivedRefund", SubmitArchivedRefund);
            Runner.Register("Construction.ExpectArchivedRefund", ExpectArchivedRefund);
            Runner.Register("Construction.MoatBaseline", MoatBaseline);
            Runner.Register("Construction.SubmitMoatLine", SubmitMoatLine);
            Runner.Register("Construction.ExpectMoatLine", ExpectMoatLine);
        }

        private static (int X, int Y) archivedRefundTile;
        private static int archivedRefundBuilding;
        private static uint archivedRefundGlobal;
        private static long archivedRefundWood;

        private static unsafe IEnumerable<Wait> ArchivedRefundBaseline(Step step)
        {
            lock (Gate())
            {
                archivedRefundBuilding = step.Int(0);
                archivedRefundGlobal = checked((uint)step.Int(1));
                Runner.Require(BuildingAccess.TryGetById(archivedRefundBuilding, out GameBuilding* building, out _) &&
                    building->r_GlobalId == archivedRefundGlobal && building->r_PlayerIdOwner == ConstructionHost,
                    "the saved receipt must identify the same live host building on both peers");
                archivedRefundTile = (building->r_TilePositionXBegin, building->r_TilePositionYBegin);
                archivedRefundWood = GamePlayerManagerAPI.Instance.GetGoodAmount(ConstructionHost, eGoods.STORED_WOOD_PLANKS);
            }
            return Array.Empty<Wait>();
        }

        private static IEnumerable<Wait> SubmitArchivedRefund(Step step)
        {
            RequireRole(host: true);
            object runtime = ConstructionFeature("AreaDemolition.AreaDemolitionFeature", "runtime");
            object native = ReadConstruction(runtime, "native");
            var (x, y) = archivedRefundTile;
            Runner.Require((bool)InvokeConstruction(native, "VanillaSingle", x, y, ConstructionHost, 0, 0, 0, false,
                (Action)(() => EngineInterface.DeleteBuilding(x, y, ConstructionHost, true, 1))),
                "the synchronized single-building demolition was rejected");
            yield break;
        }

        private static IEnumerable<Wait> ExpectArchivedRefund(Step step)
        {
            long delta = 0;
            yield return new Until("the saved building is gone and the host received wood", () =>
            {
                lock (Gate())
                {
                    if (BuildingAt(archivedRefundTile).Global == archivedRefundGlobal) return false;
                    delta = (long)GamePlayerManagerAPI.Instance.GetGoodAmount(ConstructionHost, eGoods.STORED_WOOD_PLANKS) - archivedRefundWood;
                    return delta > 0;
                }
            });
            AcceptLog.Info($"ARCHIVED_CONSTRUCTION_REFUND slot={archivedRefundBuilding} global={archivedRefundGlobal} wood={delta}");
        }

        private static int HovelCount(int player)
        {
            var ids = new List<int>();
            GameBuildingManagerAPI.Instance.GetAllBuildings(ids, AliveState.IsAlive, eStructs.STRUCT_HOVEL,
                PlayerRelationship.Self, player);
            return ids.Count;
        }

        // Exercise the post-preview commit with a reduced budget. No mouse or keyboard input.
        private static IEnumerable<Wait> LocalBudget(Step step)
        {
            const eMappers mapper = eMappers.MAPPER_HOVEL;
            const eGoods wood = eGoods.STORED_WOOD_PLANKS;
            var players = GamePlayerManagerAPI.Instance;
            int player = HuntSteps.Local();
            Runner.Require(!UiAcceptancePlugin.LastContext.Mode.IsRealMultiplayer && player == ConstructionHost &&
                EditorDirector.instance.ActivePlayerID == player, "local construction fixture only");
            var runtime = ConstructionFeature("AreaConstruction.AreaConstructionFeature", "runtime");
            int scale = BuildingScales.GetScale(mapper);
            int before, budget;
            EditorDirector.instance.placeBuildingInteraction(Enums.eMappers.MAPPER_HOVEL);
            try
            {
                yield return new Until("hovel placement selected", () =>
                    MainControls.instance.CurrentAction == 5 && MainControls.instance.CurrentSubAction == (int)mapper);
                yield return new Delay(350);
                lock (HuntSteps.Engine())
                {
                    Runner.Require((bool)InvokeConstruction(runtime, "ApplyLocalActivation"), "area placement disabled");
                    object native = ReadConstruction(runtime, "native");
                    object queue = ReadConstruction(runtime, "toBuild");
                    Runner.Require(((ICollection)queue).Count == 0 && !(bool)ReadConstruction(runtime, "dragging"),
                        "unexpected placement in progress");
                    Runner.Require(ConstructionCosts.TryGetCurrent(ConstructionCostTarget.FromMapper(mapper),
                        out var cost, out string reason), reason);
                    int price = cost.GetAmount(wood);
                    int stock = players.GetGoodAmount(player, wood);
                    Runner.Require(price > 0 && stock >= price * 3, $"need three hovel prices, stock={stock}, price={price}");
                    Runner.Require((bool)InvokeConstruction(native, "Begin", mapper, player, false), "quote rejected");
                    var origin = players.GetPlayerKeepDoorPosition(player);
                    var tiles = new List<object>();
                    var tile = ConstructionType("AreaConstruction.Tile");
                    for (int dy = -12; dy <= 12 && tiles.Count < 3; dy += scale)
                    for (int dx = -12; dx <= 12 && tiles.Count < 3; dx += scale)
                    {
                        object cursor = NewConstruction(tile, origin.X + dx, origin.Y + dy);
                        if ((bool)InvokeConstruction(native, "Reserve", mapper, player, false, cursor, scale, 0))
                            tiles.Add(cursor);
                    }
                    Runner.Require(tiles.Count == 3, "need three legal hovel sites");
                    before = HovelCount(player);
                    budget = price * 2;
                    players.RemoveGood(player, wood, stock - budget);
                    Runner.Require(players.GetGoodAmount(player, wood) == budget, "could not set wood budget");
                    var fields = new[] { "tool", "actor", "editor", "scale" }.Select(name =>
                        runtime.GetType().GetField(name, ConstructionInstance)).ToArray();
                    var saved = fields.Select(f => f.GetValue(runtime)).ToArray();
                    try
                    {
                        object[] values = { mapper, player, false, scale };
                        for (int i = 0; i < fields.Length; i++) fields[i].SetValue(runtime, values[i]);
                        var item = queue.GetType().GetGenericArguments()[0];
                        foreach (object cursor in tiles)
                            InvokeConstruction(queue, "Enqueue", NewConstruction(item, cursor, mapper));
                        InvokeConstruction(runtime, "Commit");
                        Runner.Require(((ICollection)queue).Count == 0, "area queue did not drain");
                    }
                    finally
                    {
                        InvokeConstruction(queue, "Clear");
                        for (int i = 0; i < fields.Length; i++) fields[i].SetValue(runtime, saved[i]);
                    }
                }
            }
            finally { MainControls.instance.StopAllPlacement(); }
            int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("settled area placement", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= start + 120);
            lock (HuntSteps.Engine())
            {
                int built = HovelCount(player) - before;
                int left = players.GetGoodAmount(player, wood);
                AcceptLog.Info($"AREA_BUDGET sites=3 wood={budget} built={built} remaining={left}");
                Runner.Require(built == 2 && left == 0, "wrong construction count or charge");
            }
        }

        private static IEnumerable<Wait> SelectConstructionFixtures(Step step)
        {
            RequireRole(host: true);
            var line = ConstructionFeature("PitchMoatLines.PitchMoatLinesFeature", "network");
            lock (Gate())
            {
                var origin = HostKeepPosition();
                var huts = FindPadMatching(origin, point => IsClearPad(point, false) && IsClearPad(SiblingPad(point), false));
                Runner.Require(huts.HasValue, "the current map has no two clear adjacent hut pads");
                buildingA = huts.GetValueOrDefault();
                var selectedMoat = FindMoatLine(origin, line);
                var selectedQuarry = FindQuarryBlock(origin);
                // The paired runner already relays three optional points. hutA is the hut anchor,
                // hutB is the quarry anchor, and the same value denotes missing natural geology.
                haveHuts = true;
                buildingB = selectedQuarry ?? buildingA;
                haveMoat = selectedMoat.HasValue;
                moat = selectedMoat.GetValueOrDefault();
            }
            LogFixture();
            yield break;
        }

        private static IEnumerable<Wait> QuarryBaseline(Step step)
        {
            quarryBalance = null;
            quarryPlanned = haveHuts && buildingA != buildingB;
            if (!quarryPlanned)
            {
                AcceptLog.Info("CONSTRUCTION_QUARRY_UNAVAILABLE no natural stone site in a reserved block passed the production quote");
                yield break;
            }
            var capture = new QuarryBaselineCapture(UiAcceptancePlugin.Missions.Current.SessionId, QuarryCost());
            Runner.Require(capture.Price.Any(debit => debit > 0), "the quarry must have a positive construction cost in the paid fixture");
            if (!quarryBaselineRegistered)
            {
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "construction-quarry-baseline",
                    SampleQuarryBaseline, out string reason), reason);
                quarryBaselineRegistered = true;
            }
            lock (Gate())
                AcceptLog.Info($"CONSTRUCTION_QUARRY_INITIAL stock={string.Join(",", QuarryStock())} " +
                    $"cost={string.Join(",", capture.Price)} incoming={DescribeQuarryIncoming()}");
            Volatile.Write(ref pendingQuarryBaseline, capture);
            try
            {
                yield return new Until($"the charged quarry materials remain unchanged for {QuarryQuietTicks} simulation ticks",
                    () => Volatile.Read(ref capture.Complete));
            }
            finally { Interlocked.CompareExchange(ref pendingQuarryBaseline, null, capture); }
            Runner.Require(UiAcceptancePlugin.Missions.Current?.SessionId == capture.Session,
                "the quarry baseline belongs to an earlier mission");
            quarryBalance = capture.Stock;
            quarryPrice = capture.Price;
            lock (Gate())
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var cursor in QuarryPoints(buildingB))
                    Runner.Require(tiles.GetTileBuildingId(tiles.GetTileId(cursor.X, cursor.Y)) == 0,
                        "quarry baseline already has a building at " + cursor);
                Runner.Require(quarryBalance.Zip(quarryPrice, (stock, debit) => debit <= 0 || stock >= debit).All(enough => enough),
                    "the host stock cannot pay for the quoted quarry");
                AcceptLog.Info($"CONSTRUCTION_QUARRY_BASELINE stock={string.Join(",", quarryBalance)} " +
                    $"cost={string.Join(",", quarryPrice)} incoming={DescribeQuarryIncoming()}");
            }
        }

        private static void SampleQuarryBaseline(int tick)
        {
            var capture = Volatile.Read(ref pendingQuarryBaseline);
            if (capture == null || Volatile.Read(ref capture.Complete)) return;
            if (UiAcceptancePlugin.LastContext?.SessionId != capture.Session)
            {
                Volatile.Write(ref capture.Complete, true);
                return;
            }
            var stock = QuarryStock();
            if (capture.Stock == null || !ChargedQuarryStockMatches(stock, capture.Stock, capture.Price, paid: false))
                capture.UnchangedTicks = 0;
            capture.Stock = stock;
            if (++capture.UnchangedTicks >= QuarryQuietTicks)
                Volatile.Write(ref capture.Complete, true);
        }

        private static IEnumerable<Wait> SubmitQuarries(Step step)
        {
            Runner.Require(quarryPlanned, "the natural stone fixture is unavailable");
            RequireRole(host: true);
            object network = QuarryNetwork();
            yield return new Until("the two peers proved quarry route readiness", () =>
                (bool)ReadConstruction(network, "IsReady"));
            lock (Gate())
            {
                Runner.Require(quarryBalance != null && ChargedQuarryStockMatches(QuarryStock(), quarryBalance, quarryPrice, paid: false),
                    "the host's charged materials changed between the settled quarry baseline and submission");
                object runtime = ConstructionFeature("AreaConstruction.AreaConstructionFeature", "runtime");
                Type tile = ConstructionType("AreaConstruction.Tile");
                Array block = QuarryBlock(tile, buildingB);
                Array sites = ConstructionTiles(tile, new[] { buildingB });
                Runner.Require(QuarryQuote(runtime, block, sites), "the natural stone site no longer passes the production quote");
                object[] submit = { UiAcceptancePlugin.Missions.Current.SessionId, ConstructionHost, block, sites, null };
                Runner.Require((bool)InvokeConstruction(network, "TrySubmit", submit),
                    "quarry block Chore was rejected: " + submit[4]);
                AcceptLog.Info($"CONSTRUCTION_QUARRY_SUBMITTED anchor={buildingB} sites={sites.Length}");
            }
            yield break;
        }

        private static IEnumerable<Wait> ExpectQuarries(Step step)
        {
            Runner.Require(quarryPlanned, "the natural stone fixture is unavailable");
            Runner.Require(quarryBalance != null, "the settled quarry stock baseline is unavailable");
            string evidence = null;
            var elapsed = Stopwatch.StartNew();
            bool pendingLogged = false;
            yield return new Until("one paid quarry with its own linked pile and three empty reservations", () =>
            {
                lock (Gate())
                {
                    if (TryQuarryEvidence(out evidence)) return true;
                    if (!pendingLogged && elapsed.ElapsedMilliseconds >= 2000)
                    {
                        pendingLogged = true;
                        AcceptLog.Info("CONSTRUCTION_QUARRY_PENDING " + DescribeQuarryEvidence());
                    }
                    return false;
                }
            });
            AcceptLog.Info("CONSTRUCTION_QUARRY_RESULT " + evidence);
        }

        private static IEnumerable<Wait> BuildDemolitionFixture(Step step)
        {
            RequireRole(host: true);
            Runner.Require(haveHuts, "the paired hut fixture has not been selected");
            foreach (var wait in BuildPauseHut(buildingA, ConstructionHost)) yield return wait;
            foreach (var wait in BuildPauseHut(SiblingPad(buildingA), ConstructionHost)) yield return wait;
        }

        private static IEnumerable<Wait> DemolitionBaseline(Step step)
        {
            yield return new Until("the same two host huts in the synchronized simulation", () =>
            {
                lock (Gate())
                {
                    var first = BuildingAt(buildingA);
                    var second = BuildingAt(SiblingPad(buildingA));
                    if (first.Owner != ConstructionHost || second.Owner != ConstructionHost ||
                        first.Global <= 0 || second.Global <= 0 || first.Global == second.Global) return false;
                    firstHutGlobal = first.Global;
                    secondHutGlobal = second.Global;
                    untouchedKeep = GamePlayerManagerAPI.Instance.GetPlayerKeepId(ConstructionHost);
                    return untouchedKeep > 0;
                }
            });
            AcceptLog.Info($"CONSTRUCTION_DEMOLITION_BASELINE huts={firstHutGlobal},{secondHutGlobal} keep={untouchedKeep}");
        }

        private static IEnumerable<Wait> SubmitDemolition(Step step)
        {
            RequireRole(host: true);
            object network = ConstructionFeature("AreaDemolition.AreaDemolitionFeature", "network");
            object runtime = ConstructionFeature("AreaDemolition.AreaDemolitionFeature", "runtime");
            object native = ReadConstruction(network, "native");
            Runner.Require((bool)ReadConstruction(runtime, "LocalEnabled"), "the host area demolition rectangle tool is disabled");
            yield return new Until("both peers proved area demolition readiness", () =>
                (string)ReadConstruction(network, "Status") == "Ready.");
            Type groupType = ConstructionType("AreaDemolition.TargetGroup");
            ushort buildingFilter = (ushort)(1 << Convert.ToInt32(Enum.Parse(groupType, "Buildings")));
            var selection = NewConstruction(ConstructionType("AreaDemolition.SelectionSpec"), buildingFilter, false, null);
            var preview = InvokeConstruction(native, "BeginPreviewPreparation", ConstructionHost, selection);
            object[] capture = { preview, 0L, false, null };
            yield return new Until("the production demolition snapshot", () =>
            {
                capture[1] = PreviewDeadline();
                return (bool)InvokeConstruction(native, "TryStepPreviewPreparation", capture) && (bool)capture[2];
            });
            var selected = ((IEnumerable)ReadConstruction(capture[3], "Roots")).Cast<object>()
                .Where(root => HutRectangleContains(root)).ToArray();
            uint[] expected = { (uint)firstHutGlobal, (uint)secondHutGlobal };
            Runner.Require(selected.Length == expected.Length &&
                selected.Select(root => (uint)ReadConstruction(root, "GlobalId")).OrderBy(id => id).SequenceEqual(expected.OrderBy(id => id)),
                "the production rectangle snapshot does not contain exactly the two fixture huts");
            Array roots = Array.CreateInstance(ConstructionType("AreaDemolition.DemolitionTarget"), selected.Length);
            for (int i = 0; i < selected.Length; i++) roots.SetValue(selected[i], i);
            var quote = InvokeConstruction(native, "BeginQuote", capture[3], roots, ConstructionHost, selection);
            object[] approved = { quote, selected.Length, 0L, false, null };
            yield return new Until("the two native-approved demolition closures", () =>
            {
                approved[2] = PreviewDeadline();
                return (bool)InvokeConstruction(native, "TryStepQuote", approved) && (bool)approved[3];
            });
            var freeze = ConstructionType("AreaDemolition.DemolitionPolicy").GetMethod("FreezeComponents", ConstructionStatic);
            Runner.Require(freeze != null, "the production demolition freeze contract changed");
            var frozen = (Array)freeze.Invoke(null, new[] { ReadConstruction(quote, "CompletedRoots") });
            Runner.Require(frozen.Length == selected.Length, "the fixture huts gained unplanned demolition dependencies");
            InvokeConstruction(network, "Submit", ConstructionHost, frozen);
            yield return new Until("identical demolition execution acknowledgements from both peers", () =>
                (string)ReadConstruction(network, "Status") == "Demolition completed.");
        }

        private static IEnumerable<Wait> ExpectDemolition(Step step)
        {
            yield return new Until("both selected huts gone and the unselected keep preserved", () =>
            {
                lock (Gate())
                    return firstHutGlobal > 0 && secondHutGlobal > 0 && BuildingAt(buildingA).Global == 0 &&
                        BuildingAt(SiblingPad(buildingA)).Global == 0 &&
                        GamePlayerManagerAPI.Instance.GetPlayerKeepId(ConstructionHost) == untouchedKeep;
            });
            AcceptLog.Info($"CONSTRUCTION_DEMOLITION_RESULT removed={firstHutGlobal},{secondHutGlobal} survivingKeep={untouchedKeep}");
        }

        private static IEnumerable<Wait> MoatBaseline(Step step)
        {
            lock (Gate())
                moatLinePlanned = haveMoat && MoatPoints(moat).All(point => TerrainMatches(point, dug: false, vacancy: true));
            Runner.Require(moatLinePlanned, "no production-quoted clear three-cell moat line is available");
            yield break;
        }

        private static IEnumerable<Wait> SubmitMoatLine(Step step)
        {
            Runner.Require(moatLinePlanned, "the production moat fixture is unavailable");
            RequireRole(host: true);
            var network = ConstructionFeature("PitchMoatLines.PitchMoatLinesFeature", "network");
            yield return new Until("the synchronized moat line production route", () =>
                (bool)ReadConstruction(network, "IsAvailable"));
            lock (Gate())
            {
                SelectConstructionMapper(eMappers.MAPPER_MOAT, () =>
                {
                    Array line = QuoteMoatLine(network, moat);
                    Runner.Require(line != null, "the three moat cells no longer pass the production quote");
                    object operation = ReadConstruction(ReadConstruction(network, "native"), "MoatOperation");
                    Runner.Require(operation.ToString() == "PlannedMoat", "the fixture requires planned moat placement");
                    object result = InvokeConstruction(network, "TrySubmit", operation, line, ConstructionHost);
                    Runner.Require(result.ToString() == "Submitted", "the planned moat line Chore was rejected: " + result);
                    return true;
                });
            }
        }

        private static IEnumerable<Wait> ExpectMoatLine(Step step)
        {
            Runner.Require(moatLinePlanned, "the production moat fixture is unavailable");
            string evidence = null;
            yield return new Until("exactly three new host-owned undug moat work orders", () =>
            {
                lock (Gate()) return TryMoatEvidence(out evidence);
            });
            AcceptLog.Info("CONSTRUCTION_MOAT_RESULT " + evidence);
        }

        private static bool HutRectangleContains(object root)
        {
            if ((int)ReadConstruction(root, "Owner") != ConstructionHost) return false;
            int x = (int)ReadConstruction(root, "X"), y = (int)ReadConstruction(root, "Y");
            return x >= buildingA.X - 3 && x <= SiblingPad(buildingA).X + 2 && Math.Abs(y - buildingA.Y) <= 3;
        }

        private static long PreviewDeadline() => Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;

        private static (int X, int Y)[] MoatPoints((int X, int Y) start) =>
            Enumerable.Range(0, MoatLength).Select(offset => (start.X + offset, start.Y)).ToArray();

        private static (int X, int Y)[] QuarryPoints((int X, int Y) start) =>
            new[] { start, (start.X + QuarryWidth, start.Y), (start.X, start.Y + QuarryWidth),
                (start.X + QuarryWidth, start.Y + QuarryWidth) };

        private static (int X, int Y)? FindMoatLine((int X, int Y) origin, object network)
        {
            if (!(bool)ReadConstruction(network, "NativeReady") ||
                !(bool)ConstructionFeature("PitchMoatLines.PitchMoatLinesFeature", "MultiplayerCompatible")) return null;
            return SelectConstructionMapper(eMappers.MAPPER_MOAT, () =>
                FindPadMatching(origin, point => MoatPoints(point).All(tile => TerrainMatches(tile, dug: false, vacancy: true)) &&
                    QuoteMoatLine(network, point) != null));
        }

        private static Array QuoteMoatLine(object network, (int X, int Y) first)
        {
            Type tile = ConstructionType("PitchMoatLines.LineTile");
            Type states = ConstructionType("PitchMoatLines.LineTileState");
            var linePolicy = ConstructionType("PitchMoatLines.LinePolicy");
            var getTiles = linePolicy.GetMethod("GetTiles", ConstructionStatic);
            Runner.Require(getTiles != null, "the production line interpolation contract changed");
            var line = Array.CreateInstance(tile, MoatLength);
            object count = getTiles.Invoke(null, new[]
            {
                NewConstruction(tile, first.X, first.Y), NewConstruction(tile, first.X + MoatLength - 1, first.Y), line
            });
            Runner.Require((int)count == line.Length, "the production line interpolation did not yield three cells");
            object[] quote = { (int)eMappers.MAPPER_MOAT, ConstructionHost, true, true, line, Array.CreateInstance(states, line.Length), null };
            object native = ReadConstruction(network, "native");
            return (bool)InvokeConstruction(native, "TryQuote", quote) &&
                (int)ReadConstruction(quote[6], "BuildableCount") == line.Length ? line : null;
        }

        private static unsafe bool TryMoatEvidence(out string evidence)
        {
            evidence = null;
            var tiles = GameTileManagerAPI.Instance;
            var ids = new HashSet<int>();
            foreach (var point in MoatPoints(moat))
            {
                int id = tiles.GetTileId(point.X, point.Y);
                var flags = tiles.GetTilePropertyFlag(id);
                if ((flags & (TilePropertyFlag.IsMoat | TilePropertyFlag.PlannedMoat)) != TilePropertyFlag.PlannedMoat ||
                    !tiles.TryGetMoatWorkTaskAtTile(point.X, point.Y, out var task) ||
                    task.Pointer->r_TileId != id || task.Pointer->r_OwnerPlayerId != ConstructionHost ||
                    task.Pointer->r_WorkType != MoatWorkType.DigPlannedMoat || task.Pointer->r_Progress != 0 ||
                    !ids.Add(tiles.GetMoatWorkTaskIndexLayer()[id])) return false;
            }
            evidence = $"owner={ConstructionHost} start={moat} planned={MoatLength} workOrders={string.Join(",", ids.OrderBy(id => id))}";
            return true;
        }

        private static (int X, int Y)? FindQuarryBlock((int X, int Y) origin)
        {
            if (!(bool)ConstructionFeature("AreaConstruction.AreaConstructionFeature", "LocalEnabled")) return null;
            object runtime = ConstructionFeature("AreaConstruction.AreaConstructionFeature", "runtime");
            if (!(bool)ReadConstruction(ReadConstruction(runtime, "quarry"), "IsIntact")) return null;
            Type tile = ConstructionType("AreaConstruction.Tile");
            return SelectConstructionMapper(eMappers.MAPPER_QUARRY, () =>
                FindPadMatching(origin, point =>
                {
                    if (Math.Abs(point.X - buildingA.X) < 20 && Math.Abs(point.Y - buildingA.Y) < 11) return false;
                    var positions = QuarryPoints(point);
                    if (!HasQuarryGeology(point) || positions.Skip(1).Any(HasQuarryGeology) ||
                        positions.Any(position => !GameTileManagerAPI.Instance.IsTileInsideMapBounds(position.X, position.Y))) return false;
                    return QuarryQuote(runtime, QuarryBlock(tile, point), ConstructionTiles(tile, new[] { point }),
                        mapperSelected: true);
                }));
        }

        private static bool HasQuarryGeology((int X, int Y) cursor)
        {
            var tiles = GameTileManagerAPI.Instance;
            int stoneCells = 0;
            for (int dy = -QuarryWidth / 2; dy < QuarryWidth / 2; dy++)
                for (int dx = -QuarryWidth / 2; dx < QuarryWidth / 2; dx++)
                {
                    int x = cursor.X + dx, y = cursor.Y + dy;
                    if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                    var flags = tiles.GetTilePropertyFlag(tiles.GetTileId(x, y));
                    if ((flags & TilePropertyFlag.HasStone) != 0) stoneCells++;
                }
            // The installed quarry material validator needs eight natural stone cells in each 6x6 footprint.
            return stoneCells >= 8;
        }

        private static Array QuarryBlock(Type tile, (int X, int Y) start)
        {
            Type listType = typeof(List<>).MakeGenericType(tile);
            var sites = (IList)Activator.CreateInstance(listType);
            var reserved = (IList)Activator.CreateInstance(listType);
            var fill = ConstructionType("AreaConstruction.QuarryLayout").GetMethod("Fill", ConstructionStatic);
            Runner.Require(fill != null && (bool)fill.Invoke(null, new[]
            {
                sites, reserved, NewConstruction(tile, start.X, start.Y),
                NewConstruction(tile, start.X + QuarryWidth, start.Y)
            }) && sites.Count == 2 && reserved.Count == 4,
                "the production quarry planner did not select a pair inside the four reserved sites");
            var result = Array.CreateInstance(tile, reserved.Count);
            reserved.CopyTo(result, 0);
            return result;
        }

        private static bool QuarryQuote(object runtime, Array block, Array sites, bool mapperSelected = false)
        {
            if (!mapperSelected)
                return SelectConstructionMapper(eMappers.MAPPER_QUARRY, () => QuarryQuote(runtime, block, sites, true));

            var tile = block.GetType().GetElementType();
            const eMappers mapper = eMappers.MAPPER_QUARRY;
            var native = ReadConstruction(runtime, "native");
            var quarry = ReadConstruction(runtime, "quarry");
            if (!(bool)InvokeConstruction(quarry, "RefreshBeforeBuild") ||
                !(bool)InvokeConstruction(native, "Begin", mapper, ConstructionHost, false)) return false;
            var layout = ConstructionType("AreaConstruction.QuarryLayout");
            var allowsPile = layout.GetMethod("AllowsPile", ConstructionStatic);
            Runner.Require(allowsPile != null, "the production quarry walkway contract changed");
            var piles = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tile));
            var filter = new Predicate<object>(candidate => (bool)allowsPile.Invoke(null, new[] { candidate, block, piles }));
            var predicate = typeof(PairedResyncSteps).GetMethod(nameof(QuarryPileFilter), ConstructionStatic)
                .MakeGenericMethod(tile).Invoke(null, new object[] { filter });
            foreach (object site in sites)
            {
                object[] choose = { ConstructionHost, site, predicate, null };
                object[] reserve = { mapper, ConstructionHost, false, site, QuarryWidth, 0 };
                if (!(bool)InvokeConstruction(quarry, "TryChoose", choose) ||
                    !(bool)InvokeConstruction(native, "ReserveVisual", reserve)) return false;
                piles.Add(choose[3]);
            }
            return true;
        }

        private static Predicate<T> QuarryPileFilter<T>(Predicate<object> filter) => item => filter(item);

        private static unsafe bool TryQuarryEvidence(out string evidence)
        {
            evidence = null;
            var tiles = GameTileManagerAPI.Instance;
            int id = tiles.GetTileBuildingId(tiles.GetTileId(buildingB.X, buildingB.Y));
            if (!BuildingAccess.TryGetById(id, out GameBuilding* quarry, out _) ||
                quarry->r_BuildingType != eStructs.STRUCT_QUARRY || quarry->r_PlayerIdOwner != ConstructionHost ||
                quarry->r_AliveState != AliveState.IsAlive) return false;
            int pileId = quarry->r_StoneQuarry_StockPileBuildingId;
            if (!BuildingAccess.TryGetById(pileId, out GameBuilding* pile, out _) ||
                pile->r_BuildingType != eStructs.STRUCT_QUARRYPILE || pile->r_PlayerIdOwner != ConstructionHost ||
                pile->r_AliveState != AliveState.IsAlive) return false;
            foreach (var unused in QuarryPoints(buildingB).Skip(1))
                if (tiles.GetTileBuildingId(tiles.GetTileId(unused.X, unused.Y)) != 0) return false;
            var actual = QuarryStock();
            if (!ChargedQuarryStockMatches(actual, quarryBalance, quarryPrice, paid: true)) return false;
            evidence = $"owner={ConstructionHost} quarry={id}/{quarry->r_GlobalId} pile={pileId}/{pile->r_GlobalId} reservedEmpty=3 " +
                $"stockAfter={string.Join(",", actual)}";
            return true;
        }

        private static unsafe string DescribeQuarryEvidence()
        {
            var tiles = GameTileManagerAPI.Instance;
            var positions = QuarryPoints(buildingB);
            var buildings = positions.Select(point => tiles.GetTileBuildingId(tiles.GetTileId(point.X, point.Y))).ToArray();
            int id = buildings[0];
            string quarry = "absent", pile = "absent";
            if (BuildingAccess.TryGetById(id, out GameBuilding* root, out _))
            {
                quarry = $"{root->r_BuildingType}/{root->r_PlayerIdOwner}/{root->r_AliveState}/{root->r_GlobalId}";
                int pileId = root->r_StoneQuarry_StockPileBuildingId;
                if (BuildingAccess.TryGetById(pileId, out GameBuilding* linked, out _))
                    pile = $"{pileId}/{linked->r_BuildingType}/{linked->r_PlayerIdOwner}/{linked->r_AliveState}/{linked->r_GlobalId}";
            }
            var expected = quarryBalance.Zip(quarryPrice, (stock, debit) => debit > 0
                ? (stock - debit).ToString(CultureInfo.InvariantCulture) : "-");
            return $"anchor={buildingB} structures={string.Join(",", buildings)} quarry={quarry} pile={pile} " +
                $"stock={string.Join(",", QuarryStock())} expected={string.Join(",", expected)} incoming={DescribeQuarryIncoming()}";
        }

        private static T SelectConstructionMapper<T>(eMappers mapper, Func<T> selected)
        {
            int nativeMapper = (int)mapper;
            if (EngineInterface.StartMapperItem(nativeMapper) != nativeMapper) return default;
            try { return selected(); }
            finally { EngineInterface.StartMapperItem(0); }
        }

        private static object QuarryNetwork() =>
            ReadConstruction(ConstructionFeature("AreaConstruction.AreaConstructionFeature", "runtime"), "quarryNetwork");

        private static long[] QuarryStock() =>
            QuarryMaterials.Select(good => (long)GamePlayerManagerAPI.Instance.GetGoodAmount(ConstructionHost, good)).ToArray();

        private static bool ChargedQuarryStockMatches(long[] actual, long[] baseline, long[] price, bool paid)
        {
            for (int i = 0; i < price.Length; i++)
                if (price[i] > 0 && actual[i] != baseline[i] - (paid ? price[i] : 0)) return false;
            return true;
        }

        private static unsafe string DescribeQuarryIncoming()
        {
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(ConstructionHost, out GamePlayerResources* resources))
                return "unavailable";
            return string.Join(",", new[] { resources->r_incomingWoodPlanks, resources->r_incomingStoneBlocks,
                resources->r_incomingIronIngots, resources->r_incomingPitchRaw, resources->r_incomingGold });
        }

        private static long[] QuarryCost()
        {
            var target = ConstructionCostTarget.FromStructure(eStructs.STRUCT_QUARRY);
            Runner.Require(ConstructionCosts.TryGetCurrent(target, out var cost, out string reason), reason);
            return QuarryMaterials.Select(good => (long)cost.GetAmount(good)).ToArray();
        }

        private sealed class QuarryBaselineCapture
        {
            internal readonly long Session;
            internal readonly long[] Price;
            internal long[] Stock;
            internal int UnchangedTicks;
            internal bool Complete;

            internal QuarryBaselineCapture(long session, long[] price)
            {
                Session = session;
                Price = price;
            }
        }

        private const BindingFlags ConstructionStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags ConstructionInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static Type ConstructionType(string name) =>
            GameSteps.FindType("BugfixesAndQoL." + name) ?? throw new StepFailure("unknown construction contract " + name);

        private static object ConstructionFeature(string feature, string member) =>
            GameSteps.Read(ConstructionType(feature), null, member, BindingFlags.Static)
                ?? throw new StepFailure("construction feature has no " + member);

        private static object ReadConstruction(object owner, string member) =>
            GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);

        private static object InvokeConstruction(object owner, string name, params object[] args) =>
            (owner.GetType().GetMethod(name, ConstructionInstance) ?? throw new StepFailure("unknown construction operation " + name))
                .Invoke(owner, args);

        private static object NewConstruction(Type type, params object[] args) =>
            Activator.CreateInstance(type, ConstructionInstance, null, args, CultureInfo.InvariantCulture);

        private static Array ConstructionTiles(Type tile, (int X, int Y)[] points)
        {
            Array result = Array.CreateInstance(tile, points.Length);
            for (int i = 0; i < points.Length; i++) result.SetValue(NewConstruction(tile, points[i].X, points[i].Y), i);
            return result;
        }
    }
}
