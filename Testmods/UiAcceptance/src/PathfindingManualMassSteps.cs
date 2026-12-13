using APIShared;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace UiAcceptance
{
    // User finding 13.12.2026 on test_pathfinding.map: the ~750 Macemen the map places together were sent as one
    // group onto a wall crest. With Pathfinding and improved manual commands every member went onto the crest when the
    // wall had stairs or a siege tower (Vanilla spreads them in front of it); with ladders only as many as fit went,
    // and the click lagged. These steps rebuild that world for the local player and measure per wall kind:
    //  - how many members get the order (requested target +0xE8 changed), how many have a route, where their
    //    destinations lie (crest, stairs, tower deck, ground) and where they stand later;
    //  - the cost of the click (Pathfinding admission and slot methods, native Pre->Post, tick and frame gaps) and of
    //    a short post window (landing replans, route fields), then tick/frame gaps only.
    // The same steps run with Pathfinding EnableMod=false as the Vanilla control (mode=vanilla).
    // The mod cases and pure Maceman controls assert destination distribution and actual ladder arrivals. The mixed
    // Vanilla cases and the timings are comparative. The tick hook only stamps the tick window, members are sampled
    // every `sample` ticks, and the method wrappers are removed after the post window.
    internal static partial class PathfindingHoverSteps
    {
        private static List<(int X, int Y)> massTiles = new List<(int X, int Y)>();
        private static int massRegion;
        private static string massMode = "";
        private static readonly List<(int Id, uint Global)> massLadders = new List<(int Id, uint Global)>();

        // Per-member and per-command costs beyond PerfMethods: the native probe body, route-field expansion, the slot
        // search, the landing replan after a slotless climb and the per-member destination writes at dispatch.
        private static readonly string[] MassExtraMethods =
        {
            "ProbeNativePathWithLadderSegments", "AdvanceFastField", "CaptureGroundSlots", "TryApplyRouteGraphReplan",
            "TryApplySlotlessGroupDestination", "ApplyDefaultGroupDestination"
        };

        private static void RegisterManualMassSteps()
        {
            Runner.Register("PathfindingManualMass.Fixture", MassFixture);
            Runner.Register("PathfindingManualMass.Ladders", MassLadders);
            Runner.Register("PathfindingManualMass.Tower", MassTower);
            Runner.Register("PathfindingManualMass.Move", MassMove);
        }

        // ---- World -------------------------------------------------------------------------------------

        // args: mode=mod|vanilla scan=x0,y0,x1,y1. Captures the tiles of the largest foreign Maceman tribe (the map's
        // group, owned by the absent map player after the slot remap), removes every foreign unit, the AI's military
        // (map spearmen push ladders) and foreign siege towers, then keeps the captured tiles of one path component.
        private static IEnumerable<Wait> MassFixture(Step step)
        {
            var args = PerfArgs(step);
            Runner.Require(args.TryGetValue("mode", out massMode) && (massMode == "mod" || massMode == "vanilla"),
                "PathfindingManualMass.Fixture needs mode=mod|vanilla");
            int[] scan = TestMapArg(step, "scan", 4);
            RequireCursorLayout();
            object settings = GameSteps.ResolveStatic("Pathfinding.PathfindingPlugin::processRoot.Settings");
            Runner.Require(settings != null, "Pathfinding settings are not available");
            string[] names = { "EnableMod", "EnableImprovedManualUnitCommands", "EnableFriendlyMoatTraversal", "EnablePathfindingCore", "EnableMoveFormationEnhancements" };
            var values = names.ToDictionary(name => name, name => settings.GetType().GetProperty(name)?.GetValue(settings, null));
            Runner.Require(Equals(values["EnableMod"], massMode == "mod"), $"Pathfinding EnableMod={values["EnableMod"]} does not match mode={massMode}");
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_SETTINGS mode={massMode} {string.Join(" ", values.Select(pair => $"{pair.Key}={pair.Value}"))}");
            PrepareRegressionWallReference();
            testMapScanBox = (scan[0], scan[1], scan[2], scan[3]);
            massLadders.Clear();
            massTiles = new List<(int X, int Y)>();
            massRegion = 0;
            List<(int X, int Y)> captured;
            List<(int Id, uint Global)> removed, towers;
            lock (HuntSteps.Engine())
            {
                captured = CaptureMassMacemen();
                removed = RemoveTestMapForeignUnits(out string summary);
                towers = DeleteTestMapForeignTowers();
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_WORLD owner={owner} enemy={enemy} removedUnits={removed.Count} [{summary}] " +
                    $"deletedTowers=[{string.Join(",", towers.Select(t => $"{t.Id}/{t.Global}"))}]");
            }
            yield return new Until("foreign map units and foreign siege towers left the world", () =>
            {
                lock (HuntSteps.Engine())
                    return removed.All(u => RegressionIdentityRemoved(u.Id, u.Global)) && towers.All(t => !IsTestMapBuildingLive(t.Id, t.Global));
            });
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the cleared map is published", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 20);
            lock (HuntSteps.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                var free = captured.Where(p => IsFreeGround(p.X, p.Y)).ToList();
                var regions = free.GroupBy(RegressionRegion).OrderByDescending(group => group.Count()).ToList();
                Runner.Require(regions.Count > 0 && regions[0].Key > 0, $"none of the {captured.Count} captured Maceman tiles is free ground");
                massRegion = regions[0].Key;
                massTiles = free.Where(p => RegressionRegion(p) == massRegion).ToList();
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_FIXTURE mode={massMode} captured={captured.Count} free={free.Count} " +
                    $"region={massRegion} tiles={massTiles.Count} regions=[{string.Join(" ", regions.Select(g => $"{g.Key}:{g.Count()}"))}] " +
                    $"bbox=({massTiles.Min(p => p.X)},{massTiles.Min(p => p.Y)})-({massTiles.Max(p => p.X)},{massTiles.Max(p => p.Y)})");
            }
        }

        // Tiles of the largest tribe of living Macemen owned by a third party, in global-id order.
        private static unsafe List<(int X, int Y)> CaptureMassMacemen()
        {
            var tribes = new Dictionary<int, List<(uint Global, int X, int Y)>>();
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            int owners = 0;
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId == 0 ||
                    unit->r_UnitChimp != eChimps.CHIMP_TYPE_MACEMAN) continue;
                int player = unit->r_ControllableForPlayerId;
                if (player == 0 || player == owner || player == enemy) continue;
                owners |= 1 << player;
                if (!tribes.TryGetValue(unit->r_TribeId, out var list)) tribes.Add(unit->r_TribeId, list = new List<(uint, int, int)>());
                list.Add((unit->r_GlobalId, unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY));
            }
            Runner.Require(tribes.Count > 0, "the map has no foreign Macemen (expected the map player's Maceman group)");
            var largest = tribes.OrderByDescending(pair => pair.Value.Count).First();
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_CAPTURE ownersMask={owners} tribes=[{string.Join(" ", tribes.OrderByDescending(p => p.Value.Count).Select(p => $"{p.Key}:{p.Value.Count}"))}] " +
                $"chosen={largest.Key} count={largest.Value.Count}");
            return largest.Value.OrderBy(m => m.Global).Select(m => (m.X, m.Y)).ToList();
        }

        // args: crest=x,y ladders=wallX,wallY>footX,footY;... Own ladders on a hostile wall whose crest component the
        // Maceman tiles reach only by ladder. Slotless (mod) or native (vanilla): both must connect foot and crest.
        private static IEnumerable<Wait> MassLadders(Step step)
        {
            var args = PerfArgs(step);
            args.TryGetValue("crest", out string crestText);
            args.TryGetValue("ladders", out string ladderText);
            Runner.Require(crestText != null && ladderText != null, "PathfindingManualMass.Ladders needs crest=x,y and ladders=wx,wy>fx,fy;...");
            var crest = MassTile(crestText);
            var sites = ladderText.Split(';').Select(pair => pair.Split('>')).Select(parts => (Wall: MassTile(parts[0]), Foot: MassTile(parts[1]))).ToList();
            int crestRegion;
            lock (HuntSteps.Engine())
            {
                Runner.Require(massTiles.Count > 0, "PathfindingManualMass.Fixture must run first");
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                crestRegion = RegressionRegion(crest);
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, crest.X, crest.Y) && crestRegion > 0 && crestRegion != massRegion,
                    $"ladder crest {crest} must be a hostile wall outside the Maceman component ({crestRegion}/{massRegion})");
                foreach (var site in sites)
                    Runner.Require(IsStressWall(GameTileManagerAPI.Instance, site.Wall.X, site.Wall.Y) && RegressionRegion(site.Wall) == crestRegion &&
                        IsFreeGround(site.Foot.X, site.Foot.Y) && RegressionRegion(site.Foot) == massRegion,
                        $"ladder site wall={site.Wall} foot={site.Foot} needs the crest component and a free foot in the Maceman component");
            }
            massLadders.Clear();
            foreach (var site in sites)
            {
                int id = SpawnRegressionActor(owner, site.Foot, eChimps.CHIMP_TYPE_LADDERMAN);
                yield return new Until("ladderman leaves native initialization", () => IsAlive(id));
                uint global = ReadRegressionActorIdentity(id);
                lock (HuntSteps.Engine())
                {
                    int tribe = EnsureRegressionTribe(owner, id);
                    Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, GameTileManagerAPI.Instance.GetTileId(site.Wall.X, site.Wall.Y)),
                        $"native AttachLadderToWall rejected {site.Wall}");
                }
                massLadders.Add((id, global));
            }
            int start = Volatile.Read(ref UiAcceptancePlugin.Ticks), checkedTick = start;
            bool installed = false;
            // SlotlessLadderState reads through reflection; sample every 10 ticks only.
            yield return new Until("every own ladder connects the Maceman component and the crest", () =>
            {
                int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                Runner.Require(now < start + 3000, "the own ladders did not install within 3000 ticks: " +
                    string.Join(" | ", massLadders.Select(l => SlotlessLadderState.Describe(l.Id, l.Global))));
                if (now < checkedTick + 10) return installed;
                checkedTick = now;
                lock (HuntSteps.Engine())
                    installed = massLadders.All(l => SlotlessLadderState.TryGet(l.Id, l.Global, out var ladder) && ladder.Installed &&
                        ladder.Connects(massRegion, crestRegion));
                return installed;
            });
            lock (HuntSteps.Engine())
                foreach (var ladder in massLadders)
                    AcceptLog.Info($"PATHFINDING_MANUAL_MASS_LADDER mode={massMode} [{SlotlessLadderState.Describe(ladder.Id, ladder.Global)}] " +
                        $"nativeRecord={DescribeNativeLadderRecord(ladder.Id)} components={massRegion}/{crestRegion}");
        }

        // args: wall=x,y spawn=x,y crew=x,y|x,y|x,y|x,y. The own siege tower against a hostile wall, as
        // PathfindingTestMap.SiegeTower but bound to the Maceman component instead of the map fixture.
        private static IEnumerable<Wait> MassTower(Step step)
        {
            var wall = TestMapTile(step, "wall");
            var spawn = TestMapTile(step, "spawn");
            string crewArg = step.Args.FirstOrDefault(a => a.StartsWith("crew=", StringComparison.Ordinal));
            Runner.Require(crewArg != null, "PathfindingManualMass.Tower needs crew=x,y|x,y|x,y|x,y");
            var crewTiles = crewArg.Substring(5).Split('|').Select(MassTile).ToList();
            lock (HuntSteps.Engine())
            {
                Runner.Require(massTiles.Count > 0 && groupTowerBuilding == 0, "the mass fixture is missing or a tower is already deployed");
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, wall.X, wall.Y), $"siege tower target {wall} is not a hostile wall tile");
                Runner.Require(GroupSquare(spawn, 1).All(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == massRegion),
                    $"no free 3x3 ground in the Maceman component for the siege tower at {spawn}");
                Runner.Require(crewTiles.Count == 4 && crewTiles.All(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == massRegion),
                    "the four engineer tiles must be free ground in the Maceman component");
            }
            int towerUnit = SpawnRegressionActor(owner, spawn, eChimps.CHIMP_TYPE_SIEGE_TOWER);
            int[] crew = crewTiles.Select(tile => SpawnRegressionActor(owner, tile, eChimps.CHIMP_TYPE_ENGINEER)).ToArray();
            yield return new Until("siege tower and engineers leave native initialization", () => IsAlive(towerUnit) && crew.All(IsAlive));
            uint towerGlobal = ReadRegressionActorIdentity(towerUnit);
            uint[] crewGlobals = crew.Select(ReadRegressionActorIdentity).ToArray();
            lock (HuntSteps.Engine())
                foreach (int engineer in crew)
                    Runner.Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(EnsureRegressionTribe(owner, engineer), towerUnit, unchecked((int)towerGlobal)),
                        $"native ManSiegeEquipment rejected engineer {engineer}");
            int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("four engineers mounted the siege tower", () =>
            {
                Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < start + 1500, "the engineers did not mount the siege tower within 1500 ticks");
                return crew.Select((id, i) => IsGroupEngineerMounted(id, crewGlobals[i])).All(value => value);
            });
            lock (HuntSteps.Engine())
                Runner.Require(GameTribeManagerAPI.Instance.AttackWall(EnsureRegressionTribe(owner, towerUnit), GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    "native AttackWall rejected the manned siege tower");
            start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the own siege tower deployed against the wall", () =>
            {
                Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < start + 4000, "the siege tower did not deploy within 4000 ticks");
                lock (HuntSteps.Engine()) return FindTestMapTower(wall);
            });
            int published = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("deployed tower geometry is published", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= published + 25);
            lock (HuntSteps.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                int deck = RegressionRegion(groupTowerWall);
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_TOWER mode={massMode} building={groupTowerBuilding}/{groupTowerGlobal} unit={towerUnit}/{towerGlobal} " +
                    $"wall={wall} deck={groupTowerWall} components mass={massRegion} deck={deck}");
                Runner.Require(deck > 0 && deck == massRegion, $"the deployed tower deck is not joined to the Maceman component ({deck}/{massRegion})");
            }
        }

        // ---- Measurement -------------------------------------------------------------------------------

        private struct MassMember
        {
            internal int Id;
            internal uint Global;
            internal (int X, int Y) Spawn, Requested, Marker;
        }

        // Surface classes of a tile: 0 crest (wall), 1 stairs, 2 siege tower deck, 3 other building, 4 ground.
        // TilePropertyFlag.Stairs includes IsWall, so classify stairs first.
        private static readonly string[] MassSurfaceNames = { "wall", "stairs", "tower", "building", "ground" };

        private static unsafe int MassSurface(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y)) return 4;
            int tile = tiles.GetTileId(x, y);
            TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
            if ((flags & TilePropertyFlag.IsStairs) != 0) return 1;
            if ((flags & TilePropertyFlag.IsWall) != 0) return 0;
            int building = tiles.GetTileBuildingId(tile);
            if (building > 0)
                return BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) && entry != null &&
                    entry->r_BuildingType == eStructs.STRUCT_SIEGE_TOWER ? 2 : 3;
            return 4;
        }

        // args: target=x,y|auto-stairs|tower kind=stairs|tower|ladder [count=750 hover=60 click=120 post=600 observe=3000 sample=500]
        private static IEnumerable<Wait> MassMove(Step step)
        {
            var args = PerfArgs(step);
            args.TryGetValue("target", out string targetText);
            args.TryGetValue("kind", out string kind);
            Runner.Require(targetText != null && (kind == "stairs" || kind == "tower" || kind == "ladder"),
                "PathfindingManualMass.Move needs target=x,y|auto-stairs|tower and kind=stairs|tower|ladder");
            // knights=<n>: riders that cannot stand on a wall crest, so the member rule excludes them (mixed group,
            // as a player selecting more than the Macemen). With exclusions Pathfinding dispatches every member
            // itself (PrepareDefaultGroupDestinations); without them Vanilla 11B520 assigns the slots.
            int knights = PerfInt(args, "knights", 0);
            int count = PerfInt(args, "count", 750), hoverFrames = PerfInt(args, "hover", 60), clickTicks = PerfInt(args, "click", 120);
            int postTicks = PerfInt(args, "post", 600), observeTicks = PerfInt(args, "observe", 3000), sampleTicks = PerfInt(args, "sample", 500);
            string label = step.Id;
            (int X, int Y) target;
            int targetRegion;
            List<(int X, int Y)> tiles, riderTiles;
            lock (HuntSteps.Engine())
            {
                Runner.Require(massTiles.Count > 0, "PathfindingManualMass.Fixture must run first");
                Runner.Require(targetText != "tower" || groupTowerBuilding != 0, "the siege tower is not deployed");
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                target = targetText == "tower" ? groupTowerWall : targetText == "auto-stairs" ? FindMassStairsCrest() : MassTile(targetText);
                targetRegion = RegressionRegion(target);
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, target.X, target.Y) && targetRegion > 0, $"target {target} is not a hostile wall crest");
                // Stairs and tower join crest and ground into one component; a ladder crest stays separate.
                Runner.Require(kind == "ladder" ? targetRegion != massRegion : targetRegion == massRegion,
                    $"{kind} target {target} has component {targetRegion}, Maceman component {massRegion}");
                tiles = massTiles.Where(p => IsFreeGround(p.X, p.Y)).Take(count).ToList();
                var used = new HashSet<(int X, int Y)>(tiles);
                int x0 = massTiles.Min(p => p.X), y0 = massTiles.Min(p => p.Y), x1 = massTiles.Max(p => p.X), y1 = massTiles.Max(p => p.Y);
                riderTiles = new List<(int X, int Y)>();
                for (int y = y0 - 3; y <= y1 + 3 && riderTiles.Count < knights; y++)
                for (int x = x0 - 3; x <= x1 + 3 && riderTiles.Count < knights; x++)
                    if (!used.Contains((x, y)) && IsFreeGround(x, y) && RegressionRegion((x, y)) == massRegion) riderTiles.Add((x, y));
                Runner.Require(riderTiles.Count == knights, $"only {riderTiles.Count} of {knights} rider tiles near the Maceman group");
            }
            Runner.Require(tiles.Count == count, $"only {tiles.Count} of the requested {count} Maceman tiles are free");
            var actors = PerfSpawn(tiles, eChimps.CHIMP_TYPE_MACEMAN);
            actors.AddRange(PerfSpawn(riderTiles, eChimps.CHIMP_TYPE_KNIGHT));
            tiles.AddRange(riderTiles);
            var members = new MassMember[actors.Count];
            int macemen = actors.Count - knights;
            int[] ladderPeak = kind == "ladder" ? new int[massLadders.Count] : Array.Empty<int>();
            (int Ordered, int Routed, int RoutedInRegion, int Distinct, int RiderOrders, int[] RoutedSurfaces) orders = default;
            (int InRegion, int Dead, int[] Surfaces) final = default;
            var click = new PerfClick();
            var time = GameTimeManagerAPI.Instance;
            Action<int> onTick = _ => perfWindow?.Tick();
            bool finished = false;
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                lock (HuntSteps.Engine())
                    for (int i = 0; i < actors.Count; i++)
                        members[i] = ReadMassMember(actors[i].Id, actors[i].Global, tiles[i]);
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_SETUP case={label} mode={massMode} kind={kind} target={target} targetRegion={targetRegion} " +
                    $"massRegion={massRegion} members={actors.Count} knights={knights} tribe={tribe} ladders={massLadders.Count} tower={groupTowerBuilding}");
                BeginMassPerf();
                time.OnTick += onTick;
                foreach (Wait wait in PerfHoverAndClick(label, target, () => CursorMatchesTile(target), tribe, hoverFrames, clickTicks, click)) yield return wait;
                LogMassCost(label, click);
                int clickTick = click.ClickTick;
                lock (HuntSteps.Engine())
                {
                    orders = LogMassOrders(label, members, macemen, target, targetRegion);
                    SampleMassLadderLoad(ladderPeak);
                }
                int nextSample = clickTick + sampleTicks;
                bool postClosed = false;
                yield return new Until("the observation window elapsed", () =>
                {
                    int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    if (!postClosed && now >= clickTick + clickTicks + postTicks)
                    {
                        postClosed = true;
                        LogGroupPerfWindow(label, "post");
                        LogGroupPerfMethods(label, "post");
                        UnpatchMassMethods();
                    }
                    if (now >= nextSample)
                    {
                        nextSample += sampleTicks;
                        lock (HuntSteps.Engine())
                        {
                            LogMassSample(label, "sample", now - clickTick, members, targetRegion);
                            SampleMassLadderLoad(ladderPeak);
                        }
                    }
                    return now >= clickTick + observeTicks;
                });
                if (!postClosed) { LogGroupPerfWindow(label, "post"); LogGroupPerfMethods(label, "post"); }
                else LogGroupPerfWindow(label, "settle");
                lock (HuntSteps.Engine())
                {
                    final = LogMassSample(label, "final", Volatile.Read(ref UiAcceptancePlugin.Ticks) - clickTick, members, targetRegion);
                    SampleMassLadderLoad(ladderPeak);
                }
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_RESULT case={label} mode={massMode} kind={kind} finished={finished} delivered={click.Delivered} result={click.Result}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(actors)) yield return wait;
            if (ladderPeak.Length != 0)
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_LADDER_LOAD case={label} sampledPeak=[{string.Join(",", ladderPeak)}]");
            // Vanilla lets the mixed selection's leader determine admission and can redirect the whole group.
            if (massMode == "vanilla" && knights != 0) yield break;

            Runner.Require(click.Delivered, $"{label}: the group Move was not delivered (result={click.Result})");
            Runner.Require(final.Dead == 0, $"{label}: {final.Dead} members died or disappeared in the movement fixture");
            if (kind == "ladder")
            {
                int expected = Math.Min(macemen, ladderPeak.Length * SlotlessLadderState.ParticipantLimit);
                Runner.Require(ladderPeak.Length != 0 && ladderPeak.All(load => load <= SlotlessLadderState.ParticipantLimit) &&
                    final.InRegion == expected && final.Surfaces[0] > 0,
                    $"{label}: expected {expected} arrivals via the installed ladders, got {final.InRegion} " +
                    $"with {final.Surfaces[0]} on the crest and sampled loads [{string.Join(",", ladderPeak)}]");
                yield break;
            }

            int transition = kind == "stairs" ? 1 : 2;
            Runner.Require(orders.RiderOrders == 0 && orders.Ordered == macemen && orders.Routed == macemen &&
                orders.RoutedInRegion == macemen && orders.Distinct == macemen,
                $"{label}: expected one distinct reachable slot per Maceman ({macemen}), got ordered={orders.Ordered} " +
                $"routed={orders.Routed} inComponent={orders.RoutedInRegion} distinct={orders.Distinct} riderOrders={orders.RiderOrders}");
            Runner.Require(orders.RoutedSurfaces[0] > 0 && orders.RoutedSurfaces[transition] > 0 && orders.RoutedSurfaces[4] > 0 &&
                final.Surfaces[0] > 0 && final.Surfaces[4] > knights,
                $"{label}: expected routes spread over crest, {MassSurfaceNames[transition]} and ground, " +
                $"got routed=[{MassJoin(orders.RoutedSurfaces)}] final=[{MassJoin(final.Surfaces)}]");
        }

        private static void SampleMassLadderLoad(int[] peak)
        {
            for (int i = 0; i < peak.Length; i++)
            {
                var identity = massLadders[i];
                Runner.Require(SlotlessLadderState.TryGet(identity.Id, identity.Global, out var ladder) && ladder.Installed,
                    $"mass-test ladder {identity.Id}/{identity.Global} disappeared during the observation");
                peak[i] = Math.Max(peak[i], ladder.Participants);
            }
        }

        private static unsafe MassMember ReadMassMember(int id, uint global, (int X, int Y) spawn)
        {
            var member = new MassMember { Id = id, Global = global, Spawn = spawn };
            if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global)
            {
                member.Requested = (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2);
                member.Marker = (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY);
            }
            return member;
        }

        // Orders right after the click window: requested target (+0xE8, written by 196280 even when routing fails),
        // destination marker, route present, and the surface and component of each requested target.
        private static unsafe (int Ordered, int Routed, int RoutedInRegion, int Distinct, int RiderOrders, int[] RoutedSurfaces)
            LogMassOrders(string label, MassMember[] members, int macemen, (int X, int Y) target, int targetRegion)
        {
            int ordered = 0, routed = 0, atClicked = 0, inTargetRegion = 0, routedInRegion = 0, riderOrders = 0, dead = 0;
            var surfaces = new int[MassSurfaceNames.Length];
            var routedSurfaces = new int[MassSurfaceNames.Length];
            var distinct = new HashSet<(int X, int Y)>();
            for (int i = 0; i < members.Length; i++)
            {
                MassMember member = members[i];
                if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_GlobalId != member.Global) { dead++; continue; }
                var requested = ((int)unit->r_TargetTilePositionX2, (int)unit->r_TargetTilePositionY2);
                var marker = ((int)unit->r_AttackMoveToTargetTileX, (int)unit->r_AttackMoveToTargetTileY);
                if (requested == member.Requested && marker == member.Marker) continue;
                ordered++;
                if (i >= macemen) riderOrders++;
                distinct.Add(requested);
                if (requested == target) atClicked++;
                bool inRegion = RegressionRegion(requested) == targetRegion;
                if (inRegion) inTargetRegion++;
                int surface = MassSurface(requested.Item1, requested.Item2);
                surfaces[surface]++;
                if (unit->r_PathPlanLength > 0)
                {
                    routed++;
                    routedSurfaces[surface]++;
                    if (inRegion) routedInRegion++;
                }
            }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_ORDERS case={label} mode={massMode} members={members.Length} ordered={ordered} routed={routed} " +
                $"unchanged={members.Length - ordered - dead} dead={dead} distinctTargets={distinct.Count} atClicked={atClicked} inTargetRegion={inTargetRegion} " +
                $"routedInTargetRegion={routedInRegion} riderOrders={riderOrders} " +
                $"requested=[{MassJoin(surfaces)}] routedRequested=[{MassJoin(routedSurfaces)}]");
            return (ordered, routed, routedInRegion, distinct.Count, riderOrders, routedSurfaces);
        }

        private static unsafe (int InRegion, int Dead, int[] Surfaces) LogMassSample(
            string label, string phase, int tick, MassMember[] members, int targetRegion)
        {
            int moved = 0, routed = 0, inTargetRegion = 0, dead = 0;
            var surfaces = new int[MassSurfaceNames.Length];
            foreach (MassMember member in members)
            {
                if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_GlobalId != member.Global) { dead++; continue; }
                int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                if ((x, y) != member.Spawn) moved++;
                if (unit->r_PathPlanLength > 0 && unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength) routed++;
                if (RegressionRegion((x, y)) == targetRegion) inTargetRegion++;
                surfaces[MassSurface(x, y)]++;
            }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_{phase.ToUpperInvariant()} case={label} mode={massMode} tick={tick} moved={moved} walking={routed} " +
                $"inTargetRegion={inTargetRegion} dead={dead} position=[{MassJoin(surfaces)}]");
            return (inTargetRegion, dead, surfaces);
        }

        private static string MassJoin(int[] counts) =>
            string.Join(" ", counts.Select((value, index) => $"{MassSurfaceNames[index]}={value}"));

        // Per-member hot spots of the click (all wrapped callers summed).
        private static void LogMassCost(string label, PerfClick click)
        {
            var stats = click.Click;
            if (stats == null) return;
            string Part(string method) =>
                $"{method}Calls={PerfAll(stats, method).Calls} {method}Ms={PerfF(PerfSum(stats, method), "F3")} {method}MaxMs={PerfF(PerfMaxAll(stats, method), "F3")}";
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_COST case={label} mode={massMode} " +
                $"clickToPostMs={PerfF(click.PostStamp == 0 ? -1 : PerfMs(click.PostStamp - click.ClickStamp), "F3")} " +
                $"preToPostMs={PerfF(click.PreStamp == 0 || click.PostStamp == 0 ? -1 : PerfMs(click.PostStamp - click.PreStamp), "F3")} " +
                $"clickTickMaxMs={PerfF(click.ClickWindow.TickMax, "F3")} clickFrameMaxMs={PerfF(click.ClickWindow.FrameMax, "F3")} " +
                $"{Part("BeginManualGroupAdmission")} {Part("EvaluateMoveMembersByRule")} {Part("ProbeMoveMemberNative")} " +
                $"{Part("ProbeNativePathWithLadderSegments")} {Part("ClassifyMemberRoute")} {Part("ClassifyManualRoute")} {Part("AdvanceFastField")} " +
                $"{Part("TrySelectLadder")} {Part("PrepareDefaultGroupDestinations")} {Part("CaptureGroundSlots")} {Part("TryAcceptMemberSlot")} " +
                $"{Part("ApplyDefaultGroupDestination")} {Part("TryApplySlotlessGroupDestination")} {Part("TryApplyRouteGraphReplan")}");
        }

        // PerfMethods plus MassExtraMethods. Without a live Pathfinding command runtime (should not happen with
        // EnableMod=false, but the Vanilla control must not depend on it) only frames and ticks are measured.
        private static void BeginMassPerf()
        {
            try { BeginGroupPerf(); }
            catch (StepFailure failure) when (massMode == "vanilla" && perfPatches == null && perfWindow == null)
            {
                lock (perfGate) { perfStats.Clear(); perfActive = true; }
                perfWindow = new PerfWindow();
                Application.onBeforeRender += PerfFrameHook;
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_PERF methods=unavailable reason={failure.Message}");
                return;
            }
            var prefix = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPrefix));
            var plain = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfix));
            var flag = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfixBool));
            List<MethodInfo> extras = PerfResolveMethods(MassExtraMethods);
            lock (HuntSteps.Engine())
                foreach (MethodInfo method in extras)
                {
                    MethodInfo postfix = method.ReturnType == typeof(bool) ? flag : plain;
                    UiAcceptancePlugin.Harmony.Patch(method, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                    perfPatches.Add((method, prefix, postfix));
                }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_PERF extra={extras.Count} missing=[{string.Join(",", MassExtraMethods.Where(n => extras.All(m => m.Name != n)))}]");
        }

        // Ends the per-call wrappers (each call allocates its key) but keeps the frame and tick window.
        private static void UnpatchMassMethods()
        {
            var patches = perfPatches;
            perfPatches = null;
            lock (perfGate) { perfActive = false; perfStats.Clear(); }
            if (patches == null) return;
            lock (HuntSteps.Engine())
                foreach (var patch in patches)
                {
                    UiAcceptancePlugin.Harmony.Unpatch(patch.Target, patch.Prefix);
                    UiAcceptancePlugin.Harmony.Unpatch(patch.Target, patch.Postfix);
                }
        }

        private static readonly (int X, int Y, PackedPathDirection Outbound, PackedPathDirection Inbound)[] MassStairEdges =
        {
            (0, -1, PackedPathDirection.North, PackedPathDirection.South),
            (1, -1, PackedPathDirection.NorthEast, PackedPathDirection.SouthWest),
            (1, 0, PackedPathDirection.East, PackedPathDirection.West),
            (1, 1, PackedPathDirection.SouthEast, PackedPathDirection.NorthWest),
            (0, 1, PackedPathDirection.South, PackedPathDirection.North),
            (-1, 1, PackedPathDirection.SouthWest, PackedPathDirection.NorthEast),
            (-1, 0, PackedPathDirection.West, PackedPathDirection.East),
            (-1, -1, PackedPathDirection.NorthWest, PackedPathDirection.SouthEast)
        };

        // The enclosure crest from run 043 was disconnected after tower removal. Take the nearest crest in the
        // fixture scan that has native walk edges through stairs to free ground and back (ties by y, then x).
        private static (int X, int Y) FindMassStairsCrest()
        {
            var tiles = GameTileManagerAPI.Instance;
            int cx = (massTiles.Min(p => p.X) + massTiles.Max(p => p.X)) / 2, cy = (massTiles.Min(p => p.Y) + massTiles.Max(p => p.Y)) / 2;
            (int X, int Y) best = default, foot = default;
            int bestDistance = int.MaxValue;
            for (int y = testMapScanBox.Y0; y <= testMapScanBox.Y1; y++)
            for (int x = testMapScanBox.X0; x <= testMapScanBox.X1; x++)
            {
                int distance = Math.Max(Math.Abs(x - cx), Math.Abs(y - cy));
                if (distance >= bestDistance || !IsStressWall(tiles, x, y) || RegressionRegion((x, y)) != massRegion ||
                    !TryFindMassStairFoot(tiles, (x, y), out var candidateFoot)) continue;
                best = (x, y);
                foot = candidateFoot;
                bestDistance = distance;
            }
            Runner.Require(bestDistance != int.MaxValue, $"no hostile wall crest has a usable stair transition in the Maceman component {massRegion}");
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_STAIRS crest={best} foot={foot} distance={bestDistance} groupCentre=({cx},{cy}) component={massRegion}");
            return best;
        }

        private static bool TryFindMassStairFoot(GameTileManagerAPI tiles, (int X, int Y) crest, out (int X, int Y) foot)
        {
            var pathing = GamePathingManagerAPI.Instance;
            var stairs = new Queue<(int X, int Y)>();
            var seen = new HashSet<(int X, int Y)> { crest };
            stairs.Enqueue(crest);
            while (stairs.Count != 0)
            {
                var from = stairs.Dequeue();
                foreach (var edge in MassStairEdges)
                {
                    var to = (X: from.X + edge.X, Y: from.Y + edge.Y);
                    if (!pathing.HasPathEdge(from.X, from.Y, edge.Outbound) || !tiles.IsTileInsideMapBounds(to.X, to.Y) ||
                        !pathing.HasPathEdge(to.X, to.Y, edge.Inbound) || RegressionRegion(to) != massRegion) continue;
                    if ((tiles.GetTilePropertyFlag(tiles.GetTileId(to.X, to.Y)) & TilePropertyFlag.IsStairs) != 0)
                    {
                        if (seen.Add(to)) stairs.Enqueue(to);
                    }
                    else if (from != crest && IsFreeGround(to.X, to.Y))
                    {
                        foot = to;
                        return true;
                    }
                }
            }
            foot = default;
            return false;
        }

        private static (int X, int Y) MassTile(string text)
        {
            int[] v = text.Split(',').Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
            Runner.Require(v.Length == 2, $"'{text}' is not a tile x,y");
            return (v[0], v[1]);
        }
    }
}
