using APIShared;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace UiAcceptance
{
    // TRP-01 recruit and rally-point parts (Pathfinding/Anforderungen.md): EnableRallyTerrainSlowdownFix,
    // EnableFastRecruitRallyMovement and EnableAssemblyPointPlacementFix. Real European barracks recruits
    // (HUD command ButtonCreateTroopCommand "CHIMP_TYPE_ARCHER", the same entry as the barracks button) walk to a
    // rally flag that is set through the barracks HUD flag button ("MAPPER_PLACE_ASSEMBLY_POINT1") and an engine
    // map click. The flag lies at the end of a fixed corridor with a swamp band and a ford band (tile flags set by
    // the test on dry, level land). Every observation is a per-tick dwell time per tile; an explicitly ordered
    // Archer on the same corridor is the positive control for the terrain fixture and the walking-pace reference.
    //
    // Native contracts (CrusaderDE.dll FBCB9319, audit 2026-12-12, see the PATHFINDING_RALLY notes in the report):
    // - Chore handler 0x19AF0 stores the European rally flag of category c (0..6, mapper 332+c) as two signed
    //   shorts X,Y at player resources +0x22E0 + c*4 (0x379D0B0 + player*0x583C; resource record base
    //   0x366C210+0x1343FC). Gold +0x50C and Bows +0x514 of the same record match the Extender fields, which
    //   confirms the base. Clicking an own barracks clears the flag.
    // - Placement 0x90CD0 rejects a European flag at 0x929D5 unless the clicked tile is reachable (0xE2610);
    //   AssemblyPointPlacementPatch removes exactly that rejection.
    // - 0xBED20 sends a European recruit to the first free tile of a 49-entry spiral around the flag that has a
    //   reachable path component; without one it returns 0 (no rally move).
    // - 0x19B260 adds +3/+4/+6 (swamp/moat flags 0x20000000/0x40000000) or +2 (ford 0x00200000) to the effective
    //   delay; AI state 105 (rally walk) handlers reset it before use in Vanilla (RALLY_TERRAIN_SLOWDOWN.md).
    internal static partial class PathfindingHoverSteps
    {
        private const string RallySettingsPath = "Pathfinding.PathfindingPlugin::processRoot.Settings";
        private const int RallyAiState = 105;
        private const int RallyEuropeanFlagOffset = 0x22E0;
        private const int RallyArcherCategory = 0;
        private const int RallyCorridorStart = 4, RallySwampFrom = 10, RallyFordFrom = 20, RallyBandRows = 5;
        private const int RallyFlagAt = 30, RallyHalfWidth = 9, RallyFlatHalfWidth = 3;
        private const TilePropertyFlag RallyBlockingFlags = TilePropertyFlag.Sea | TilePropertyFlag.GoodsyardRelated |
            TilePropertyFlag.IsFarm | TilePropertyFlag.PitchTrap | TilePropertyFlag.RealityEdge | TilePropertyFlag.MapBorder |
            TilePropertyFlag.ImpassableEdge | TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedLow | TilePropertyFlag.IsBuilding |
            TilePropertyFlag.IsStairs | TilePropertyFlag.IsTree | TilePropertyFlag.PlannedMoat | TilePropertyFlag.IsLowWall |
            TilePropertyFlag.HasStone | TilePropertyFlag.HasIron | TilePropertyFlag.River | TilePropertyFlag.Ford |
            TilePropertyFlag.CrenelatedHigh | TilePropertyFlag.IsWheat | TilePropertyFlag.IsHops | TilePropertyFlag.IsAppleFarm |
            TilePropertyFlag.IsFarmFence | TilePropertyFlag.IsElevated | TilePropertyFlag.IsSwamp | TilePropertyFlag.IsMoat;

        private static RallyFixture rally;

        private sealed class RallyFixture
        {
            internal long Session;
            internal (int X, int Y) Origin, Axis, Flag;
            internal readonly Dictionary<int, TilePropertyFlag> Added = new Dictionary<int, TilePropertyFlag>();
            internal readonly HashSet<(int X, int Y)> Swamp = new HashSet<(int X, int Y)>(), Ford = new HashSet<(int X, int Y)>();
            internal int Barracks, Region, RingInterior;
            internal RallyStats Control;

            internal int Along((int X, int Y) p) => (p.X - Origin.X) * Axis.X + (p.Y - Origin.Y) * Axis.Y;
            internal int Across((int X, int Y) p) => -(p.X - Origin.X) * Axis.Y + (p.Y - Origin.Y) * Axis.X;
            internal (int X, int Y) At(int along, int across) =>
                (Origin.X + along * Axis.X - across * Axis.Y, Origin.Y + along * Axis.Y + across * Axis.X);
        }

        private struct RallyStep
        {
            internal (int X, int Y) From, To;
            internal int Dwell;
            internal bool AllRally;
        }

        private sealed class RallyStats
        {
            internal double Dry, Swamp, Ford;
            internal int DryCount, SwampCount, FordCount;
            internal string Kind;
            // Level orthogonal dry steps, independent of Kind: the pace comparison never mixes step kinds.
            internal double OrthDry;
            internal int OrthDryCount;
            internal double SwampRatio => Swamp / Dry;
            internal double FordRatio => Ford / Dry;
            public override string ToString() =>
                $"kind={Kind} dry={Dry:F2}/{DryCount} swamp={Swamp:F2}/{SwampCount} ford={Ford:F2}/{FordCount} " +
                $"swampRatio={SwampRatio:F3} fordRatio={FordRatio:F3} orthDry={OrthDry:F2}/{OrthDryCount}";
        }

        private static void RegisterRallyRecruitSteps()
        {
            Runner.Register("PathfindingRally.Prepare", RallyPrepare);
            Runner.Register("PathfindingRally.PlaceFlag", RallyPlaceFlag);
            Runner.Register("PathfindingRally.Control", RallyControl);
            Runner.Register("PathfindingRally.Recruit", RallyRecruit);
            Runner.Register("PathfindingRally.UnreachableRecruit", RallyUnreachableRecruit);
            Runner.Register("PathfindingRally.Cleanup", RallyCleanup);
        }

        // ---------- settings ----------

        private static bool RallySetting(string name)
        {
            object model = GameSteps.ResolveStatic(RallySettingsPath);
            object value = model.GetType().GetProperty(name)?.GetValue(model, null);
            Runner.Require(value is bool, $"Pathfinding setting {name} is unavailable");
            return (bool)value;
        }

        // "name=on|off" arguments name the switch state the scenario configured before the match;
        // the effective value must match so a misconfigured match cannot silently change the expectation.
        private static bool RallyExpect(Step step, string key, string setting)
        {
            string arg = step.Args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase));
            Runner.Require(arg != null, $"argument {key}=on|off is missing");
            string value = arg.Substring(key.Length + 1);
            Runner.Require(value == "on" || value == "off", $"argument {arg} must be on or off");
            bool expected = value == "on";
            bool effective = RallySetting("EnableMod") && RallySetting(setting);
            Runner.Require(effective == expected, $"effective {setting}={effective} but the scenario expects {value}");
            return expected;
        }

        // ---------- fixture ----------

        private static IEnumerable<Wait> RallyPrepare(Step step)
        {
            RequireCursorLayout();
            long session = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            if (rally != null && rally.Session == session) RestoreRallyTiles(rally);
            rally = null;
            owner = HuntSteps.Local();
            var fixture = new RallyFixture { Session = session };
            lock (HuntSteps.Engine()) PrepareRallyEconomy(fixture);
            // Peasants spawned above need their first native update before they count as available.
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("spawned Peasants were initialized", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 10);
            lock (HuntSteps.Engine())
            {
                int peasants = CountRallyPeasants(owner);
                Runner.Require(peasants >= 2, $"only {peasants} free Peasants of player {owner} are available for recruiting");
                FindRallyCorridor(fixture);
                MarkRallyBands(fixture);
            }
            rally = fixture;
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(fixture.At(RallySwampFrom, 0).X, fixture.At(RallySwampFrom, 0).Y));
            AcceptLog.Info($"PATHFINDING_RALLY_FIXTURE owner={owner} origin={fixture.Origin} axis={fixture.Axis} flag={fixture.Flag} " +
                $"swampRows={RallySwampFrom}..{RallySwampFrom + RallyBandRows - 1} fordRows={RallyFordFrom}..{RallyFordFrom + RallyBandRows - 1} " +
                $"halfWidth={RallyHalfWidth} region={fixture.Region} ringInterior={fixture.RingInterior} barracks={fixture.Barracks} " +
                $"swampTiles={fixture.Swamp.Count} fordTiles={fixture.Ford.Count} peasants={CountRallyPeasants(owner)} " +
                $"gold={GamePlayerManagerAPI.Instance.GetPlayerGold(owner)} bows={GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_BOWS)}");
            yield return new Delay(300);
            GameSteps.CaptureScreenshot("rally-corridor");
        }

        private static unsafe void PrepareRallyEconomy(RallyFixture fixture)
        {
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            // The ring of PathfindingRegression.ClosedWallNearOwnKeep (same match) is the unreachable flag target.
            int inside = RegressionRegion(wallCenter), outside = RegressionRegion((west - 2, wallCenter.Y));
            Runner.Require(wallCenter != default && inside > 0 && outside > 0 && inside != outside,
                $"the closed wall ring of this match is missing (inside={inside} outside={outside}); run ClosedWallNearOwnKeep first");
            fixture.RingInterior = inside;
            var keep = players.GetPlayerKeepPosition(owner);
            if (!HuntSteps.TryFindBuilding(owner, eStructs.STRUCT_BARRACKS_STONE, out _, out _))
                Runner.Require(HuntSteps.Place(owner, keep.X, keep.Y, eMappers.MAPPER_BARRACKS_STONE, eStructs.STRUCT_BARRACKS_STONE, 10, out _, out _),
                    "no free barracks site near the own Keep");
            if (!HuntSteps.TryFindBuilding(owner, eStructs.STRUCT_ARMOURY, out _, out _))
                Runner.Require(HuntSteps.Place(owner, keep.X, keep.Y, eMappers.MAPPER_ARMOURY, eStructs.STRUCT_ARMOURY, 12, out _, out _),
                    "no free armoury site near the own Keep");
            Runner.Require(players.TryGetPlayerResourcesById(owner, out GamePlayerResources* resources) && resources != null,
                "player resources unavailable");
            fixture.Barracks = (int)resources->r_EuroMercPostId;
            Runner.Require(players.SetPlayerGold(owner, 5000) && players.GetPlayerGold(owner) == 5000, "could not set the recruiting gold");
            int bows = players.GetGoodAmount(owner, eGoods.STORED_BOWS);
            if (bows < 10) players.TryAddGood(owner, eGoods.STORED_BOWS, 10 - bows);
            Runner.Require(players.GetGoodAmount(owner, eGoods.STORED_BOWS) >= 6,
                $"the armoury did not accept bows ({players.GetGoodAmount(owner, eGoods.STORED_BOWS)})");
            // 0x190CA0 recruits the first living own Peasant that is not employed or transforming.
            Runner.Require(HuntSteps.TryFindBuilding(owner, eStructs.STRUCT_CAMPGROUND, out int campX, out int campY), "no own campfire");
            for (int spawned = 0, attempt = 0; CountRallyPeasants(owner) + spawned < 4 && attempt < 40; attempt++)
            {
                var tile = (X: campX - 3 + attempt % 7, Y: campY - 3 + attempt / 7);
                if (!IsFreeGround(tile.X, tile.Y)) continue;
                long id = GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, tile.X, tile.Y,
                    tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)), eChimps.CHIMP_TYPE_PEASANT);
                if (id > 0) spawned++;
            }
            fixture.Origin = (campX, campY);
        }

        private static unsafe int CountRallyPeasants(int player)
        {
            int count = 0;
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                int state = unit->r_AIState;
                if (unit->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && unit->r_ControllableForPlayerId == player &&
                    UnitAccess.IsReallyAlive(unit) && state != 4 && state != 5 && state != 106 && state != 109) count++;
            }
            return count;
        }

        private static bool RallyGround((int X, int Y) p)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(p.X, p.Y)) return false;
            int id = tiles.GetTileId(p.X, p.Y);
            var flags = tiles.GetTilePropertyFlag(id);
            return tiles.GetTileBuildingId(id) == 0 && (flags & TilePropertyFlag.IsLand) != 0 && (flags & RallyBlockingFlags) == 0;
        }

        // Path component holding most free own Peasants: the component the recruits start in.
        private static unsafe int RallyPeasantRegion(int player)
        {
            var regions = new Dictionary<int, int>();
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit->r_UnitChimp != eChimps.CHIMP_TYPE_PEASANT || unit->r_ControllableForPlayerId != player ||
                    !UnitAccess.IsReallyAlive(unit)) continue;
                int region = RegressionRegion((unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY));
                if (region > 0) regions[region] = regions.TryGetValue(region, out int n) ? n + 1 : 1;
            }
            return regions.Count == 0 ? 0 : regions.OrderByDescending(r => r.Value).First().Key;
        }

        // Fixed corridor from the own campfire (where Vanilla's free Peasants wait): dry, building-free land, a
        // level centre strip, outside the wall ring and in the same path component as the Peasants. The recruit
        // starts near the campfire (|lateral| <= 4 + spread) and walks along the axis, so it crosses both bands.
        private static void FindRallyCorridor(RallyFixture fixture)
        {
            var tiles = GameTileManagerAPI.Instance;
            var camp = fixture.Origin;
            int peasantRegion = RallyPeasantRegion(owner);
            var candidates = new List<string>();
            int blocked = 0;
            foreach (var axis in new[] { (X: 1, Y: 0), (X: -1, Y: 0), (X: 0, Y: 1), (X: 0, Y: -1) })
            foreach (int shift in new[] { 0, 4, -4 })
            {
                var probe = new RallyFixture { Axis = axis };
                probe.Origin = (camp.X - shift * axis.Y, camp.Y + shift * axis.X);
                var cells = Enumerable.Range(RallyCorridorStart, RallyFlagAt + 4 - RallyCorridorStart)
                    .SelectMany(a => Enumerable.Range(-RallyHalfWidth, 2 * RallyHalfWidth + 1).Select(l => probe.At(a, l))).ToList();
                if (!cells.All(RallyGround)) { blocked++; continue; }
                int minX = cells.Min(c => c.X) - 3, maxX = cells.Max(c => c.X) + 3, minY = cells.Min(c => c.Y) - 3, maxY = cells.Max(c => c.Y) + 3;
                if (!(maxX < west - 3 || minX > east + 3 || maxY < north - 3 || minY > south + 3)) continue;
                int height = tiles.GetTileHeight(tiles.GetTileId(probe.At(RallyCorridorStart, 0).X, probe.At(RallyCorridorStart, 0).Y));
                bool level = Enumerable.Range(RallyCorridorStart, RallyFlagAt + 1 - RallyCorridorStart).All(a =>
                    Enumerable.Range(-RallyFlatHalfWidth, 2 * RallyFlatHalfWidth + 1).All(l =>
                        tiles.GetTileHeight(tiles.GetTileId(probe.At(a, l).X, probe.At(a, l).Y)) == height));
                int region = RegressionRegion(probe.At(RallyCorridorStart, 0));
                candidates.Add($"axis={axis} shift={shift} level={level} region={region}");
                if (!level || region <= 0 || region != peasantRegion || RegressionRegion(probe.At(RallyFlagAt, 0)) != region) continue;
                fixture.Axis = axis;
                fixture.Origin = probe.Origin;
                fixture.Flag = probe.At(RallyFlagAt, 0);
                fixture.Region = region;
                return;
            }
            throw new StepFailure($"no free level rally corridor from the campfire {camp} (peasantRegion={peasantRegion}, " +
                $"ring={west},{north}..{east},{south}, blocked={blocked}); free candidates: {string.Join(" | ", candidates)}");
        }

        private static void MarkRallyBands(RallyFixture fixture)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int a = 0; a < RallyBandRows; a++)
            for (int l = -RallyHalfWidth; l <= RallyHalfWidth; l++)
            {
                foreach (var (along, flag, set) in new[] { (RallySwampFrom + a, TilePropertyFlag.IsSwamp, fixture.Swamp),
                    (RallyFordFrom + a, TilePropertyFlag.Ford, fixture.Ford) })
                {
                    var p = fixture.At(along, l);
                    int id = tiles.GetTileId(p.X, p.Y);
                    tiles.AddTilePropertyFlag(id, flag);
                    Runner.Require((tiles.GetTilePropertyFlag(id) & flag) != 0, $"tile {p} did not keep the {flag} flag");
                    fixture.Added[id] = flag;
                    set.Add(p);
                }
            }
        }

        private static void RestoreRallyTiles(RallyFixture fixture)
        {
            lock (HuntSteps.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var added in fixture.Added) tiles.RemoveTilePropertyFlag(added.Key, added.Value);
                fixture.Added.Clear();
            }
        }

        private static IEnumerable<Wait> RallyCleanup(Step step)
        {
            long session = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            if (EditorDirector.instance != null && MainControls.instance?.CurrentAction == 5) EditorDirector.instance.CancelPlacement();
            if (rally != null && rally.Session == session)
            {
                RestoreRallyTiles(rally);
                AcceptLog.Info($"PATHFINDING_RALLY_CLEANUP restored band tiles; flag={ReadRallyFlag(owner)}");
            }
            rally = null;
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
        }

        private static RallyFixture RequireRally()
        {
            Runner.Require(rally != null && rally.Session == Interlocked.Read(ref UiAcceptancePlugin.StartedSession),
                "PathfindingRally.Prepare did not run in this match");
            return rally;
        }

        // ---------- flag placement ----------

        private static unsafe (int X, int Y) ReadRallyFlag(int player)
        {
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null)
                throw new StepFailure("player resources unavailable for the rally flag");
            short* slot = (short*)((byte*)resources + RallyEuropeanFlagOffset + RallyArcherCategory * 4);
            return (slot[0], slot[1]);
        }

        private static unsafe string ReadRallyFlags(int player)
        {
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null)
                return "unavailable";
            short* slots = (short*)((byte*)resources + RallyEuropeanFlagOffset);
            return string.Join(",", Enumerable.Range(0, 7).Select(c => $"{c}:({slots[2 * c]},{slots[2 * c + 1]})"));
        }

        // args: corridor|ring, then accepted|rejected. A ring target (unreachable interior of the closed wall)
        // is accepted exactly when EnableAssemblyPointPlacementFix is effective.
        private static IEnumerable<Wait> RallyPlaceFlag(Step step)
        {
            var fixture = RequireRally();
            string kind = step.Arg(0);
            string expectation = step.Arg(1);
            Runner.Require(kind == "corridor" || kind == "ring", "PlaceFlag expects corridor|ring");
            Runner.Require(expectation == "accepted" || expectation == "rejected", "PlaceFlag expects accepted|rejected");
            bool accept = expectation == "accepted";
            bool fix = RallySetting("EnableMod") && RallySetting("EnableAssemblyPointPlacementFix");
            if (kind == "ring")
                Runner.Require(accept == fix, $"ring placement expectation {expectation} contradicts EnableAssemblyPointPlacementFix={fix}");
            var target = kind == "corridor" ? fixture.Flag : wallCenter;
            int region;
            lock (HuntSteps.Engine())
            {
                region = RegressionRegion(target);
                Runner.Require(kind == "corridor" ? region == fixture.Region : region == fixture.RingInterior && region != fixture.Region,
                    $"{kind} flag target {target} has path component {region} (corridor={fixture.Region}, ring={fixture.RingInterior})");
            }
            var before = ReadRallyFlag(owner);
            Runner.Require(before != target, $"the flag already stands at {target}");
            var view = MainViewModel.Instance;
            Runner.Require(view?.ButtonCreateTroopCommand != null, "the barracks HUD command is unavailable");
            int mapper = (int)Enums.eMappers.MAPPER_PLACE_ASSEMBLY_POINT1;
            try
            {
                // The barracks HUD flag button: ButtonCreateTroop -> placeBuildingInteraction -> StartMapperItem.
                view.ButtonCreateTroopCommand.Execute("MAPPER_PLACE_ASSEMBLY_POINT1");
                // placeBuilding sets CurrentSubAction only for a positive StartMapperItem result; it is logged.
                yield return new Until("the archer rally flag placement mode is active", () => MainControls.instance.CurrentAction == 5);
                int subAction = MainControls.instance.CurrentSubAction;
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
                lock (HuntSteps.Engine()) InputSteps.HoverBuilding(target.X, target.Y, mapper, owner);
                int hoverTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the flag preview was evaluated", () =>
                    InputSteps.BuildingHoverCalls >= 3 && Volatile.Read(ref UiAcceptancePlugin.Ticks) >= hoverTick + 3);
                int previewStatus = InputSteps.BuildingHoverStatus, previewCalls = InputSteps.BuildingHoverCalls;
                lock (HuntSteps.Engine()) InputSteps.ClearHoverTile();
                foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y)) yield return wait;
                int clickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                if (accept)
                    yield return new Until("the native rally flag moved to the clicked tile", () =>
                    {
                        if (ReadRallyFlag(owner) == target) return true;
                        Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < clickTick + 120,
                            $"the flag stayed at {ReadRallyFlag(owner)} 120 ticks after the click on {target}; slots={ReadRallyFlags(owner)}");
                        return false;
                    });
                else
                    yield return new Until("120 ticks after the rejected click", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= clickTick + 120);
                var after = ReadRallyFlag(owner);
                GameSteps.CaptureScreenshot($"rally-flag-{kind}-{expectation}");
                AcceptLog.Info($"PATHFINDING_RALLY_PLACEMENT kind={kind} target={target} region={region} expected={expectation} " +
                    $"placementFix={fix} before={before} after={after} mode=5/{subAction} mapper={mapper} previewStatus=0x{previewStatus:X} previewCalls={previewCalls} " +
                    $"slots={ReadRallyFlags(owner)}");
                Runner.Require(accept ? after == target : after == before,
                    $"{kind} flag: expected {expectation}, flag moved {before} -> {after}");
            }
            finally
            {
                lock (HuntSteps.Engine()) InputSteps.ClearHoverTile();
                if (MainControls.instance?.CurrentAction == 5) EditorDirector.instance.CancelPlacement();
            }
            yield return new Until("the placement mode was left", () => MainControls.instance.CurrentAction != 5);
        }

        // ---------- per-tick dwell trace ----------

        private sealed unsafe class RallyTrace : IDisposable
        {
            private readonly object gate = new object();
            private readonly int id;
            private readonly uint global;
            private readonly bool rallyOnly;
            private readonly GameTimeManagerAPI time = GameTimeManagerAPI.Instance;
            private readonly List<RallyStep> steps = new List<RallyStep>();
            private readonly SortedSet<int> states = new SortedSet<int>();
            private (int X, int Y) last = (-1, -1), position, rallyTarget;
            private int ticks, enterTick = -1, rallyTicks, maxRallyBonus = -1, firstRallyTick = -1, lastState = -1, sinceRallyEnd;
            private int maxRallyDelay = -1, minRallyBaseDelay = int.MaxValue;
            private bool dwellAllRally, lost, typeReady;
            private int disposed;

            internal RallyTrace(int id, uint global, bool rallyOnly)
            {
                this.id = id;
                this.global = global;
                this.rallyOnly = rallyOnly;
                time.OnTick += OnTick;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) == 0) time.OnTick -= OnTick;
            }

            private void OnTick(int nativeTick)
            {
                if (Volatile.Read(ref disposed) != 0) return;
                lock (gate)
                {
                    ticks++;
                    if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global)
                    {
                        lost = true;
                        return;
                    }
                    // Life 4 is the transient recruit transformation (RECRUIT_TRANSFORMATION.md); no step yet.
                    if (unit->r_AliveState != AliveState.IsAlive) return;
                    typeReady = unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER;
                    int state = unit->r_AIState;
                    states.Add(state);
                    lastState = state;
                    bool inRally = state == RallyAiState;
                    if (inRally)
                    {
                        rallyTicks++;
                        sinceRallyEnd = 0;
                        maxRallyBonus = Math.Max(maxRallyBonus, unit->r_SpeedBonus);
                        maxRallyDelay = Math.Max(maxRallyDelay, unit->r_CurrentSpeed2);
                        minRallyBaseDelay = Math.Min(minRallyBaseDelay, unit->r_CurrentSpeed);
                        if (firstRallyTick < 0)
                        {
                            firstRallyTick = ticks;
                            rallyTarget = (unit->r_TargetTilePositionX, unit->r_TargetTilePositionY);
                        }
                    }
                    else if (firstRallyTick >= 0) sinceRallyEnd++;
                    var tile = ((int)unit->r_CurrentTilePositionX, (int)unit->r_CurrentTilePositionY);
                    position = tile;
                    if (rallyOnly && !inRally)
                    {
                        // Only whole dwells in the rally walk count for a recruit.
                        enterTick = -1;
                        last = tile;
                        return;
                    }
                    if (tile != last)
                    {
                        if (enterTick >= 0)
                            steps.Add(new RallyStep { From = last, To = tile, Dwell = ticks - enterTick, AllRally = dwellAllRally });
                        // The first observed tile was not entered by a step (spawn or transformation spot): no dwell.
                        enterTick = last.X < 0 ? -1 : ticks;
                        last = tile;
                        dwellAllRally = inRally;
                    }
                    else dwellAllRally &= inRally;
                }
            }

            internal (bool Lost, bool TypeReady, int State, (int X, int Y) Position, int FirstRallyTick, int SinceRallyEnd, int Ticks) Snapshot()
            {
                lock (gate) return (lost, typeReady, lastState, position, firstRallyTick, sinceRallyEnd, ticks);
            }

            internal List<RallyStep> Steps() { lock (gate) return steps.ToList(); }

            internal string Describe()
            {
                lock (gate)
                    return $"unit={id}/{global} ticks={ticks} rallyTicks={rallyTicks} firstRally={firstRallyTick} rallyTarget={rallyTarget} " +
                        $"maxRallyBonus={maxRallyBonus} maxRallyDelay={maxRallyDelay} minRallyBaseDelay={(minRallyBaseDelay == int.MaxValue ? -1 : minRallyBaseDelay)} " +
                        $"states=[{string.Join(",", states)}] position={position} steps={steps.Count} lost={lost}";
            }

            internal int MaxRallyBonus { get { lock (gate) return maxRallyBonus; } }
            internal (int X, int Y) RallyTarget { get { lock (gate) return rallyTarget; } }
        }

        private enum RallyBand { None, Dry, Swamp, Ford }

        private static RallyBand ClassifyRallyTile(RallyFixture fixture, (int X, int Y) tile)
        {
            if (Math.Abs(fixture.Across(tile)) > RallyHalfWidth) return RallyBand.None;
            if (fixture.Swamp.Contains(tile)) return RallyBand.Swamp;
            if (fixture.Ford.Contains(tile)) return RallyBand.Ford;
            int a = fixture.Along(tile);
            // Dry reference rows: before the swamp, and after the residual swamp (3 steps) and ford (2 steps) decay
            // of 0x19B260's counter at unit +0x6C8.
            bool dry = a >= RallyCorridorStart && a < RallySwampFrom ||
                a >= RallySwampFrom + RallyBandRows + 3 && a < RallyFordFrom ||
                a >= RallyFordFrom + RallyBandRows + 2 && a < RallyFlagAt;
            return dry ? RallyBand.Dry : RallyBand.None;
        }

        private static RallyStats AnalyzeRally(RallyFixture fixture, List<RallyStep> steps, bool rallyOnly, string label)
        {
            var tiles = GameTileManagerAPI.Instance;
            var samples = new List<(RallyBand Band, bool Orth, int Dwell)>();
            lock (HuntSteps.Engine())
                foreach (var s in steps)
                {
                    if (rallyOnly && !s.AllRally) continue;
                    int dx = Math.Abs(s.To.X - s.From.X), dy = Math.Abs(s.To.Y - s.From.Y);
                    if (dx > 1 || dy > 1) continue;
                    // A height change adds 0x19B260's climb delay; only level steps are compared.
                    if (tiles.GetTileHeight(tiles.GetTileId(s.From.X, s.From.Y)) != tiles.GetTileHeight(tiles.GetTileId(s.To.X, s.To.Y))) continue;
                    var band = ClassifyRallyTile(fixture, s.From);
                    if (band != RallyBand.None) samples.Add((band, dx == 0 || dy == 0, s.Dwell));
                }
            RallyStats Build(bool orth)
            {
                double Mean(RallyBand band, out int count)
                {
                    var values = samples.Where(x => x.Band == band && x.Orth == orth).Select(x => x.Dwell).ToList();
                    count = values.Count;
                    return count == 0 ? 0 : values.Average();
                }
                var stats = new RallyStats { Kind = orth ? "orth" : "diag" };
                stats.Dry = Mean(RallyBand.Dry, out stats.DryCount);
                stats.Swamp = Mean(RallyBand.Swamp, out stats.SwampCount);
                stats.Ford = Mean(RallyBand.Ford, out stats.FordCount);
                return stats;
            }
            bool Enough(RallyStats s) => s.DryCount >= 3 && s.SwampCount >= 3 && s.FordCount >= 3;
            var orthStats = Build(true);
            var result = Enough(orthStats) ? orthStats : Build(false);
            result.OrthDry = orthStats.Dry;
            result.OrthDryCount = orthStats.DryCount;
            AcceptLog.Info($"PATHFINDING_RALLY_DWELL label={label} {result} " +
                $"samples={samples.Count} raw=[{string.Join(" ", steps.Take(80).Select(s => $"{fixture.Along(s.From)}/{fixture.Across(s.From)}:{s.Dwell}{(s.AllRally ? "r" : "")}"))}]");
            Runner.Require(Enough(result),
                $"{label}: too few level dwell samples on the corridor bands ({result}); the walk did not use the fixture corridor");
            return result;
        }

        // ---------- positive control: explicit walk on the same corridor ----------

        private static IEnumerable<Wait> RallyControl(Step step)
        {
            var fixture = RequireRally();
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
            int archer;
            uint global;
            lock (HuntSteps.Engine())
            {
                var start = Enumerable.Range(RallyCorridorStart, 4).SelectMany(a => new[] { 0, 1, -1, 2, -2 }.Select(l => fixture.At(a, l)))
                    .FirstOrDefault(p => IsFreeGround(p.X, p.Y));
                Runner.Require(start != default, "no free control start at the corridor entry");
                archer = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_ARCHER);
            }
            global = ReadRegressionActorIdentity(archer);
            yield return new Until("the control Archer is alive", () => IsRegressionActorAlive(archer, global));
            RallyTrace trace = null;
            try
            {
                trace = new RallyTrace(archer, global, rallyOnly: false);
                lock (HuntSteps.Engine()) MoveRegressionActor(archer, fixture.Flag);
                int startTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the control Archer reached the rally flag tile", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the control Archer disappeared: " + trace.Describe());
                    if (Math.Max(Math.Abs(now.Position.X - fixture.Flag.X), Math.Abs(now.Position.Y - fixture.Flag.Y)) <= 1) return true;
                    Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < startTick + 6000,
                        "the explicitly ordered control Archer did not arrive within 6000 ticks: " + trace.Describe());
                    return false;
                });
                trace.Dispose();
                var stats = AnalyzeRally(fixture, trace.Steps(), rallyOnly: false, "control");
                AcceptLog.Info($"PATHFINDING_RALLY_CONTROL {stats} {trace.Describe()}");
                // Negative/positive expectations below are only meaningful when the fixture really slows a walk.
                Runner.Require(stats.SwampRatio >= 1.15 && stats.FordRatio >= 1.08,
                    $"the swamp/ford fixture did not slow the explicitly ordered control walk ({stats}); test world invalid");
                fixture.Control = stats;
            }
            finally
            {
                trace?.Dispose();
                lock (HuntSteps.Engine()) RemoveRegressionActor(archer, global);
            }
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
        }

        // ---------- recruits ----------

        private static bool RallyArcherAvailableInHud() =>
            GameData.Instance?.lastGameState?.troop_types_available is byte[] available && available.Length > 0 && available[0] > 0;

        private static IEnumerable<Wait> RecruitRallyArcher(List<(int Id, uint Global)> recruits, string label)
        {
            var transitions = new Queue<int>();
            var gate = new object();
            using (UnitR3EventHooks.OnUnitTransition.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.Source == UnitTransitionSource.EuropeanBarracks &&
                    args.PlayerOwnerId == owner && args.NextUnitType == eChimps.CHIMP_TYPE_ARCHER)
                    lock (gate) transitions.Enqueue(args.UnitId);
            }))
            {
                // ButtonCreateTroop refuses an Archer only while the HUD state shows none available and the
                // panel button is enabled; the published play state can trail the armoury by a few frames.
                int offerTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the HUD play state offers Archers or 60 ticks passed", () =>
                    RallyArcherAvailableInHud() || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= offerTick + 60);
                bool offered = RallyArcherAvailableInHud();
                int before = GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_BOWS);
                MainViewModel.Instance.ButtonCreateTroopCommand.Execute("CHIMP_TYPE_ARCHER");
                int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the native recruitment transformed a Peasant", () =>
                {
                    lock (gate) if (transitions.Count > 0) return true;
                    Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < tick + 200,
                        $"no barracks recruitment 200 ticks after the HUD command (hudOffered={offered}, peasants={CountRallyPeasants(owner)}, bows={before})");
                    return false;
                });
                yield return new Until("a few ticks for duplicate recruitment events", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 5);
                int[] ids;
                lock (gate) ids = transitions.ToArray();
                // Every recruit is handed to the caller's cleanup before any check can fail.
                foreach (int id in ids) recruits.Add((id, ReadRegressionActorIdentity(id)));
                // KeyManager's Shift/Ctrl state belongs to the real keyboard; a held key would recruit 5 or more.
                Runner.Require(ids.Length == 1, $"the single HUD recruit created {ids.Length} transitions: [{string.Join(",", ids)}]");
                uint global = recruits[recruits.Count - 1].Global;
                AcceptLog.Info($"PATHFINDING_RALLY_RECRUITED label={label} unit={ids[0]}/{global} hudOffered={offered} bows={before}->" +
                    $"{GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_BOWS)} tick={tick}");
            }
        }

        // args: terrain=on|off fast=on|off [label]. One recruit per call, measured from its first rally tick until it
        // stands at the flag spiral; asserts the terrain and pace expectations of the effective switches.
        private static IEnumerable<Wait> RallyRecruit(Step step)
        {
            var fixture = RequireRally();
            bool terrain = RallyExpect(step, "terrain", "EnableRallyTerrainSlowdownFix");
            bool fast = RallyExpect(step, "fast", "EnableFastRecruitRallyMovement");
            string label = step.Args.FirstOrDefault(a => !a.Contains("=")) ?? "recruit";
            Runner.Require(fixture.Control != null, "PathfindingRally.Control must measure the corridor first in this match");
            Runner.Require(ReadRallyFlag(owner) == fixture.Flag, $"the archer flag is not at the corridor end {fixture.Flag}: {ReadRallyFlag(owner)}");
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
            var recruits = new List<(int Id, uint Global)>();
            RallyTrace trace = null;
            try
            {
                foreach (Wait wait in RecruitRallyArcher(recruits, label)) yield return wait;
                var (id, global) = recruits[0];
                trace = new RallyTrace(id, global, rallyOnly: true);
                int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the recruit started its rally walk (AI state 105)", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the recruit disappeared: " + trace.Describe());
                    if (now.FirstRallyTick >= 0) return true;
                    Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < tick + 600,
                        "the recruit did not start a rally walk within 600 ticks: " + trace.Describe());
                    return false;
                });
                yield return new Until("the recruit finished its rally walk at the flag", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the recruit disappeared during the rally walk: " + trace.Describe());
                    int distance = Math.Max(Math.Abs(now.Position.X - fixture.Flag.X), Math.Abs(now.Position.Y - fixture.Flag.Y));
                    if (now.State != RallyAiState && now.SinceRallyEnd >= 10)
                    {
                        // 0xBED20's 49-entry spiral around the flag reaches at most three tiles away.
                        Runner.Require(distance <= 3, $"the rally walk ended {distance} tiles from the flag: " + trace.Describe());
                        return true;
                    }
                    Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < tick + 8000,
                        "the recruit did not finish its rally walk within 8000 ticks: " + trace.Describe());
                    return false;
                });
                trace.Dispose();
                var stats = AnalyzeRally(fixture, trace.Steps(), rallyOnly: true, label);
                var control = fixture.Control;
                // A pace ratio of the same step kind; the control walks the same corridor without rally state.
                double pace = stats.OrthDryCount >= 3 && control.OrthDryCount >= 3 ? stats.OrthDry / control.OrthDry : double.NaN;
                double swampOn = 1 + 0.5 * (control.SwampRatio - 1), swampOff = 1 + 0.25 * (control.SwampRatio - 1);
                double fordOn = 1 + 0.5 * (control.FordRatio - 1), fordOff = 1 + 0.25 * (control.FordRatio - 1);
                int bonus = trace.MaxRallyBonus;
                AcceptLog.Info($"PATHFINDING_RALLY_RECRUIT label={label} terrain={terrain} fast={fast} {stats} pace={pace:F3} " +
                    $"control=[{control}] limits swamp>={swampOn:F3}|<={swampOff:F3} ford>={fordOn:F3}|<={fordOff:F3} {trace.Describe()}");
                var failures = new List<string>();
                if (terrain)
                {
                    if (stats.SwampRatio < swampOn) failures.Add($"swamp slowdown lost on the rally walk ({stats.SwampRatio:F3} < {swampOn:F3})");
                    if (stats.FordRatio < fordOn) failures.Add($"ford slowdown lost on the rally walk ({stats.FordRatio:F3} < {fordOn:F3})");
                }
                else
                {
                    // Vanilla state-105 handlers reset the delay before it is used: no terrain slowdown.
                    if (stats.SwampRatio > swampOff) failures.Add($"control: swamp slowed the Vanilla rally walk ({stats.SwampRatio:F3} > {swampOff:F3})");
                    if (stats.FordRatio > fordOff) failures.Add($"control: ford slowed the Vanilla rally walk ({stats.FordRatio:F3} > {fordOff:F3})");
                }
                if (double.IsNaN(pace))
                    failures.Add($"too few level orthogonal dry steps for the pace comparison ({stats.OrthDryCount}/{control.OrthDryCount})");
                else if (fast)
                {
                    if (pace > 0.85) failures.Add($"the recruit did not run faster than the walking control (pace {pace:F3} > 0.85)");
                    if (bonus <= 0) failures.Add($"no running speed bonus during the rally walk (max {bonus})");
                }
                else if (pace < 0.9) failures.Add($"control: the Vanilla recruit was faster than the walking control (pace {pace:F3} < 0.9)");
                Runner.Require(failures.Count == 0, $"{label}: {string.Join("; ", failures)}");
            }
            finally
            {
                trace?.Dispose();
                lock (HuntSteps.Engine()) foreach (var r in recruits) RemoveRegressionActor(r.Id, r.Global);
            }
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
        }

        // After an accepted flag inside the closed ring: Vanilla's 0xBED20 finds no reachable spiral tile, so the
        // recruit must stay outside (the placement fix does not create a connection).
        private static IEnumerable<Wait> RallyUnreachableRecruit(Step step)
        {
            var fixture = RequireRally();
            Runner.Require(ReadRallyFlag(owner) == wallCenter, $"the flag is not inside the ring: {ReadRallyFlag(owner)}");
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
            var recruits = new List<(int Id, uint Global)>();
            RallyTrace trace = null;
            try
            {
                foreach (Wait wait in RecruitRallyArcher(recruits, "unreachable")) yield return wait;
                var (id, global) = recruits[0];
                trace = new RallyTrace(id, global, rallyOnly: false);
                int ready = -1, tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                bool inside = false;
                yield return new Until("the recruit stayed outside the closed ring for 600 ticks", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the unreachable-flag recruit disappeared: " + trace.Describe());
                    if (now.TypeReady && ready < 0) ready = now.Ticks;
                    if (now.Position.X >= west && now.Position.X <= east && now.Position.Y >= north && now.Position.Y <= south)
                        lock (HuntSteps.Engine()) inside |= RegressionRegion(now.Position) == fixture.RingInterior;
                    Runner.Require(!inside, "the recruit entered the closed ring: " + trace.Describe());
                    Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < tick + 2000, "the recruit did not transform in time: " + trace.Describe());
                    return ready >= 0 && now.Ticks >= ready + 600;
                });
                AcceptLog.Info($"PATHFINDING_RALLY_UNREACHABLE flag={wallCenter} ring={west},{north}..{east},{south} " +
                    $"rallyTarget={trace.RallyTarget} {trace.Describe()}");
            }
            finally
            {
                trace?.Dispose();
                lock (HuntSteps.Engine()) foreach (var r in recruits) RemoveRegressionActor(r.Id, r.Global);
            }
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
        }
    }
}
