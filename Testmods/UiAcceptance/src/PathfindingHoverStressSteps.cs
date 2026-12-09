using APIShared;
using APIShared.Pathfinding;
using APIShared.Simulation;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static int[] stressAssassins;
        private static (int X, int Y) stressGround;

        private static void RegisterStressSteps()
        {
            Runner.Register("PathfindingHover.ExtremeTroops", ExtremeTroops);
            Runner.Register("PathfindingHover.Stress800", Stress800);
            Runner.Register("PathfindingHover.MeasureStress", MeasureStress);
            Runner.Register("PathfindingHover.MeasureDispatch", MeasureStressDispatch);
            RegisterNativeHoverSteps();
        }

        private static IEnumerable<Wait> ExtremeTroops(Step step)
        {
            yield return new Until("skirmish lobby ready", () => MainViewModel.Instance.FRONTMultiplayer?.currentLobby != null);
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var setup = GameSteps.Read(typeof(FRONT_Multiplayer), lobby, "MPsetupData", BindingFlags.Instance)
                as EngineInterface.MultiplayerSetupData;
            Runner.Require(setup != null && lobby.currentLobby.isHost, "Vanilla Skirmish host setup is unavailable");
            if (setup.extreme_troops == 0) lobby.ButtonClicked("Settings_ExtremeTroops");
            if (MainViewModel.Instance.Show_MP_ExtremeWarning) lobby.ButtonClicked("CloseExtremeWarning");
            Runner.Require(setup.extreme_troops != 0, "Vanilla declined Extreme Troops");
        }

        private static IEnumerable<Wait> Stress800(Step step)
        {
            RequireCursorLayout();
            ReadEffectiveSettings(step.Arg(1, "") == "moats");
            Runner.Require(PeaceTimeState.TryGetActive(out bool peace) && !peace,
                "enemy Keep stress scenario requires peace time disabled");
            EnsureInstrumentation();
            var tiles = GameTileManagerAPI.Instance;
            Runner.Require(tiles.GetCurrentMapSize() == 800, "expected an 800-by-800 playable map");
            Runner.Require(GameData.Instance.lastGameState.chimps_limit == 9999, "Extreme Troops allocator did not reach the simulation");
            int count = step.Int(0, 2500);
            Runner.Require(count >= 2000 && count <= 5000, "stress scenario expects 2000 to 5000 Assassins");

            lock (HuntSteps.Engine()) PrepareStressKeep();
            int wallTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("wall updates observed by simulation", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= wallTick + 20);
            CheckWalls(enemy);
            lock (HuntSteps.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(force: true, out _, out string reason), reason);
                PrepareStressTroops(count);
                Runner.Require(IsRingReady(), "the wall ring did not separate the Keep approach from the troop's ground component");
            }
            var camera = GamePlayerManagerAPI.Instance;
            PerfectPixelWithZoom.instance.SetZoomImmediate(1f);
            camera.SetScreenCenterToTilePosition(new System.Numerics.Vector2(keepTile.X, keepTile.Y));
            yield return new Delay(350);
            AcceptLog.Info($"PATHFINDING_HOVER800_VIEW center={GameMap.instance.ScreenCentreTileX},{GameMap.instance.ScreenCentreTileY} zoom={PerfectPixelWithZoom.instance.getZoom():F2}");
        }

        private static unsafe void PrepareStressKeep()
        {
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            owner = HuntSteps.Local();
            enemy = Enumerable.Range(1, GamePlayerManagerAPI.MAX_PLAYERS)
                .FirstOrDefault(id => id != owner && players.GetPlayerKeepId(id) > 0 && !players.IsPlayerAlliedTo(owner, id));
            Runner.Require(enemy > 0, "the 800 map has no hostile Keep");
            GameBuilding* keep = BindFixtureKeep(enemy);
            int x = keep->r_TilePositionXBegin, y = keep->r_TilePositionYBegin;
            int size = (int)keep->r_OccupyTileGridSize;
            var door = players.GetPlayerKeepDoorPosition(enemy);
            int minX = Math.Min(x, door.X), maxX = Math.Max(x + size - 1, door.X);
            int minY = Math.Min(y, door.Y), maxY = Math.Max(y + size - 1, door.Y);
            bool found = false;
            for (int pad = 5; pad <= 23 && !found; pad++)
            {
                west = minX - pad;
                east = maxX + pad;
                north = minY - pad;
                south = maxY + pad;
                found = RingTiles().All(point => IsUsableWallTile(tiles, point.X, point.Y));
            }
            Runner.Require(found, $"no buildable wall perimeter surrounds enemy Keep {keepId} at {keepTile}");
            BuildWallRing(enemy);
            var buildings = GameBuildingManagerAPI.Instance;
            foreach (var point in RingTiles())
            {
                if (IsStressWall(tiles, point.X, point.Y)) continue;
                buildings.CreateWall(enemy, point.X, point.Y, point.X, point.Y, eMappers.MAPPER_WALL);
            }
            AcceptLog.Info($"PATHFINDING_HOVER800_TARGET map={tiles.GetCurrentMapSize()} keep={keepId}/{keepGlobal} enemy={enemy} tile={keepTile} door=({door.X},{door.Y}) walls=({west},{north})..({east},{south})");
        }

        private static bool IsUsableWallTile(GameTileManagerAPI tiles, int x, int y)
        {
            if (IsFreeGround(x, y)) return true;
            return IsStressWall(tiles, x, y);
        }

        private static bool IsStressWall(GameTileManagerAPI tiles, int x, int y, int wallOwner = 0)
        {
            if (!tiles.IsTileInsideMapBounds(x, y)) return false;
            int tile = tiles.GetTileId(x, y);
            return (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                (tiles.GetWallOwnerLayer()[tile] & 7) + 1 == (wallOwner == 0 ? enemy : wallOwner);
        }

        private static void PrepareStressTroops(int count)
        {
            var tiles = GameTileManagerAPI.Instance;
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(enemy);
            var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            ushort keepRegion = regions[tiles.GetTileId(door.X, door.Y)];
            Runner.Require(keepRegion != 0, "Keep approach has no ground component after refresh");
            var groups = new Dictionary<ushort, List<(int X, int Y)>>();
            List<(int X, int Y)> usable = null;
            var outside = new List<(int X, int Y)>();
            // Keep the roster on real dry ground outside the missile distance
            // allowance. Prefer one component, with one verified disconnected start for the ordinary soldier.
            for (int radius = 64; radius <= 260 && usable == null; radius++)
            {
                for (int x = keepTile.X - radius; x <= keepTile.X + radius && usable == null; x++)
                {
                    if (Math.Abs(x - keepTile.X) % 2 == 0)
                    {
                        AddStressSite(tiles, regions, groups, outside, keepRegion, x, keepTile.Y - radius, count, ref usable);
                        AddStressSite(tiles, regions, groups, outside, keepRegion, x, keepTile.Y + radius, count, ref usable);
                    }
                }
                for (int y = keepTile.Y - radius + 1; y < keepTile.Y + radius && usable == null; y++)
                {
                    if (Math.Abs(y - keepTile.Y) % 2 == 0)
                    {
                        AddStressSite(tiles, regions, groups, outside, keepRegion, keepTile.X - radius, y, count, ref usable);
                        AddStressSite(tiles, regions, groups, outside, keepRegion, keepTile.X + radius, y, count, ref usable);
                    }
                }
            }
            if (usable == null)
            {
                var preferred = groups.OrderByDescending(pair => pair.Value.Count).FirstOrDefault();
                Runner.Require(preferred.Value != null, $"no disconnected exterior ground found near Keep region {keepRegion}");
                usable = preferred.Value;
                if (usable.Count < count + 1)
                {
                    var existing = new HashSet<(int X, int Y)>(usable);
                    usable.AddRange(outside.Where(cell => !existing.Contains(cell)).Take(count + 1 - usable.Count));
                }
            }
            Runner.Require(usable.Count == count + 1, $"only {usable.Count} verified exterior spawn tiles were available");
            source = usable[0];
            soldierId = Spawn(source.X, source.Y, eChimps.CHIMP_TYPE_SPEARMAN);
            stressAssassins = new int[count];
            for (int i = 0; i < stressAssassins.Length; i++)
            {
                var cell = usable[i + 1];
                stressAssassins[i] = Spawn(cell.X, cell.Y, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            }
            var control = RingTiles().SelectMany(point => new[] { (point.X - 1, point.Y), (point.X + 1, point.Y),
                (point.X, point.Y - 1), (point.X, point.Y + 1) }).FirstOrDefault(point => IsFreeGround(point.Item1, point.Item2));
            Runner.Require(control != default, "no ordinary nearby control tile for stationary hover");
            stressGround = control;
            var cohortComponents = new HashSet<ushort>();
            foreach (var cell in usable) cohortComponents.Add(regions[tiles.GetTileId(cell.X, cell.Y)]);
            AcceptLog.Info($"PATHFINDING_HOVER800_ROSTER selected={count + 1} assassins={count} ordinary=1 source={source} sourceRegion={regions[tiles.GetTileId(source.X, source.Y)]} keepRegion={keepRegion} components={cohortComponents.Count} ground={stressGround}");
        }

        private static void AddStressSite(GameTileManagerAPI tiles, Span<ushort> regions,
            Dictionary<ushort, List<(int X, int Y)>> groups, List<(int X, int Y)> outside, ushort keepRegion, int x, int y, int count,
            ref List<(int X, int Y)> usable)
        {
            if (usable != null || !IsFreeGround(x, y)) return;
            int id = tiles.GetTileId(x, y);
            ushort region = regions[id];
            if (region == 0) return;
            if (outside.Count < (count + 1) * 2) outside.Add((x, y));
            if (region == keepRegion) return;
            if (!groups.TryGetValue(region, out var cells))
            {
                cells = new List<(int X, int Y)>();
                groups.Add(region, cells);
            }
            cells.Add((x, y));
            if (cells.Count == count + 1) usable = cells;
        }

        private static IEnumerable<Wait> MeasureStress(Step step)
        {
            string cohort = step.Arg(0);
            Runner.Require(stressAssassins != null, "stress roster not prepared");
            bool mixed = cohort != "assassins";
            int[] selection = cohort == "portal" ? new[] { portalSoldier } : mixed ? new[] { soldierId }.Concat(stressAssassins).ToArray() : stressAssassins;
            var ids = new HashSet<int>(selection);
            Runner.Require(ids.Count == selection.Length, "stress fixture unit IDs are not unique");
            int representative = mixed ? soldierId : selection[0];
            int selectedAt = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selection.ToList()), "stress selection refused");
            yield return new Until("all stress units selected", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= selectedAt + 4 && StressSelectionMatches(ids, out _));

            bool insideWall = cohort == "wall-ground";
            var target = cohort == "portal" ? portalGround : cohort == "ground" ? stressGround : insideWall
                ? InteriorGround().First(p => p.X > west + 1 && p.X < east - 1 && p.Y > north + 1 && p.Y < south - 1)
                : keepTile;
            int expectedBuilding = cohort == "ground" || cohort == "portal" || insideWall ? 0 : keepId;
            var observed = new HoverMeasurement { Native = traceNativeHover ? new NativeHoverCounts() : null };
            long[] gateBefore = traceNativeHover ? GateHoverCounters() : null;
            var frames = new long[10000];
            int frameCount = 0, lastFrame = -1;
            long lastStamp = 0;
            lock (HuntSteps.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            try
            {
                yield return new Until("stress hover published by native cursor", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        return GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == expectedBuilding &&
                            (expectedBuilding != 0 || CursorMatchesTile(target));
                    }
                });
                int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                Runner.Require(StressSelectionMatches(ids, out long fingerprint), "stress selection changed before measurement");
                AcceptLog.Info($"PATHFINDING_HOVER800_BEGIN cohort={cohort} tick={start} target={target} building={expectedBuilding} selected={ids.Count} orderHash={fingerprint:X16}");
                // The first sample begins after the native cursor publishes this target.
                Volatile.Write(ref measurement, observed);
                yield return new Until("stationary stress hover measured", () =>
                {
                    int frame = Time.frameCount;
                    if (lastFrame != frame)
                    {
                        long now = Stopwatch.GetTimestamp();
                        if (lastStamp != 0 && frameCount < frames.Length) frames[frameCount++] = now - lastStamp;
                        lastFrame = frame;
                        lastStamp = now;
                    }
                    return Volatile.Read(ref UiAcceptancePlugin.Ticks) >= start + step.Int(1, 200);
                });
                Volatile.Write(ref measurement, null);
                (int File, int Image, int Command, int Detail) feedback;
                lock (HuntSteps.Engine())
                {
                    Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == expectedBuilding &&
                        (expectedBuilding != 0 || CursorMatchesTile(target)) && StressSelectionMatches(ids, out _),
                        "stress hover or selection changed during sampling");
                    feedback = ReadCursorFeedback();
                    AcceptLog.Info($"PATHFINDING_HOVER800_END cohort={cohort} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)} target={target} building={expectedBuilding} feedback={feedback}");
                }
                observed.Log("800-" + cohort);
                observed.Native?.Log(cohort, gateBefore);
                Runner.Require(frameCount > 1, "stress scenario did not capture Unity frame intervals");
                double elapsedSeconds = frames.Take(frameCount).Sum() / (double)Stopwatch.Frequency;
                string timing = HoverMeasurement.ReportTimes(frames, frameCount, "frame");
                AcceptLog.Info(FormattableString.Invariant($"PATHFINDING_HOVER800_FRAMES cohort={cohort} selected={ids.Count} frames={frameCount} sampleWindow=after-target-publication meanFps={frameCount / elapsedSeconds:F2} {timing}"));
                if (cohort == "mixed")
                    foreach (Wait wait in DirectStressSamples(ids, representative)) yield return wait;
                observed.Native?.CheckSearchCoverage(cohort, observed.EngineFullProbes, gateBefore);
                if (insideWall)
                    Runner.Require(feedback == (0x6B, 0, 1, 0) || feedback == (0x6B, 0x20, 9, 0),
                        $"mixed stress selection lost reachable ground behind the wall: {feedback}");
                if (expectedBuilding == keepId)
                    Runner.Require(IsKeepMoveFeedback(feedback),
                        $"stress selection lost the Keep movement cursor behind the wall: {feedback}");
            }
            finally
            {
                Volatile.Write(ref measurement, null);
                lock (HuntSteps.Engine()) InputSteps.ClearMapHover();
            }
        }

        private static bool StressSelectionMatches(HashSet<int> ids, out long fingerprint)
        {
            fingerprint = 1469598103934665603L;
            if (!LocalSelectionAPI.TryCapture(owner, out var live) || live.Count != ids.Count) return false;
            for (int i = 0; i < live.Count; i++)
            {
                int id = live[i].UnitId;
                if (!ids.Contains(id)) return false;
                fingerprint = unchecked((fingerprint ^ id) * 1099511628211L);
            }
            return true;
        }

        private static IEnumerable<Wait> MeasureStressDispatch(Step step)
        {
            bool keep = step.Arg(0) == "keep";
            bool mass = keep || step.Arg(0) == "mass";
            var target = keep ? keepTile : stressGround;
            int[] selection;
            if (mass)
                selection = new[] { soldierId }.Concat(stressAssassins).ToArray();
            else
            {
                lock (HuntSteps.Engine())
                {
                    var start = FindSingleDispatchStart(target);
                    selection = new[] { Spawn(start.X, start.Y, eChimps.CHIMP_TYPE_SPEARMAN) };
                }
            }
            var ids = new HashSet<int>(selection);
            int selectedAt = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selection.ToList()), "dispatch selection refused");
            yield return new Until("dispatch selection published", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= selectedAt + 4 &&
                StressSelectionMatches(ids, out _));
            int tribe;
            int leader;
            long selectionHash;
            ulong startHash;
            lock (HuntSteps.Engine())
            {
                tribe = RegressionTribe(selection[0]);
                bool rosterMatches = StressSelectionMatches(ids, out selectionHash);
                Runner.Require(tribe > 0 && rosterMatches,
                    "the measured selection lost its native tribe or roster");
                leader = GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe);
                Runner.Require(ids.Contains(leader), "the measured tribe leader is outside the selection");
                startHash = FingerprintDispatchStarts(selection);
            }
            InputSteps.HoverMapTile(target.X, target.Y);
            long pre = 0, post = 0, result = 0;
            TribeMoveType observedMode = default;
            short observedPatrol = 0;
            bool observedNewOrder = false;
            var dispatchTarget = target;
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.TribeId != tribe || args.TileX != dispatchTarget.X || args.TileY != dispatchTarget.Y) return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    if (Volatile.Read(ref pre) != 0) return;
                    observedMode = args.MoveType;
                    observedPatrol = args.IsPatrolPath;
                    observedNewOrder = args.IsNewOrder;
                    Interlocked.Exchange(ref pre, Stopwatch.GetTimestamp());
                }
                else if (Volatile.Read(ref pre) != 0 && Volatile.Read(ref post) == 0)
                {
                    Volatile.Write(ref result, args.ReturnValue);
                    Interlocked.CompareExchange(ref post, Stopwatch.GetTimestamp(), 0);
                }
            });
            try
            {
                int hoverTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("dispatch hover published", () =>
                {
                    lock (HuntSteps.Engine()) return Volatile.Read(ref UiAcceptancePlugin.Ticks) >= hoverTick + 3 &&
                        (keep ? GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId : CursorMatchesTile(target));
                });
                var feedback = ReadCursorFeedback();
                Runner.Require(keep ? IsKeepMoveFeedback(feedback) : feedback == (0x6B, 0, 1, 0),
                    $"dispatch target needs Move feedback: {feedback}");
                if (keep) dispatchTarget = ReadKeepMoveDestination();
                long click = Stopwatch.GetTimestamp();
                foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls))
                    yield return wait;
                yield return new Until("native dispatch completes", () => Volatile.Read(ref post) != 0);
                Runner.Require(Volatile.Read(ref pre) >= click && Volatile.Read(ref result) > 0, "native dispatch did not accept the measured click");
                double milliseconds = 1000.0 / Stopwatch.Frequency;
                string timing = FormattableString.Invariant($"clickToPostMs={(post-click)*milliseconds:F3} groupMs={(post-pre)*milliseconds:F3}");
                AcceptLog.Info($"PATHFINDING_DISPATCH_TIMING selected={ids.Count} target={target} destination={dispatchTarget} {timing} " +
                    $"tribe={tribe} leader={leader} orderHash={selectionHash:X16} startHash={startHash:X16} " +
                    $"mode={observedMode} patrol={observedPatrol} newOrder={observedNewOrder}");
            }
            finally { InputSteps.ClearMapHover(); }
        }

        private static unsafe ulong FingerprintDispatchStarts(int[] selection)
        {
            ulong hash = 14695981039346656037UL;
            foreach (int id in selection)
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit),
                    $"measured dispatch actor {id} is no longer alive");
                hash = unchecked((hash ^ unit->r_CurrentPositionTileId) * 1099511628211UL);
                hash = unchecked((hash ^ unit->r_NextPositionTileId2) * 1099511628211UL);
                hash = unchecked((hash ^ unit->r_PathPlanStateBitFlags) * 1099511628211UL);
            }
            return hash;
        }

        private static (int X, int Y) FindSingleDispatchStart((int X, int Y) target)
        {
            var tiles = GameTileManagerAPI.Instance;
            var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            ushort targetRegion = regions[tiles.GetTileId(target.X, target.Y)];
            Runner.Require(targetRegion != 0, "the dispatch target has no native path component");
            for (int y = target.Y - 6; y <= target.Y + 6; y++)
            for (int x = target.X - 6; x <= target.X + 6; x++)
                if ((x, y) != target && IsFreeGround(x, y) && regions[tiles.GetTileId(x, y)] == targetRegion)
                    return (x, y);
            throw new StepFailure("no free single-unit start in the dispatch target component");
        }

        internal static unsafe bool CursorMatchesTile((int X, int Y) tile)
        {
            var cursor = GamePlayerManagerAPI.Instance.GetCursorManager();
            return !cursor.IsNull && cursor.Pointer->r_MouseTileX == tile.X && cursor.Pointer->r_MouseTileY == tile.Y;
        }

        private static IEnumerable<Wait> DirectStressSamples(HashSet<int> ids, int representative)
        {
            const int sampleCount = 24;
            var durations = new long[sampleCount];
            int allowed = 0, rejected = 0;
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            for (int i = 0; i < durations.Length; i++)
            {
                yield return new Until("fresh simulation tick for direct stress probe", () =>
                    Volatile.Read(ref UiAcceptancePlugin.Ticks) > tick);
                var sample = DirectStressSample(ids, representative);
                tick = sample.Tick;
                durations[i] = sample.Elapsed;
                if (sample.Result > 0) allowed++;
                else if (sample.Result == 0) rejected++;
            }
            string timing = HoverMeasurement.ReportTimes(durations, durations.Length, "directCursor");
            AcceptLog.Info($"PATHFINDING_HOVER800_DIRECT selected={ids.Count} target={keepId}/{keepGlobal} representative={representative} allow={allowed} deny={rejected} other={sampleCount - allowed - rejected} {timing}");
        }

        private static unsafe (int Tick, int Result, long Elapsed) DirectStressSample(HashSet<int> ids, int representative)
        {
            lock (HuntSteps.Engine())
            {
                RequireKeep();
                Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId &&
                    StressSelectionMatches(ids, out _) && IsAlive(representative),
                    "direct stress samples lost the actual Keep hover or selected group");
                IntPtr manager = (IntPtr)GameBuildingManagerAPI.Instance.GetBuildingManager().Pointer;
                Runner.Require(manager != IntPtr.Zero, "building manager unavailable");
                int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                long started = Stopwatch.GetTimestamp();
                int result = directQuery(manager, keepId, representative);
                return (tick, result, Stopwatch.GetTimestamp() - started);
            }
        }
    }
}
