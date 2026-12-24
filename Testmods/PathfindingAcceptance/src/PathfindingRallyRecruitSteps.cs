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

namespace InGameTestFramework
{
    // TRP-01 recruit and rally-point parts (Pathfinding/Anforderungen.md): EnableRallyTerrainSlowdownFix,
    // EnableFastRecruitRallyMovement and EnableAssemblyPointPlacementFix. Real European barracks recruits
    // (HUD command ButtonCreateTroopCommand "CHIMP_TYPE_ARCHER", the same entry as the barracks button) walk to a
    // rally flag that is set through the barracks HUD flag button ("MAPPER_PLACE_ASSEMBLY_POINT1") and an engine
    // map click. The flag ("corridor" target) is surrounded by a square ford ring and an inner swamp ring (tile
    // flags set by the test on dry land), so every walk to it crosses both. Every observation is a per-tick dwell
    // time per tile; an explicitly ordered Archer crossing the same rings is the positive control for the terrain
    // fixture and the walking-pace reference.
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
        // Settled unit: not moving (path flags not 2/4, see MillerMoatMpSteps) and substep 8. 30 ticks is well above one dry rally
        // step (7..16 ticks), so a short pause between route segments does not count as arrival.
        private const ushort SettledRallySubstep = 8;
        private const int RallySettledTicks = 30;
        private const int RallyEuropeanFlagOffset = 0x22E0;
        private const int RallyArcherCategory = 0;
        // Square rings (Chebyshev distance d to the flag) instead of a corridor: every walk from outside to the
        // flag crosses ford (d 13..15) and then swamp (d 5..7), from any direction, so the site does not depend on
        // the campfire's orientation (series 25, 12.12.2026: no free 19x30 corridor beside the campfire).
        // Dry references: d 16..21 before any band, d 8..10 after the 2-step ford decay of unit +0x6C8.
        private const int RallySwampInner = 5, RallySwampOuter = 7, RallyFordInner = 13, RallyFordOuter = 15;
        private const int RallyGapDryInner = 8, RallyGapDryOuter = 10, RallyOuterDryInner = 16, RallySiteRadius = 21;
        private const int RallyCampMin = 26, RallyCampMax = 64, RallySiteStep = 2;
        private const double RallyMinLevelShare = 0.75;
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
            internal (int X, int Y) Camp, Flag;
            internal double LevelShare;
            internal readonly Dictionary<int, TilePropertyFlag> Added = new Dictionary<int, TilePropertyFlag>();
            internal readonly HashSet<(int X, int Y)> Swamp = new HashSet<(int X, int Y)>(), Ford = new HashSet<(int X, int Y)>();
            internal int Barracks, Region, RingInterior;
            internal RallyStats Control;

            internal int Distance((int X, int Y) p) => Math.Max(Math.Abs(p.X - Flag.X), Math.Abs(p.Y - Flag.Y));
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
            internal double OrthDry, DiagDry, MixedDry;
            internal int OrthDryCount, DiagDryCount, MixedDryCount;
            internal double SwampRatio => Swamp / Dry;
            internal double FordRatio => Ford / Dry;
            public override string ToString() =>
                $"kind={Kind} dry={Dry:F2}/{DryCount} swamp={Swamp:F2}/{SwampCount} ford={Ford:F2}/{FordCount} " +
                $"swampRatio={SwampRatio:F3} fordRatio={FordRatio:F3} orthDry={OrthDry:F2}/{OrthDryCount} diagDry={DiagDry:F2}/{DiagDryCount}";
        }

        private static void RegisterRallyRecruitSteps()
        {
            Runner.Register("PathfindingRally.Prepare", RallyPrepare);
            Runner.Register("Budget.Observe", ObserveBudget);
            Runner.Register("Recruit.Batch", RecruitBatch);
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
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            if (rally != null && rally.Session == session) RestoreRallyTiles(rally);
            rally = null;
            owner = WorldActions.Local();
            var fixture = new RallyFixture { Session = session };
            lock (WorldActions.Engine()) PrepareRallyEconomy(fixture);
            // A freshly created prefab starts NeedsInit; the building pass 0xC60F0 promotes it and registers the
            // armoury as a storage only on a later tick. Series 23 (12.12.2026) added bows in the creation tick:
            // TryAddGood found no storage and the stock stayed 0. Bows are added only after the live registration.
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            int lastAttempt = -1, attempts = 0;
            string bowState = "";
            yield return new Until("the new armoury is live and holds the recruiting bows", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                lock (WorldActions.Engine())
                {
                    bowState = RallyArmouryState(owner, out bool live, out int bows);
                    if (live && bows >= 6 && now >= tick + 10) return true;
                    if (live && bows < 6 && now >= lastAttempt + 5 && attempts < 20)
                    {
                        bool added = GamePlayerManagerAPI.Instance.TryAddGood(owner, eGoods.STORED_BOWS, 10 - bows);
                        attempts++;
                        lastAttempt = now;
                        AcceptLog.Info($"PATHFINDING_RALLY_BOWS attempt={attempts} tick={now} added={added} before={bows} " +
                            $"after={GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_BOWS)} {bowState}");
                    }
                }
                Runner.Require(now < tick + 400, $"the armoury did not become a live bow storage within 400 ticks: {bowState} attempts={attempts}");
                return false;
            });
            foreach (Wait wait in RallyBuildBarracks(fixture)) yield return wait;
            lock (WorldActions.Engine())
            {
                int peasants = CountRallyPeasants(owner);
                Runner.Require(peasants >= 2, $"only {peasants} free Peasants of player {owner} are available for recruiting");
                FindRallySite(fixture);
                MarkRallyBands(fixture);
            }
            rally = fixture;
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(fixture.Flag.X, fixture.Flag.Y));
            AcceptLog.Info($"PATHFINDING_RALLY_FIXTURE owner={owner} camp={fixture.Camp} flag={fixture.Flag} campDistance={fixture.Distance(fixture.Camp)} " +
                $"swampRing={RallySwampInner}..{RallySwampOuter} fordRing={RallyFordInner}..{RallyFordOuter} levelShare={fixture.LevelShare:F2} " +
                $"region={fixture.Region} ringInterior={fixture.RingInterior} barracks={fixture.Barracks} " +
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
            // The barracks itself is built by hand in RallyBuildBarracks (series 26, see there).
            for (int added = 0; players.GetGoodAmount(owner, eGoods.STORED_STONE_BLOCKS) < 60 && added < 6; added++)
                players.TryAddGood(owner, eGoods.STORED_STONE_BLOCKS, 25);
            for (int added = 0; players.GetGoodAmount(owner, eGoods.STORED_WOOD_PLANKS) < 60 && added < 6; added++)
                players.TryAddGood(owner, eGoods.STORED_WOOD_PLANKS, 25);
            if (!WorldActions.TryFindBuilding(owner, eStructs.STRUCT_ARMOURY, out _, out _))
                Runner.Require(WorldActions.Place(owner, keep.X, keep.Y, eMappers.MAPPER_ARMOURY, eStructs.STRUCT_ARMOURY, 12, out _, out _),
                    "no free armoury site near the own Keep");
            Runner.Require(players.TryGetPlayerResourcesById(owner, out GamePlayerResources* resources) && resources != null,
                "player resources unavailable");
            Runner.Require(players.SetPlayerGold(owner, 5000) && players.GetPlayerGold(owner) == 5000, "could not set the recruiting gold");
            // 0x190CA0 recruits the first living own Peasant that is not employed or transforming.
            Runner.Require(WorldActions.TryFindBuilding(owner, eStructs.STRUCT_CAMPGROUND, out int campX, out int campY), "no own campfire");
            for (int spawned = 0, attempt = 0; CountRallyPeasants(owner) + spawned < 4 && attempt < 40; attempt++)
            {
                var tile = (X: campX - 3 + attempt % 7, Y: campY - 3 + attempt / 7);
                if (!IsFreeGround(tile.X, tile.Y)) continue;
                long id = GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, tile.X, tile.Y,
                    tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)), eChimps.CHIMP_TYPE_PEASANT);
                if (id > 0) spawned++;
            }
            fixture.Camp = (campX, campY);
        }

        // Series 26 (12.12.2026): with a CreatePrefab barracks the corridor flag click changed no flag slot.
        // Placement 0x90CD0 (0x92942..0x929D5) needs the barracks ID at record +0x15C and measures reachability
        // from the first default rally place at 0x379B328/0x379B32A + p*0x583C = record +0x558/+0x55A, for every
        // European flag mapper 332..338. 0xC0880 clears 0x6C0 bytes there and, only when the barracks has its three
        // parade grounds (STRUCT 56..58), writes 6 category blocks of 72 XY short pairs (0x120 bytes each) and the
        // count 0x48 at 0x379B9E8 = record +0xC18. An unset place (0,0) makes every flag "unreachable". The test
        // builds the barracks through the player's build-mode boundary and requires those places before any flag.
        // Series 28: +0x2558 (typo for +0x558) read (0,0) although the same 0xC0880 branch had written count 72.
        private const int RallyDefaultPlaceOffset = 0x558, RallyDefaultPlaceCountOffset = 0xC18;
        private const int RallyBarracksOrderTicks = 30;

        private static IEnumerable<Wait> RallyBuildBarracks(RallyFixture fixture)
        {
            if (!WorldActions.TryFindBuilding(owner, eStructs.STRUCT_BARRACKS_STONE, out _, out _))
            {
                var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(owner);
                var sites = new List<(int X, int Y)>();
                lock (WorldActions.Engine())
                    foreach (int distance in new[] { 12, 16, 20, 24, 28 })
                    foreach (var dir in new[] { (-1, 0), (0, 1), (0, -1), (1, 0), (-1, 1), (-1, -1), (1, 1), (1, -1) })
                    {
                        var c = (X: keep.X + dir.Item1 * distance, Y: keep.Y + dir.Item2 * distance);
                        if (Enumerable.Range(c.Y - 5, 11).All(y => Enumerable.Range(c.X - 5, 11).All(x => RallyGround((x, y)))) &&
                            !(c.X + 8 >= west && c.X - 8 <= east && c.Y + 8 >= north && c.Y - 8 <= south))
                            sites.Add(c);
                    }
                Runner.Require(sites.Count > 0, $"no clear 11x11 barracks site 12..28 tiles from the Keep {keep}");
                Runner.Require(owner == EditorDirector.instance.ActivePlayerID,
                    $"the barracks order needs the local player's own view (owner={owner} active={EditorDirector.instance.ActivePlayerID})");
                const int mapper = (int)Enums.eMappers.MAPPER_BARRACKS_STONE;
                EditorDirector.instance.placeBuildingInteraction(Enums.eMappers.MAPPER_BARRACKS_STONE);
                yield return new Until("the barracks build mode is active", () => MainControls.instance.CurrentAction == 5);
                bool built = false;
                try
                {
                    foreach (var site in sites.Take(10))
                    {
                        GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X, site.Y));
                        // Series 27/28: InputSteps.ClickTile cannot steer a build click. EditorDirector.preDLLCallActions
                        // places at getMapTile(mouseTileX, mouseTileY) inside its body (EditorDirector.cs 947-953,
                        // 1101-1104); Update copies those from MainControls.mouseTileMapVector, which MainControls
                        // recomputes from the real OS cursor every frame. ClickTile only rewrites mouseOverX/Y in the
                        // postfix (read by DLL_RunTick, not by the placement), so the order landed at the user's cursor
                        // tile or nowhere (027: 10/10 none; 028: m2/m4 none, m1/m3 one barracks at an unlogged tile).
                        // The same managed boundary Vanilla's click calls, with the site instead of the OS cursor:
                        // DLL_MapAction 0x85BD0 -> 0x8AAF0 -> 0x90CD0 (active native mapper, validator 0x77E60,
                        // 0xCC420, Chore 28) -> 0x12090 -> 0x6D580.
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(MainControls.instance.CurrentAction == 5 && MainControls.instance.CurrentSubAction == mapper,
                                $"the barracks build mode was left (action={MainControls.instance.CurrentAction}/{MainControls.instance.CurrentSubAction})");
                            EngineInterface.PlaceMapperItem(mapper, site.X, site.Y, 0, owner, true, false, 1);
                        }
                        int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                        // Chore 28 runs on a later tick; a short wait would misread a delayed order as a rejection.
                        yield return new Until("the barracks order ran or was rejected", () =>
                        {
                            lock (WorldActions.Engine()) built = WorldActions.TryFindBuilding(owner, eStructs.STRUCT_BARRACKS_STONE, out _, out _);
                            return built || Volatile.Read(ref FrameworkPlugin.Ticks) >= clicked + RallyBarracksOrderTicks;
                        });
                        string identity;
                        lock (WorldActions.Engine()) identity = RallyBarracksIdentity(owner);
                        AcceptLog.Info($"PATHFINDING_RALLY_BARRACKS_CLICK site={site} built={built} ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - clicked} " +
                            $"stone={GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_STONE_BLOCKS)} " +
                            $"wood={GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_WOOD_PLANKS)} {identity}");
                        if (built)
                        {
                            // The barracks must be the one this order built: anchored inside the checked 11x11 site.
                            int anchorX, anchorY;
                            lock (WorldActions.Engine()) WorldActions.TryFindBuilding(owner, eStructs.STRUCT_BARRACKS_STONE, out anchorX, out anchorY);
                            Runner.Require(Math.Abs(anchorX - site.X) <= 5 && Math.Abs(anchorY - site.Y) <= 5,
                                $"the new barracks anchor ({anchorX},{anchorY}) lies outside the ordered site {site}: {identity}");
                            break;
                        }
                        if (MainControls.instance.CurrentAction != 5)
                        {
                            EditorDirector.instance.placeBuildingInteraction(Enums.eMappers.MAPPER_BARRACKS_STONE);
                            yield return new Until("the barracks build mode is active again", () => MainControls.instance.CurrentAction == 5);
                        }
                    }
                }
                finally
                {
                    RallyStopPlacement();
                }
                Runner.Require(built, $"no hand-placed barracks at {string.Join(",", sites.Take(10))}");
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            string state = "";
            yield return new Until("the barracks published its default rally places", () =>
            {
                lock (WorldActions.Engine())
                {
                    state = RallyBarracksState(owner, out bool ready);
                    if (ready) return true;
                }
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 400,
                    $"the barracks has no native default rally places after 400 ticks (flag placement would reject every target): {state}");
                return false;
            });
            lock (WorldActions.Engine()) fixture.Barracks = RallyBarracksId(owner);
            AcceptLog.Info("PATHFINDING_RALLY_BARRACKS " + state);
        }

        // Series 34 (12.12.2026): every barracks click after the build/flag mode was left through
        // EditorDirector.CancelPlacement selected nothing (inStructure=0, 8/8). CancelPlacement only clears the managed
        // CurrentAction; the native active mapper 0x1860AD45C set by StartMapperItem stays, and the native left-click
        // release path (0x8B9EF, mouse state 3) returns before the building selection 0x89F40 while it is non-zero.
        // A player's right click leaves build mode through MainControls.StopAllPlacement (EditorDirector right-button
        // branch), which also calls DLL_StartMapAction(0) and clears that mapper.
        private static void RallyStopPlacement()
        {
            if (MainControls.instance != null && EditorDirector.instance != null) MainControls.instance.StopAllPlacement();
        }

        private static string RallyPanelState()
        {
            var state = GameData.Instance.lastGameState;
            return state == null ? "playState=null" : $"inStructure={state.in_structure} appMode={state.app_mode}/{state.app_sub_mode}";
        }

        private static string RallyBarracksStateLocked()
        {
            lock (WorldActions.Engine()) return RallyBarracksState(owner, out _);
        }

        private static unsafe int RallyBarracksId(int player) =>
            GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) && resources != null
                ? (int)resources->r_EuroMercPostId : 0;

        private static unsafe string RallyBarracksState(int player, out bool ready)
        {
            ready = false;
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null)
                return "resources=unavailable";
            byte* record = (byte*)resources;
            short* place = (short*)(record + RallyDefaultPlaceOffset);
            int count = *(int*)(record + RallyDefaultPlaceCountOffset);
            int barracks = (int)resources->r_EuroMercPostId;
            int parade = 0;
            var paradeTiles = new List<string>();
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            for (int index = 0; index < buildings.Length; index++)
            {
                GameBuilding* b = buildings.GetValuePointer(index);
                if (b->r_AliveState != AliveState.None && b->r_PlayerIdOwner == player &&
                    (b->r_BuildingType == eStructs.STRUCT_PARADEGROUND_MISS || b->r_BuildingType == eStructs.STRUCT_PARADEGROUND_LGT ||
                     b->r_BuildingType == eStructs.STRUCT_PARADEGROUND_HVY))
                {
                    parade++;
                    paradeTiles.Add($"{b->r_BuildingType}@({b->r_TilePositionXBegin},{b->r_TilePositionYBegin})");
                }
            }
            ready = barracks > 0 && count > 0 && (place[0] != 0 || place[1] != 0);
            // place[0..1] is the reachability source of 0x90CD0; the next entries show the table is not a stray hit.
            return $"barracks={barracks} paradeGrounds={parade} defaultPlaces={count} firstPlace=({place[0]},{place[1]}) " +
                $"nextPlaces=({place[2]},{place[3]}),({place[4]},{place[5]}) parade=[{string.Join(",", paradeTiles)}] {RallyBarracksIdentity(player)}";
        }

        // The barracks registered in the player record (+0x15C) with its live identity and anchor.
        private static unsafe string RallyBarracksIdentity(int player)
        {
            int id = RallyBarracksId(player);
            if (id <= 0) return "barracksRecord=0";
            if (!BuildingAccess.TryGetById(id, out GameBuilding* b, out _) || b == null) return $"barracksRecord={id} live=unresolved";
            return $"barracksRecord={id} global={b->r_GlobalId} type={b->r_BuildingType} owner={b->r_PlayerIdOwner} " +
                $"life={b->r_AliveState} anchor=({b->r_TilePositionXBegin},{b->r_TilePositionYBegin})";
        }

        // Live own armoury registered in the player record (r_FirstArmouryId) plus the current bow stock.
        private static unsafe string RallyArmouryState(int player, out bool live, out int bows)
        {
            live = false;
            var players = GamePlayerManagerAPI.Instance;
            bows = players.GetGoodAmount(player, eGoods.STORED_BOWS);
            if (!players.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null)
                return "resources=unavailable";
            int id = (int)resources->r_FirstArmouryId;
            string life = "none";
            if (id > 0 && BuildingAccess.TryGetById(id, out GameBuilding* armoury, out _) && armoury != null)
            {
                life = armoury->r_AliveState.ToString();
                live = armoury->r_AliveState == AliveState.IsAlive && armoury->r_PlayerIdOwner == player &&
                    armoury->r_BuildingType == eStructs.STRUCT_ARMOURY;
            }
            bool placed = WorldActions.TryFindBuilding(player, eStructs.STRUCT_ARMOURY, out int x, out int y);
            return $"armouryRecord={id} life={life} placed={placed}@({x},{y}) bows={bows}";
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

        // Flag site 26..64 tiles from the own campfire (where the recruits start) in the Peasants' path component.
        // Every band tile in that component must be plain dry land the test can flag; band tiles of another
        // component (walls, buildings, trees, water) cannot be walked and leave no gap. The site with the largest
        // share of tiles at the flag height wins, so few steps carry a climb delay (those are filtered anyway).
        private static void FindRallySite(RallyFixture fixture)
        {
            var tiles = GameTileManagerAPI.Instance;
            var camp = fixture.Camp;
            int region = RallyPeasantRegion(owner);
            Runner.Require(region > 0, "the own Peasants have no path component");
            int examined = 0, rejected = 0;
            (int X, int Y) best = default;
            double bestShare = -1;
            int bestDistance = int.MaxValue;
            string firstReject = null;
            for (int dy = -RallyCampMax; dy <= RallyCampMax; dy += RallySiteStep)
            for (int dx = -RallyCampMax; dx <= RallyCampMax; dx += RallySiteStep)
            {
                int campDistance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (campDistance < RallyCampMin) continue;
                var flag = (X: camp.X + dx, Y: camp.Y + dy);
                if (!tiles.IsTileInsideMapBounds(flag.X - RallySiteRadius, flag.Y - RallySiteRadius) ||
                    !tiles.IsTileInsideMapBounds(flag.X + RallySiteRadius, flag.Y + RallySiteRadius) ||
                    !tiles.IsTileInsideMapBounds(flag.X - RallySiteRadius, flag.Y + RallySiteRadius) ||
                    !tiles.IsTileInsideMapBounds(flag.X + RallySiteRadius, flag.Y - RallySiteRadius)) continue;
                // The closed-wall fixture stays outside the measured rings.
                if (!(flag.X + RallyOuterDryInner < west - 2 || flag.X - RallyOuterDryInner > east + 2 ||
                    flag.Y + RallyOuterDryInner < north - 2 || flag.Y - RallyOuterDryInner > south + 2)) continue;
                examined++;
                string reason = RallySiteReject(flag, region, out double share);
                if (reason != null)
                {
                    rejected++;
                    firstReject ??= $"{flag}: {reason}";
                    continue;
                }
                if (share > bestShare + 1e-9 || Math.Abs(share - bestShare) < 1e-9 && campDistance < bestDistance)
                {
                    best = flag;
                    bestShare = share;
                    bestDistance = campDistance;
                }
            }
            Runner.Require(best != default && bestShare >= RallyMinLevelShare,
                $"no rally site around the campfire {camp} (region={region}, examined={examined}, rejected={rejected}, " +
                $"bestLevelShare={bestShare:F2} at {best}, first rejection: {firstReject})");
            fixture.Flag = best;
            fixture.Region = region;
            fixture.LevelShare = bestShare;
        }

        private static string RallySiteReject((int X, int Y) flag, int region, out double levelShare)
        {
            levelShare = 0;
            var tiles = GameTileManagerAPI.Instance;
            for (int y = flag.Y - 3; y <= flag.Y + 3; y++)
            for (int x = flag.X - 3; x <= flag.X + 3; x++)
                if (!RallyGround((x, y)) || RegressionRegion((x, y)) != region) return $"flag spiral tile ({x},{y}) is not free land of the component";
            for (int y = flag.Y - RallyFordOuter; y <= flag.Y + RallyFordOuter; y++)
            for (int x = flag.X - RallyFordOuter; x <= flag.X + RallyFordOuter; x++)
            {
                int d = Math.Max(Math.Abs(x - flag.X), Math.Abs(y - flag.Y));
                bool band = d >= RallySwampInner && d <= RallySwampOuter || d >= RallyFordInner;
                if (band && RegressionRegion((x, y)) == region && !RallyGround((x, y)))
                    return $"walkable band tile ({x},{y}) cannot carry a terrain flag";
            }
            int height = tiles.GetTileHeight(tiles.GetTileId(flag.X, flag.Y)), walkable = 0, level = 0;
            for (int y = flag.Y - RallySiteRadius; y <= flag.Y + RallySiteRadius; y++)
            for (int x = flag.X - RallySiteRadius; x <= flag.X + RallySiteRadius; x++)
            {
                if (RegressionRegion((x, y)) != region) continue;
                walkable++;
                if (tiles.GetTileHeight(tiles.GetTileId(x, y)) == height) level++;
            }
            levelShare = walkable == 0 ? 0 : (double)level / walkable;
            return null;
        }

        private static void MarkRallyBands(RallyFixture fixture)
        {
            var tiles = GameTileManagerAPI.Instance;
            var flag = fixture.Flag;
            for (int y = flag.Y - RallyFordOuter; y <= flag.Y + RallyFordOuter; y++)
            for (int x = flag.X - RallyFordOuter; x <= flag.X + RallyFordOuter; x++)
            {
                var p = (X: x, Y: y);
                int d = fixture.Distance(p);
                bool swamp = d >= RallySwampInner && d <= RallySwampOuter, ford = d >= RallyFordInner;
                if (!swamp && !ford || RegressionRegion(p) != fixture.Region) continue;
                var mark = swamp ? TilePropertyFlag.IsSwamp : TilePropertyFlag.Ford;
                int id = tiles.GetTileId(x, y);
                tiles.AddTilePropertyFlag(id, mark);
                Runner.Require((tiles.GetTilePropertyFlag(id) & mark) != 0, $"tile {p} did not keep the {mark} flag");
                fixture.Added[id] = mark;
                (swamp ? fixture.Swamp : fixture.Ford).Add(p);
            }
        }

        private static void RestoreRallyTiles(RallyFixture fixture)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var added in fixture.Added) tiles.RemoveTilePropertyFlag(added.Key, added.Value);
                fixture.Added.Clear();
            }
        }

        private static IEnumerable<Wait> RallyCleanup(Step step)
        {
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            RallyStopPlacement();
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
            Runner.Require(rally != null && rally.Session == Interlocked.Read(ref FrameworkPlugin.StartedSession),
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
            lock (WorldActions.Engine())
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
            // A player opens the barracks panel first (the flag button lives there): a map click on the barracks.
            if (GameData.Instance.lastGameState?.in_structure != fixture.Barracks)
            {
                int barracksX, barracksY;
                lock (WorldActions.Engine())
                    Runner.Require(WorldActions.TryFindBuilding(owner, eStructs.STRUCT_BARRACKS_STONE, out barracksX, out barracksY),
                        "the own barracks disappeared");
                var barracksTile = (X: barracksX, Y: barracksY);
                // Like a player's right click before the selection click: no build mode or native mapper may remain.
                RallyStopPlacement();
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(barracksTile.X, barracksTile.Y));
                foreach (Wait wait in InputSteps.ClickTile(barracksTile.X, barracksTile.Y)) yield return wait;
                int selectTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the barracks panel is open", () =>
                {
                    if (GameData.Instance.lastGameState?.in_structure == fixture.Barracks) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < selectTick + 60,
                        $"the click on the barracks {barracksTile} did not select building {fixture.Barracks}: {RallyPanelState()}");
                    return false;
                });
            }
            AcceptLog.Info($"PATHFINDING_RALLY_PANEL {RallyPanelState()}");
            int subAction = -1, previewStatus = 0, previewCalls = 0;
            try
            {
                // The barracks HUD flag button: ButtonCreateTroop -> placeBuildingInteraction -> StartMapperItem.
                view.ButtonCreateTroopCommand.Execute("MAPPER_PLACE_ASSEMBLY_POINT1");
                // placeBuilding sets CurrentSubAction only for a positive StartMapperItem result; it is logged.
                yield return new Until("the archer rally flag placement mode is active", () => MainControls.instance.CurrentAction == 5);
                subAction = MainControls.instance.CurrentSubAction;
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
                lock (WorldActions.Engine()) InputSteps.HoverBuilding(target.X, target.Y, mapper, owner);
                int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the flag preview was evaluated", () =>
                    InputSteps.BuildingHoverCalls >= 3 && Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverTick + 3);
                previewStatus = InputSteps.BuildingHoverStatus;
                previewCalls = InputSteps.BuildingHoverCalls;
                lock (WorldActions.Engine())
                {
                    InputSteps.ClearHoverTile();
                    // Like the barracks order: a build-mode click is placed by preDLLCallActions at the OS cursor tile,
                    // which ClickTile cannot steer. Vanilla's click boundary with the target tile instead (0x90CD0
                    // flag branch, Chore 102 -> 0x19AF0).
                    Runner.Require(MainControls.instance.CurrentAction == 5 && owner == EditorDirector.instance.ActivePlayerID,
                        $"the flag placement mode was left before the click (action={MainControls.instance.CurrentAction}/" +
                        $"{MainControls.instance.CurrentSubAction} owner={owner} active={EditorDirector.instance.ActivePlayerID})");
                    EngineInterface.PlaceMapperItem(mapper, target.X, target.Y, 0, owner, true, false, 1);
                }
                int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (accept)
                    yield return new Until("the native rally flag moved to the clicked tile", () =>
                    {
                        if (ReadRallyFlag(owner) == target) return true;
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < clickTick + 120,
                            $"the flag stayed at {ReadRallyFlag(owner)} 120 ticks after the click on {target}; slots={ReadRallyFlags(owner)} " +
                            $"placementFix={fix} mode={MainControls.instance.CurrentAction}/{subAction} mapper={mapper} " +
                            $"preview=0x{previewStatus:X}/{previewCalls} {RallyPanelState()} {RallyBarracksStateLocked()}");
                        return false;
                    });
                else
                    yield return new Until("120 ticks after the rejected click", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 120);
                var after = ReadRallyFlag(owner);
                GameSteps.CaptureScreenshot($"rally-flag-{kind}-{expectation}");
                string barracksState;
                lock (WorldActions.Engine()) barracksState = RallyBarracksState(owner, out _);
                AcceptLog.Info($"PATHFINDING_RALLY_PLACEMENT kind={kind} target={target} region={region} expected={expectation} {barracksState} " +
                    $"placementFix={fix} before={before} after={after} mode=5/{subAction} mapper={mapper} previewStatus=0x{previewStatus:X} previewCalls={previewCalls} " +
                    $"slots={ReadRallyFlags(owner)}");
                Runner.Require(accept ? after == target : after == before,
                    $"{kind} flag: expected {expectation}, flag moved {before} -> {after}");
            }
            finally
            {
                lock (WorldActions.Engine()) InputSteps.ClearHoverTile();
                RallyStopPlacement();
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
            private int ticks, enterTick = -1, rallyTicks, maxRallyBonus = -1, firstRallyTick = -1, lastState = -1, sinceRallyEnd, settledTicks;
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
                    // Settled = not moving (path flags neither 2 nor 4; 0 or the arrival barrier 5 both count) and the step
                    // completed (substep 8) on an unchanged tile.
                    int pathFlags = unit->r_PathPlanStateBitFlags;
                    bool settled = firstRallyTick >= 0 && tile == position && pathFlags != 2 && pathFlags != 4 &&
                        unit->r_MovementSubstep == SettledRallySubstep;
                    settledTicks = settled ? settledTicks + 1 : 0;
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

            internal (bool Lost, bool TypeReady, int State, (int X, int Y) Position, int FirstRallyTick, int SinceRallyEnd, int Ticks, int SettledTicks) Snapshot()
            {
                lock (gate) return (lost, typeReady, lastState, position, firstRallyTick, sinceRallyEnd, ticks, settledTicks);
            }

            internal List<RallyStep> Steps() { lock (gate) return steps.ToList(); }

            internal string Describe()
            {
                lock (gate)
                    return $"unit={id}/{global} ticks={ticks} rallyTicks={rallyTicks} firstRally={firstRallyTick} rallyTarget={rallyTarget} " +
                        $"maxRallyBonus={maxRallyBonus} maxRallyDelay={maxRallyDelay} minRallyBaseDelay={(minRallyBaseDelay == int.MaxValue ? -1 : minRallyBaseDelay)} " +
                        $"states=[{string.Join(",", states)}] lastState={lastState} settled={settledTicks} position={position} steps={steps.Count} lost={lost}";
            }

            internal int MaxRallyBonus { get { lock (gate) return maxRallyBonus; } }
            internal (int X, int Y) RallyTarget { get { lock (gate) return rallyTarget; } }
        }

        private enum RallyBand { None, Dry, Swamp, Ford }

        private static RallyBand ClassifyRallyTile(RallyFixture fixture, (int X, int Y) tile)
        {
            if (fixture.Swamp.Contains(tile)) return RallyBand.Swamp;
            if (fixture.Ford.Contains(tile)) return RallyBand.Ford;
            int d = fixture.Distance(tile);
            // Walking inward: d 16..21 precede every band; d 8..10 follow the ford after its 2-step decay of
            // 0x19B260's counter at unit +0x6C8. Tiles inside the swamp carry its 3-step decay and are not used.
            bool dry = d >= RallyOuterDryInner && d <= RallySiteRadius || d >= RallyGapDryInner && d <= RallyGapDryOuter;
            return dry ? RallyBand.Dry : RallyBand.None;
        }

        private static RallyStats AnalyzeRally(RallyFixture fixture, List<RallyStep> steps, bool rallyOnly, string label)
        {
            var tiles = GameTileManagerAPI.Instance;
            var samples = new List<(RallyBand Band, bool Orth, int Dwell)>();
            lock (WorldActions.Engine())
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
            // orth/diag keep one step kind; null mixes both, the last resort when a ring crossing changes direction.
            // Dwells are never scaled: 0x182B00's cadence and 0x19B260's terrain delay have no diagonal sqrt(2) factor
            // (vanilla/pathing.md, GROUND_ROUTE_BUILDERS). Run 036 m1-recruit-a: raw dwells dry 12, ford 20, swamp 36
            // (ratios 1.667/3.0), but the former division of diagonal dwells by sqrt(2) gave ford 14.14 (all three
            // ford steps diagonal) over dry 10.44 (five of nine dry steps orthogonal), i.e. 1.355 < 1.5.
            RallyStats Build(bool? orth)
            {
                double Mean(RallyBand band, out int count)
                {
                    var values = samples.Where(x => x.Band == band && (orth == null || x.Orth == orth))
                        .Select(x => (double)x.Dwell).ToList();
                    count = values.Count;
                    return count == 0 ? 0 : values.Average();
                }
                var stats = new RallyStats { Kind = orth == null ? "mixed" : orth.Value ? "orth" : "diag" };
                stats.Dry = Mean(RallyBand.Dry, out stats.DryCount);
                stats.Swamp = Mean(RallyBand.Swamp, out stats.SwampCount);
                stats.Ford = Mean(RallyBand.Ford, out stats.FordCount);
                return stats;
            }
            bool Enough(RallyStats s) => s.DryCount >= 3 && s.SwampCount >= 3 && s.FordCount >= 3;
            var orthStats = Build(true);
            var diagStats = Build(false);
            var result = Enough(orthStats) ? orthStats : Enough(diagStats) ? diagStats : Build(null);
            result.OrthDry = orthStats.Dry;
            result.OrthDryCount = orthStats.DryCount;
            result.DiagDry = diagStats.Dry;
            result.DiagDryCount = diagStats.DryCount;
            var mixedStats = Build(null);
            result.MixedDry = mixedStats.Dry;
            result.MixedDryCount = mixedStats.DryCount;
            AcceptLog.Info($"PATHFINDING_RALLY_DWELL label={label} {result} " +
                $"samples={samples.Count} raw=[{string.Join(" ", steps.Take(80).Select(s => $"{fixture.Distance(s.From)}:{s.Dwell}{(s.AllRally ? "r" : "")}"))}]");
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
            lock (WorldActions.Engine())
            {
                // Outside every band (d 19..21) on the campfire side, so the control crosses the rings like a recruit.
                var flag = fixture.Flag;
                var start = Enumerable.Range(flag.Y - RallySiteRadius, 2 * RallySiteRadius + 1)
                    .SelectMany(y => Enumerable.Range(flag.X - RallySiteRadius, 2 * RallySiteRadius + 1).Select(x => (X: x, Y: y)))
                    .Where(p => fixture.Distance(p) >= RallySiteRadius - 2 && IsFreeGround(p.X, p.Y) && RegressionRegion(p) == fixture.Region)
                    .OrderBy(p => Math.Max(Math.Abs(p.X - fixture.Camp.X), Math.Abs(p.Y - fixture.Camp.Y))).FirstOrDefault();
                Runner.Require(start != default, "no free control start outside the rally rings");
                AcceptLog.Info($"PATHFINDING_RALLY_CONTROL_START tile={start} distance={fixture.Distance(start)}");
                archer = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_ARCHER);
            }
            global = ReadRegressionActorIdentity(archer);
            yield return new Until("the control Archer is alive", () => IsRegressionActorAlive(archer, global));
            RallyTrace trace = null;
            try
            {
                trace = new RallyTrace(archer, global, rallyOnly: false);
                lock (WorldActions.Engine()) MoveRegressionActor(archer, fixture.Flag);
                int startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the control Archer reached the rally flag tile", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the control Archer disappeared: " + trace.Describe());
                    if (Math.Max(Math.Abs(now.Position.X - fixture.Flag.X), Math.Abs(now.Position.Y - fixture.Flag.Y)) <= 1) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < startTick + 6000,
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
                lock (WorldActions.Engine()) RemoveRegressionActor(archer, global);
            }
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
        }

        // ---------- recruits ----------

        private static unsafe int CountLiveArchers(int player)
        {
            int count = 0;
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int i = 0; i < units.Length; i++)
            {
                GameUnit* unit = units.GetValuePointer(i);
                if (unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER &&
                    unit->r_ControllableForPlayerId == player && UnitAccess.IsReallyAlive(unit)) count++;
            }
            return count;
        }

        // Two independent limits on the same barracks order. No HUD key injection.
        private static IEnumerable<Wait> ObserveBudget(Step step)
        {
            int player = WorldActions.Local();
            var players = GamePlayerManagerAPI.Instance;
            Runner.Require(!FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "local budget check only");
            for (int window = 0; window < 6; ++window)
            {
                int start, gold, wood, archers;
                lock (WorldActions.Engine())
                {
                    start = Volatile.Read(ref FrameworkPlugin.Ticks);
                    gold = players.GetPlayerGold(player);
                    wood = players.GetGoodAmount(player, eGoods.STORED_WOOD_PLANKS);
                    archers = CountLiveArchers(player);
                }
                yield return new Until("budget control", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 180);
                lock (WorldActions.Engine())
                {
                    gold = players.GetPlayerGold(player) - gold;
                    wood = players.GetGoodAmount(player, eGoods.STORED_WOOD_PLANKS) - wood;
                    archers = CountLiveArchers(player) - archers;
                    AcceptLog.Info($"BUDGET_CONTROL window={window} tick={start} gold={gold} wood={wood} archers={archers}");
                    if (window > 0 && gold == 0 && wood == 0 && archers == 0) yield break;
                    Runner.Require(window < 5, "unstable budget");
                }
            }
        }

        private static IEnumerable<Wait> RecruitBatch(Step step)
        {
            bool goldLimited = step.Arg(0) == "gold";
            Runner.Require(goldLimited || step.Arg(0) == "bows", "unknown batch limit");
            int player = WorldActions.Local();
            var players = GamePlayerManagerAPI.Instance;
            int gold = goldLimited ? 25 : 5000;
            int bows = goldLimited ? 5 : 2;
            int initial;
            lock (WorldActions.Engine())
            {
                Runner.Require(!FrameworkPlugin.LastContext.Mode.IsRealMultiplayer &&
                    player == owner && CountRallyPeasants(player) >= 3, "need three eligible peasants in a local match");
                int stock = players.GetGoodAmount(player, eGoods.STORED_BOWS);
                Runner.Require(stock >= bows, "not enough bows for the fixture");
                players.RemoveGood(player, eGoods.STORED_BOWS, stock - bows);
                Runner.Require(players.GetGoodAmount(player, eGoods.STORED_BOWS) == bows, "bow fixture failed");
                Runner.Require(players.SetPlayerGold(player, gold) && players.GetPlayerGold(player) == gold, "gold fixture failed");
                initial = CountLiveArchers(player);
            }
            var admitted = new List<int>();
            using (UnitR3EventHooks.OnUnitTransition.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.Source == UnitTransitionSource.EuropeanBarracks &&
                    args.PlayerOwnerId == player && args.NextUnitType == eChimps.CHIMP_TYPE_ARCHER)
                    lock (admitted) admitted.Add(args.UnitId);
            }))
            {
                EngineInterface.GameAction(Enums.GameActionCommand.MakeTroop, 5, (int)eChimps.CHIMP_TYPE_ARCHER, 0);
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("batch settlement", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 80);
                lock (WorldActions.Engine())
                lock (admitted)
                {
                    int units = CountLiveArchers(player) - initial;
                    int paid = gold - players.GetPlayerGold(player);
                    int consumed = bows - players.GetGoodAmount(player, eGoods.STORED_BOWS);
                    AcceptLog.Info($"BATCH limit={step.Arg(0)} requested=5 admitted={admitted.Count} live={units} paid={paid} bows={consumed}");
                    Runner.Require(admitted.Count == 2 && admitted.Distinct().Count() == 2 && units == 2 &&
                        paid == 24 && consumed == 2, "unexpected recruits or payment");
                }
            }
        }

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
                int offerTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the HUD play state offers Archers or 60 ticks passed", () =>
                    RallyArcherAvailableInHud() || Volatile.Read(ref FrameworkPlugin.Ticks) >= offerTick + 60);
                bool offered = RallyArcherAvailableInHud();
                int before = GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_BOWS);
                MainViewModel.Instance.ButtonCreateTroopCommand.Execute("CHIMP_TYPE_ARCHER");
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the native recruitment transformed a Peasant", () =>
                {
                    lock (gate) if (transitions.Count > 0) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < tick + 200,
                        $"no barracks recruitment 200 ticks after the HUD command (hudOffered={offered}, peasants={CountRallyPeasants(owner)}, bows={before})");
                    return false;
                });
                yield return new Until("a few ticks for duplicate recruitment events", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 5);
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
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the recruit started its rally walk (AI state 105)", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the recruit disappeared: " + trace.Describe());
                    if (now.FirstRallyTick >= 0) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < tick + 600,
                        "the recruit did not start a rally walk within 600 ticks: " + trace.Describe());
                    return false;
                });
                yield return new Until("the recruit finished its rally walk at the flag", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the recruit disappeared during the rally walk: " + trace.Describe());
                    int distance = Math.Max(Math.Abs(now.Position.X - fixture.Flag.X), Math.Abs(now.Position.Y - fixture.Flag.Y));
                    // Run 035 (12.12.2026): the recruit stays in AI state 105 after arriving (rallyTicks 7938 of 8000
                    // at (306,370), in all four switch combinations, also with both rally fixes off), so 105 is not
                    // "walking". The walk ends when the state changes or the unit stands settled without a route.
                    if ((now.State != RallyAiState && now.SinceRallyEnd >= 10) || now.SettledTicks >= RallySettledTicks)
                    {
                        // 0xBED20's 49-entry spiral around the flag reaches at most three tiles away.
                        Runner.Require(distance <= 3, $"the rally walk ended {distance} tiles from the flag: " + trace.Describe());
                        return true;
                    }
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < tick + 8000,
                        "the recruit did not finish its rally walk within 8000 ticks: " + trace.Describe());
                    return false;
                });
                trace.Dispose();
                var stats = AnalyzeRally(fixture, trace.Steps(), rallyOnly: true, label);
                var control = fixture.Control;
                // A pace ratio of the same step kind; the control walks the same corridor without rally state.
                // Never mixes step kinds: orthogonal when both walks have three, else diagonal.
                double pace = stats.OrthDryCount >= 3 && control.OrthDryCount >= 3 ? stats.OrthDry / control.OrthDry :
                    stats.DiagDryCount >= 3 && control.DiagDryCount >= 3 ? stats.DiagDry / control.DiagDry :
                    stats.MixedDryCount >= 3 && control.MixedDryCount >= 3 ? stats.MixedDry / control.MixedDry : double.NaN;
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
                    failures.Add($"too few level dry steps of one kind for the pace comparison (orth {stats.OrthDryCount}/{control.OrthDryCount}, " +
                        $"diag {stats.DiagDryCount}/{control.DiagDryCount})");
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
                lock (WorldActions.Engine()) foreach (var r in recruits) RemoveRegressionActor(r.Id, r.Global);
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
                int ready = -1, tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                bool inside = false;
                yield return new Until("the recruit stayed outside the closed ring for 600 ticks", () =>
                {
                    var now = trace.Snapshot();
                    Runner.Require(!now.Lost, "the unreachable-flag recruit disappeared: " + trace.Describe());
                    if (now.TypeReady && ready < 0) ready = now.Ticks;
                    if (now.Position.X >= west && now.Position.X <= east && now.Position.Y >= north && now.Position.Y <= south)
                        lock (WorldActions.Engine()) inside |= RegressionRegion(now.Position) == fixture.RingInterior;
                    Runner.Require(!inside, "the recruit entered the closed ring: " + trace.Describe());
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < tick + 2000, "the recruit did not transform in time: " + trace.Describe());
                    return ready >= 0 && now.Ticks >= ready + 600;
                });
                AcceptLog.Info($"PATHFINDING_RALLY_UNREACHABLE flag={wallCenter} ring={west},{north}..{east},{south} " +
                    $"rallyTarget={trace.RallyTarget} {trace.Describe()}");
            }
            finally
            {
                trace?.Dispose();
                lock (WorldActions.Engine()) foreach (var r in recruits) RemoveRegressionActor(r.Id, r.Global);
            }
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
        }
    }
}
