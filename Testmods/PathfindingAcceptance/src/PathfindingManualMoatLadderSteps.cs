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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    // User report of 13.12.2026 on test_pathfinding.map with the improved manual commands and own moat crossing:
    // (A) the group on the moat island (own moat ring) gets the forbidden cursor on and behind the wall that carries the
    // map's own ladders, even the Macemen alone; stairs and the siege tower work. (B) After Stop the green destination
    // markers flash at the previous target for members that Vanilla spreads apart.
    //
    // The map's island units belong to map player 2, which only the editor lets the user command. The editor keeps the
    // authored ladder portals. For the route tests, replace the ladders from the dry shore with one new player ladder
    // at an authored site. The editor roundtrip scenario separately proves that the original portals are preserved.
    //
    // B: Stop (11E960 case 0x1F) zeroes the route (197950) but keeps the marker tile +0x934/+0x936 (typed
    // r_AttackMoveToTargetTileX/Y); a stacked member then gets a native unstack move (181890 -> F03C0 -> 196280) that
    // writes only the route target, and 1222A0 draws the persistent marker at +0x934 while a route remains. The step
    // evaluates exactly that draw condition per member and tick.
    internal static partial class PathfindingHoverSteps
    {
        private sealed class ManualLadderMember
        {
            internal int Id;
            internal uint Global;
            internal eChimps Type;
            internal (int X, int Y) Start;
            internal int Accepted, OnMoat, NativeClimb, SlotlessClimb, Arrived;
            internal uint ClimbedLadder;
            internal (int X, int Y) BeforeTarget;
        }

        private static int manualLadderPlayer, manualLadderEditorRestore = -1, manualLadderRecord;
        private static int manualLadderDryRegion, manualLadderIslandRegion, manualLadderCrestRegion, manualLadderWallOwner;
        private static (int X, int Y) manualLadderCrest, manualLadderBehind;
        private static List<ManualLadderMember> manualLadderIsland, manualLadderDry;

        private static void RegisterManualMoatLadderSteps()
        {
            RegisterEditorLadderSteps();
            Runner.Register("PathfindingEditorGroups.MoatClick", EditorMoatClick);
            Runner.Register("PathfindingManualMoatLadder.LoadEditorMap", ManualLadderLoadEditorMap);
            Runner.Register("PathfindingManualMoatLadder.Fixture", ManualLadderFixture);
            Runner.Register("PathfindingManualMoatLadder.Command", ManualLadderCommand);
            Runner.Register("PathfindingManualMoatLadder.StopMarkers", ManualLadderStopMarkers);
            Runner.Register("PathfindingManualMoatLadder.Restore", ManualLadderRestore);
        }

        // args: <map file name in the user's LocalLow Maps folder>. Same public sequence as FRONT_EditorSetup's Load.
        private static IEnumerable<Wait> ManualLadderLoadEditorMap(Step step)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow",
                "Firefly Studios", "Stronghold Crusader Definitive Edition", "Maps", step.Arg(0));
            return LoadManualLadderEditorMap(path);
        }

        private static IEnumerable<Wait> LoadManualLadderEditorMap(string path)
        {
            yield return new Until("main menu", GameSteps.MenuReady);
            Runner.Require(File.Exists(path), "editor map missing: " + path);
            var header = MapFileManager.Instance.GetFileInfoFromFileName(path, path, 0, true);
            Runner.Require(header != null && header.isMapEditable(), "Vanilla rejected the editor map header: " + path);
            long before = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            GameData.Instance.SetMissionTextFromHeader(header);
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.MapEditor);
            Director.instance.SetPausedState(false);
            Runner.Require(EditorDirector.instance.loadMapIntoEditor(header.filePath, header.standAlone_filename), "editor load failed");
            yield return new Until("editor mission of the loaded map", () => Interlocked.Read(ref FrameworkPlugin.StartedSession) != before &&
                FrameworkPlugin.LastContext != null && FrameworkPlugin.LastContext.IsEditor);
            AcceptLog.Info($"PATHFINDING_MANUAL_LADDER_EDITOR file={path} session={FrameworkPlugin.LastContext.SessionId} " +
                $"mode={FrameworkPlugin.LastContext.Mode.ToDiagnosticString()}");
        }

        // args: island=x,y dry=x,y dry-group=x,y behind=x,y. Fixes the editor player to the owner of the island group,
        // replaces the authored ladders between the dry shore and the crest with one player-built slotless ladder.
        private static IEnumerable<Wait> ManualLadderFixture(Step step)
        {
            RequireLocalEditor();
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            var island = TestMapTile(step, "island");
            var dry = TestMapTile(step, "dry");
            var dryGroup = TestMapTile(step, "dry-group");
            var behind = TestMapTile(step, "behind");
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the loaded map publishes its components", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            List<SlotlessLadderState.Ladder> authored;
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                manualLadderIslandRegion = RegressionRegion(island);
                manualLadderDryRegion = RegressionRegion(dry);
                Runner.Require(manualLadderIslandRegion > 0 && manualLadderDryRegion > 0 && manualLadderIslandRegion != manualLadderDryRegion,
                    $"the moat ring does not separate island {island}/{manualLadderIslandRegion} from dry {dry}/{manualLadderDryRegion}");
                manualLadderIsland = ManualLadderUnitsIn(manualLadderIslandRegion, island, 8, out manualLadderPlayer);
                Runner.Require(manualLadderPlayer > 0 && manualLadderIsland.Any(m => m.Type == eChimps.CHIMP_TYPE_MACEMAN),
                    "no pre-placed island group with Macemen: " + DescribeManualLadderMembers(manualLadderIsland));
                manualLadderDry = ManualLadderUnitsIn(manualLadderDryRegion, dryGroup, 3, out int dryOwner)
                    .Where(m => dryOwner == manualLadderPlayer).ToList();

                var director = EditorDirector.instance;
                if (manualLadderEditorRestore < 0) manualLadderEditorRestore = director.ActivePlayerID;
                director.SetEditorPlayerID(manualLadderPlayer);
                Runner.Require(director.ActivePlayerID == manualLadderPlayer && WorldActions.Local() == manualLadderPlayer,
                    $"the editor player setter declined {manualLadderPlayer}: active={director.ActivePlayerID}");
                owner = manualLadderPlayer;

                authored = ReadManualLadderSites();
                Runner.Require(authored.Count > 0, "no authored ladder connects the dry shore to a separate wall crest");
                var target = authored[0];
                manualLadderCrest = target.CrestTile;
                manualLadderCrestRegion = target.CrestComponent;
                manualLadderWallOwner = WallOwnerAt(manualLadderCrest.X, manualLadderCrest.Y);
                enemy = manualLadderWallOwner;
                manualLadderBehind = NearestFreeInRegion(behind, manualLadderCrestRegion, 6);
                Runner.Require(manualLadderBehind != default, $"no free ground of the crest component {manualLadderCrestRegion} near {behind}");
                foreach (var ladder in authored) RemoveRegressionActor(ladder.Id, ladder.GlobalId);
            }
            yield return new Until("Vanilla removed the old ladder portals", () =>
            {
                lock (WorldActions.Engine()) return ReadManualLadderSites().Count == 0 && IsFreeGround(authored[0].FootTile.X, authored[0].FootTile.Y);
            });
            manualLadderRecord = SpawnRegressionActor(owner, authored[0].FootTile, eChimps.CHIMP_TYPE_LADDERMAN);
            int ladderId = manualLadderRecord;
            yield return new Until("replacement ladderman leaves native initialization", () => IsAlive(ladderId));
            uint ladderGlobal = ReadRegressionActorIdentity(ladderId);
            lock (WorldActions.Engine())
            {
                var tribes = GameTribeManagerAPI.Instance;
                int tribe = EnsureRegressionTribe(owner, ladderId);
                int crestTile = GameTileManagerAPI.Instance.GetTileId(manualLadderCrest.X, manualLadderCrest.Y);
                Runner.Require(tribes.AttachLadderToWall(tribe, crestTile), $"the new player ladder could not attach to {manualLadderCrest}");
            }
            yield return new Until("replacement slotless ladder connects the shore and crest", () =>
            {
                lock (WorldActions.Engine())
                {
                    bool known = SlotlessLadderState.TryGet(ladderId, ladderGlobal, out var ladder, out bool accepting);
                    if (known && accepting && !ladder.Native &&
                        ladder.Connects(manualLadderDryRegion, manualLadderCrestRegion) && ladder.CrestTile == manualLadderCrest) return true;
                    Runner.Require(Runner.RemainingStepMs > 1000, $"replacement ladder does not connect dry={manualLadderDryRegion} and " +
                        $"crest={manualLadderCrestRegion}{manualLadderCrest}: known={known} accepting={accepting} ladder=[{ladder}] " +
                        $"foot={authored[0].FootTile} {DescribeLadderOrder(ladderId)}");
                    return false;
                }
            });
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                AcceptLog.Info($"PATHFINDING_MANUAL_LADDER_FIXTURE player={manualLadderPlayer} wallOwner={manualLadderWallOwner} " +
                    $"allied={players.IsPlayerAlliedTo(manualLadderPlayer, manualLadderWallOwner)} record={manualLadderRecord} crest={manualLadderCrest} " +
                    $"behind={manualLadderBehind} regions island={manualLadderIslandRegion} dry={manualLadderDryRegion} crest={manualLadderCrestRegion} " +
                    $"moatOwners=[{DescribeMoatOwners(island, 12)}] island=[{DescribeManualLadderMembers(manualLadderIsland)}] dryGroup=[{DescribeManualLadderMembers(manualLadderDry)}]");
            }
        }

        // The state and the ordered place (+0x918, +0x934/+0x936) of a ladderman.
        private static unsafe string DescribeLadderOrder(int id)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) return $"{id}/removed";
                ushort* state = &unit->r_AIState;
                return $"state=0x{*state:X} place=({state[14]},{state[15]}) ladderman=[{DescribeRegressionActor(id)}]";
            }
        }

        private static List<SlotlessLadderState.Ladder> ReadManualLadderSites()
        {
            var sites = new List<SlotlessLadderState.Ladder>();
            var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            for (int index = 1; index < records.Length; index++)
            {
                ref readonly PathConnectionRecord record = ref records[index];
                // Borrowed editor ladders can also have a Pathfinding approach entry. The live portal establishes their native model.
                if (record.r_IsActive == 0 || record.r_IsEnabledOrOpen == 0 || record.r_ConnectionClass != PathConnectionClass.LadderClimb ||
                    !SlotlessLadderState.TryGet(record.r_UnitId, record.r_SubjectGlobalId, out var ladder) || !ladder.Installed ||
                    ladder.FootComponent != manualLadderDryRegion || ladder.CrestComponent <= 0 ||
                    ladder.CrestComponent == manualLadderDryRegion || ladder.CrestComponent == manualLadderIslandRegion ||
                    !IsStressWall(GameTileManagerAPI.Instance, ladder.CrestTile.X, ladder.CrestTile.Y, WallOwnerAt(ladder.CrestTile.X, ladder.CrestTile.Y)))
                    continue;
                sites.Add(ladder);
            }
            return sites;
        }

        // Logs every active native connection record; returns how many are ladders.
        private static int LogNativeLadderRecords()
        {
            int ladders = 0;
            var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            for (int index = 1; index < records.Length; index++)
            {
                ref readonly PathConnectionRecord record = ref records[index];
                if (record.r_IsActive == 0) continue;
                if (record.r_ConnectionClass == PathConnectionClass.LadderClimb) ladders++;
                AcceptLog.Info($"PATHFINDING_MANUAL_LADDER_NATIVE record={index} class={record.r_ConnectionClass} enabled={record.r_IsEnabledOrOpen} " +
                    $"owner={record.r_OwnerOrAccessPlayerId} unit={record.r_UnitId}/{record.r_SubjectGlobalId} entry=({record.r_EntryTilePositionX},{record.r_EntryTilePositionY}) " +
                    $"exit=({record.r_ExitTilePositionX},{record.r_ExitTilePositionY}) A={record.r_PathComponentA} B={record.r_PathComponentB} " +
                    $"registered={record.r_RegisteredUnitCount} ladderman=[{DescribeRegressionActor(record.r_UnitId)}]");
            }
            return ladders;
        }

        // args: group=island-mixed|island-macemen|dry-macemen target=crest|behind [click] [deadline=<ticks>]
        // Expectation (BEF-04, BEF-05, WEG-05, GRP-01): the cursor offers Move/Climb; on click every Maceman receives the
        // order, crosses the own moat when it starts on the island, climbs the ladder and arrives; members without the
        // order keep their previous target.
        private static IEnumerable<Wait> ManualLadderCommand(Step step)
        {
            string group = step.Args.FirstOrDefault(a => a.StartsWith("group=", StringComparison.Ordinal))?.Substring(6);
            string kind = step.Args.FirstOrDefault(a => a.StartsWith("target=", StringComparison.Ordinal))?.Substring(7);
            bool click = step.Args.Contains("click");
            int deadline = step.Args.Where(a => a.StartsWith("deadline=", StringComparison.Ordinal))
                .Select(a => int.Parse(a.Substring(9), CultureInfo.InvariantCulture)).DefaultIfEmpty(9000).First();
            Runner.Require(manualLadderRecord != 0, "PathfindingManualMoatLadder.Fixture must run first");
            List<ManualLadderMember> members;
            switch (group)
            {
                case "island-mixed": members = manualLadderIsland; break;
                case "island-macemen": members = manualLadderIsland.Where(m => m.Type == eChimps.CHIMP_TYPE_MACEMAN).ToList(); break;
                case "dry-macemen": members = manualLadderDry.Where(m => m.Type == eChimps.CHIMP_TYPE_MACEMAN).ToList(); break;
                default: throw new StepFailure("unknown group " + group);
            }
            Runner.Require(kind == "crest" || kind == "behind", "unknown target " + kind);
            var tile = kind == "crest" ? manualLadderCrest : manualLadderBehind;
            int crestRegion = manualLadderCrestRegion, wallOwner = manualLadderWallOwner;
            Func<int, int, bool> surface = kind == "crest"
                ? (x, y) => IsStressWall(GameTileManagerAPI.Instance, x, y, wallOwner) && RegressionRegion((x, y)) == crestRegion
                : (Func<int, int, bool>)((x, y) => !IsStressWall(GameTileManagerAPI.Instance, x, y, wallOwner) && RegressionRegion((x, y)) == crestRegion);
            string label = $"{step.Id}:{group}->{kind}{tile}";
            lock (WorldActions.Engine())
            {
                members = members.Where(m => IsRegressionActorAlive(m.Id, m.Global)).ToList();
                foreach (var member in members)
                {
                    member.Accepted = member.OnMoat = member.NativeClimb = member.SlotlessClimb = member.Arrived = 0;
                    member.BeforeTarget = ReadRegressionOrder(member.Id, member.Global).Target;
                }
            }
            Runner.Require(members.Any(m => m.Type == eChimps.CHIMP_TYPE_MACEMAN), $"{label}: no living Maceman in the group");
            var macemen = members.Where(m => m.Type == eChimps.CHIMP_TYPE_MACEMAN).ToList();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            int clicked = 0, record = manualLadderRecord;
            bool finished = false;
            Action<int> observe = _ => ObserveManualLadderMembers(members, record, surface);
            var time = GameTimeManagerAPI.Instance;
            time.OnTick += observe;
            try
            {
                foreach (Wait wait in SelectRegressionActors(members.Select(m => m.Id).ToArray())) yield return wait;
                using var moves = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1 || Volatile.Read(ref clicked) == 0) return;
                    var member = members.FirstOrDefault(m => m.Id == args.UnitId);
                    if (member != null && surface(args.TileX, args.TileY)) Interlocked.CompareExchange(ref member.Accepted, 1, 0);
                });
                Func<bool> hover = kind == "crest"
                    ? () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0
                    : (Func<bool>)(() => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                        GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0);
                Interlocked.Exchange(ref clicked, click ? -1 : 0);
                foreach (Wait wait in RegressionClick(tile, hover, actual => cursor = actual, hoverOnly: _ => !click)) yield return wait;
                bool offered = IsKeepMoveFeedback(cursor);
                if (!offered) problems.Add($"cursor {cursor} offers no Move/Climb");
                if (click)
                {
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    Interlocked.Exchange(ref clicked, clickTick);
                    yield return new Until("every Maceman received the order or the dispatch window closed", () =>
                        macemen.All(m => Volatile.Read(ref m.Accepted) != 0) || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    var movers = members.Where(m => Volatile.Read(ref m.Accepted) != 0).ToList();
                    int lastLog = clickTick;
                    yield return new Until("every ordered member arrived on the target surface", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_MANUAL_LADDER_PROGRESS case={label} tick={now - clickTick} " +
                                $"arrived={movers.Count(m => Volatile.Read(ref m.Arrived) != 0)}/{movers.Count} [{DescribeManualLadderMembers(movers)}]");
                        }
                        return movers.All(m => Volatile.Read(ref m.Arrived) != 0) || now >= clickTick + deadline;
                    });
                    var missing = macemen.Where(m => m.Accepted == 0).Select(m => m.Id).ToList();
                    if (missing.Count > 0) problems.Add($"Macemen without an accepted order to the target: [{string.Join(",", missing)}]");
                    var late = movers.Where(m => m.Arrived == 0).Select(m => m.Id).ToList();
                    if (late.Count > 0) problems.Add($"ordered members without arrival after {deadline} ticks: [{string.Join(",", late)}]");
                    var noClimb = macemen.Where(m => m.Accepted != 0 && m.NativeClimb == 0 && m.SlotlessClimb == 0).Select(m => m.Id).ToList();
                    if (noClimb.Count > 0) problems.Add($"Macemen arrived without a recorded ladder climb: [{string.Join(",", noClimb)}]");
                    if (group.StartsWith("island", StringComparison.Ordinal))
                    {
                        var dryMovers = macemen.Where(m => m.Accepted != 0 && m.OnMoat == 0).Select(m => m.Id).ToList();
                        if (dryMovers.Count > 0) problems.Add($"island Macemen without contact with the own moat: [{string.Join(",", dryMovers)}]");
                    }
                    lock (WorldActions.Engine())
                        foreach (var member in members.Where(m => m.Accepted == 0 && IsRegressionActorAlive(m.Id, m.Global)))
                        {
                            var after = ReadRegressionOrder(member.Id, member.Global).Target;
                            if (after != member.BeforeTarget) problems.Add($"member {member.Id} without the order changed target {member.BeforeTarget} -> {after}");
                        }
                }
                finished = true;
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_MANUAL_LADDER_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"cursor={cursor} click={click} record={record} problems=[{string.Join("; ", problems)}] members=[{DescribeManualLadderMembers(members)}]");
            }
        }

        // args: start=x,y target=x,y [count=12] [observe=<ticks>]. Spawns a Maceman block of the editor player on the
        // dry ground, moves it by click, issues the HUD Stop (Troops_Stop, the same queued group command 0x1F as the
        // button) as soon as two moving members share a tile, and evaluates 1222A0's persistent-marker condition per
        // member and tick: countdown +0x78 != 0, or cursor < length while the last command is not 4/5/0x10.
        // Expectation of the report: no member shows its marker at the previous target after Stop.
        private static IEnumerable<Wait> ManualLadderStopMarkers(Step step)
        {
            Runner.Require(manualLadderPlayer > 0, "PathfindingManualMoatLadder.Fixture must run first");
            var start = TestMapTile(step, "start");
            var target = TestMapTile(step, "target");
            int count = step.Args.Where(a => a.StartsWith("count=", StringComparison.Ordinal))
                .Select(a => int.Parse(a.Substring(6), CultureInfo.InvariantCulture)).DefaultIfEmpty(12).First();
            int window = step.Args.Where(a => a.StartsWith("observe=", StringComparison.Ordinal))
                .Select(a => int.Parse(a.Substring(8), CultureInfo.InvariantCulture)).DefaultIfEmpty(400).First();
            List<(int X, int Y)> spawn;
            lock (WorldActions.Engine())
            {
                int region = RegressionRegion(start);
                Runner.Require(region > 0 && RegressionRegion(target) == region, $"start {start} and target {target} must share one dry component");
                spawn = Enumerable.Range(0, 7).SelectMany(r => Enumerable.Range(-r, 2 * r + 1)
                        .SelectMany(o => new[] { (X: start.X + o, Y: start.Y - r), (X: start.X + o, Y: start.Y + r),
                            (X: start.X - r, Y: start.Y + o), (X: start.X + r, Y: start.Y + o) }))
                    .Distinct().Where(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == region).Take(count).ToList();
                Runner.Require(spawn.Count == count, $"only {spawn.Count} free tiles of component {region} near {start}");
            }
            var ids = spawn.Select(p => SpawnRegressionActor(manualLadderPlayer, p, eChimps.CHIMP_TYPE_MACEMAN)).ToArray();
            yield return new Until("the Maceman block left native initialization", () => ids.All(IsAlive));
            var globals = ids.Select(ReadRegressionActorIdentity).ToArray();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var stale = new int[ids.Length];
            var visible = new int[ids.Length];
            var blockers = new List<(int Id, uint Global)>();
            var stackedAtStop = new bool[ids.Length];
            var unstacked = new bool[ids.Length];
            var stopped = new bool[ids.Length];
            var drawnTicks = new int[ids.Length];
            var unstackTicks = new int[ids.Length];
            var stopMarker = new (int X, int Y)[ids.Length];
            var problems = new List<string>();
            bool finished = false;
            int stopTick = 0;
            try
            {
                PathfindingStopMarkerSuppressed(0, 0); // binds the reflection contract before the per-tick sampler
                foreach (Wait wait in SelectRegressionActors(ids)) yield return wait;
                foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                    GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0, actual => cursor = actual)) yield return wait;
                int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                // Past the 16-tick click countdown, while the block still walks: the first tick on which two moving
                // members share a tile (the native unstack test compares the tile's registered unit, 181890).
                yield return new Until("two moving members share a tile", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < clickTick + 600, "no two moving members shared a tile within 600 ticks");
                        if (Volatile.Read(ref FrameworkPlugin.Ticks) < clickTick + 20) return false;
                        return ids.Select((id, i) => (id, i)).Count(e => StackedWhileMoving(e.id, globals[e.i])) > 0;
                    }
                });
                lock (WorldActions.Engine())
                {
                    for (int i = 0; i < ids.Length; i++)
                    {
                        stackedAtStop[i] = StackedWhileMoving(ids[i], globals[i]);
                        stopMarker[i] = ReadGroupMarker(ids[i], globals[i]);
                    }
                    // Run 043: with a free neighbour the native unstack (181890 -> F03C0 -> 196280) is a one-step route
                    // whose cursor already equals its length when 1222A0 draws, so no marker appears. The reported
                    // flashing needs a longer unstack leg: unselected blockers on every free neighbour of a stacked tile
                    // make the nearest free tile at least two steps away.
                    foreach (var tile in Enumerable.Range(0, ids.Length).Where(i => stackedAtStop[i])
                        .Select(i => PathfindingShiftOrders.Tile(ids[i])).Distinct().ToList())
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                var neighbour = (X: tile.X + dx, Y: tile.Y + dy);
                                if ((dx != 0 || dy != 0) && IsFreeGround(neighbour.X, neighbour.Y))
                                {
                                    int blocker = SpawnRegressionActor(manualLadderPlayer, neighbour, eChimps.CHIMP_TYPE_MACEMAN);
                                    blockers.Add((blocker, 0));
                                }
                            }
                }
                // Sampled on every simulation tick (run 042 sampled per frame at speed 250 and could miss the short
                // unstack legs). A member counts as stopped once Stop zeroed its route (197950); afterwards a route
                // again (cursor < length) toward another tile than the stop marker is the native unstack move.
                int local = WorldActions.Local();
                Action<int> sample = _ =>
                {
                    try
                    {
                        for (int i = 0; i < ids.Length; i++)
                        {
                            var state = ReadMarkerState(ids[i], globals[i], local);
                            if (!stopped[i]) { stopped[i] = state.Length == 0; continue; }
                            if (state.Routing && state.RouteTarget != stopMarker[i]) { unstacked[i] = true; unstackTicks[i]++; }
                            if (state.Drawn) drawnTicks[i]++;
                            if (state.Drawn && state.Marker == stopMarker[i] && state.RouteTarget != state.Marker)
                            {
                                // Vanilla would draw this marker at the previous target; Pathfinding's local filter
                                // (StopMarkerSuppression, B2) must hide it.
                                stale[i]++;
                                if (!PathfindingStopMarkerSuppressed(ids[i], globals[i])) visible[i]++;
                            }
                        }
                    }
                    catch (Exception error) { AcceptLog.Warn("PATHFINDING_MANUAL_STOP_SAMPLE_FAILED " + error.Message); }
                };
                var time = GameTimeManagerAPI.Instance;
                time.OnTick += sample;
                try
                {
                    EngineInterface.GameAction(Enums.GameActionCommand.Troops_Stop, 0, 0);
                    stopTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the observation window after Stop ended", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= stopTick + window);
                }
                finally { time.OnTick -= sample; }
                // The reported situation exists only if Vanilla's own draw condition held at the previous target for a
                // stacked, stopped, unstacking member; otherwise the case is a test failure, never a pass.
                int witnesses = Enumerable.Range(0, ids.Length).Count(i => stackedAtStop[i] && stopped[i] && unstackTicks[i] > 0 && stale[i] > 0);
                if (witnesses == 0)
                    problems.Add($"inconclusive: no stacked member drew its marker at the previous target while unstacking " +
                        $"(stacked={stackedAtStop.Count(s => s)} stopped={stopped.Count(s => s)} unstacked={unstacked.Count(u => u)} " +
                        $"vanillaStale={stale.Count(s => s > 0)} blockers={blockers.Count})");
                var flashing = Enumerable.Range(0, ids.Length).Where(i => visible[i] > 0).Select(i => $"{ids[i]}@{stopMarker[i]}x{visible[i]}").ToList();
                if (flashing.Count > 0) problems.Add($"markers left visible at the previous target after Stop: [{string.Join(",", flashing)}]");
                finished = true;
                Runner.Require(problems.Count == 0, $"{step.Id}: " + string.Join("; ", problems));
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_MANUAL_STOP_RESULT case={step.Id} finished={finished} pass={finished && problems.Count == 0} cursor={cursor} " +
                    $"stopTick={stopTick} problems=[{string.Join("; ", problems)}] members=[{string.Join("; ", Enumerable.Range(0, ids.Length).Select(i =>
                        $"{ids[i]}/{globals[i]} stacked={stackedAtStop[i]} stopped={stopped[i]} unstack={unstacked[i]}/{unstackTicks[i]} drawnTicks={drawnTicks[i]} vanillaStaleTicks={stale[i]} visibleStaleTicks={visible[i]} stopMarker={stopMarker[i]} now={DescribeRegressionActor(ids[i])}"))}]");
                for (int i = 0; i < ids.Length; i++) RemoveRegressionActor(ids[i], globals[i]);
                foreach (var blocker in blockers)
                {
                    try { RemoveRegressionActor(blocker.Id, ReadRegressionActorIdentity(blocker.Id)); }
                    catch (StepFailure error) { AcceptLog.Warn($"PATHFINDING_MANUAL_STOP_BLOCKER_CLEANUP {blocker.Id}: {error.Message}"); }
                }
            }
        }

        private static Func<int, uint, bool> stopMarkerSuppressed;

        // Pathfinding.StopMarkerSuppression.IsSuppressedMember (internal, read only) by reflection.
        private static bool PathfindingStopMarkerSuppressed(int id, uint global)
        {
            if (stopMarkerSuppressed == null)
            {
                var method = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Pathfinding.StopMarkerSuppression", false))
                    .FirstOrDefault(type => type != null)?.GetMethod("IsSuppressedMember",
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(int), typeof(uint) }, null);
                Runner.Require(method != null && method.ReturnType == typeof(bool), "Pathfinding.StopMarkerSuppression.IsSuppressedMember(int, uint) is missing");
                stopMarkerSuppressed = (Func<int, uint, bool>)Delegate.CreateDelegate(typeof(Func<int, uint, bool>), method);
            }
            return stopMarkerSuppressed(id, global);
        }

        private static IEnumerable<Wait> ManualLadderRestore(Step step)
        {
            int restore = manualLadderEditorRestore;
            manualLadderEditorRestore = -1;
            manualLadderRecord = manualLadderPlayer = 0;
            manualLadderIsland = manualLadderDry = null;
            if (restore >= 1 && EditorDirector.instance != null)
                lock (WorldActions.Engine()) EditorDirector.instance.SetEditorPlayerID(restore);
            AcceptLog.Info($"PATHFINDING_MANUAL_LADDER_RESTORE active={EditorDirector.instance?.ActivePlayerID}");
            yield break;
        }

        private static readonly HashSet<eChimps> ManualLadderNonMilitary = new HashSet<eChimps>
        {
            eChimps.CHIMP_TYPE_LADDERMAN, eChimps.CHIMP_TYPE_ENGINEER, eChimps.CHIMP_TYPE_PEASANT, eChimps.CHIMP_TYPE_LORD,
            eChimps.CHIMP_TYPE_SIEGE_TOWER, eChimps.CHIMP_TYPE_DEER
        };

        // Living military units of one owner in the given component within radius of the centre; the owner is the one
        // of the first such unit (the map's island and dry groups each belong to one player).
        private static IEnumerable<Wait> EditorFormationClick((int X, int Y) target, int hold, int shape = -1, bool dragPointer = false, bool climbing = false)
        {
            EnsureFormationInput();
            object formations = FormationRuntime();
            bool right = !ConfigSettings.Settings_SH1RTSControls;
            var entry = (BepInEx.Configuration.ConfigEntryBase)Member(formations, "formationConfig");
            object previous = entry.BoxedValue;
            int released = 0;
            var button = right ? UnityEngine.KeyCode.Mouse1 : UnityEngine.KeyCode.Mouse0;
            using var up = InputR3EventHooks.OnKeyUp.Observable.Subscribe(e =>
            {
                if (e.Key == button && e.Phase == EventHookPhase.Post) Interlocked.Exchange(ref released, 1);
            });
            try
            {
                if (shape >= 0) entry.BoxedValue = Enum.ToObject(previous.GetType(), shape);
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
                lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
                yield return new Until("formation move cursor", () => CursorMatchesTile(target) && IsKeepMoveFeedback(ReadCursorFeedback()));
                formationGesture = true;
                formationPointer = target;
                yield return NextFrame.Instance;
                formationKey = button;
                WriteFormationEngineEdge(right, press: true);
                int pressed = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("confirmed formation press", () =>
                {
                    if (Volatile.Read(ref FrameworkPlugin.Ticks) > pressed + 120)
                        throw new StepFailure($"Formation press not confirmed at {target}: {DescribeFormationDrag(formations)}");
                    return ReadFormationDrag(formations).Confirmed;
                });
                if (dragPointer)
                {
                    formationPointer = (target.X, target.Y + 4);
                    lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y + 4);
                    yield return new Until("explicit formation facing", () => ReadFormationDrag(formations).Facing);
                }
                if (!climbing)
                    yield return new Until("formation preview planned", () => Member(formations, "drag") is object active &&
                        (bool)Member(active, "PreviewAdmissionCaptured") && !(bool)Member(active, "PreviewDirty"));
                AcceptLog.Info($"EDITOR_FORMATION_PREVIEW shape={entry.BoxedValue} count={ReadFormationDrag(formations).Preview}");
                for (int i = 0; i < hold; i++) yield return NextFrame.Instance;
                formationKey = null;
                yield return new Until("KeyManager released the order button", () => Volatile.Read(ref released) != 0);
                WriteFormationEngineEdge(right, press: false);
                int retries = 0;
                yield return new Until("formation released", () =>
                {
                    object drag = Member(formations, "drag");
                    if (drag == null) return true;
                    if (!FormationReleaseEdgePending(right) && !(bool)Member(Member(drag, "ReleaseGate"), "VanillaReleaseClaimed"))
                    {
                        Runner.Require(++retries <= 3, DescribeFormationDrag(formations));
                        WriteFormationEngineEdge(right, press: false);
                    }
                    return false;
                });
            }
            finally
            {
                ResetFormationInput();
                if (shape >= 0) entry.BoxedValue = previous;
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
            }
        }

        private static IEnumerable<Wait> ExpectClimbingMarker(int id, (int X, int Y) target, Func<bool> climbing, uint? formationIdentity = null)
        {
            object commands = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            object renderer = Member(FormationRuntime(), "markerRenderer");
            int tile = GameTileManagerAPI.Instance.GetTileId(target.X, target.Y);
            bool sawOrder = false;
            yield return new Until($"green destination for climber {id} before landing", () =>
            {
                lock (WorldActions.Engine())
                {
                    Runner.Require(climbing(), $"unit {id} landed without a pending marker for {target}, staged={sawOrder}");
                    var orders = (System.Collections.IDictionary)Member(commands, "climbingMoveOrders");
                    object order = orders[id];
                    if (order == null) return false;
                    int x = (int)Member(order, "X"), y = (int)Member(order, "Y");
                    if (formationIdentity.HasValue)
                    {
                        // A block assigns individual destinations around the clicked anchor.
                        if (Convert.ToUInt32(Member(order, "GlobalId")) != formationIdentity.Value ||
                            (int)Member(order, "AnchorX") != target.X || (int)Member(order, "AnchorY") != target.Y)
                            return false;
                        Runner.Require(Chebyshev((x, y), target) <= 1, $"unexpected two-unit block target {x},{y} around {target}");
                        tile = GameTileManagerAPI.Instance.GetTileId(x, y);
                        if (!sawOrder) AcceptLog.Info($"CLIMB_SLOT actor={id}/{formationIdentity} anchor={target} slot={x},{y}");
                    }
                    else if (x != target.X || y != target.Y) return false;
                    sawOrder = true;
                    // OnVanillaDrawListReset clears the publication at the end of the render pass.
                    // Between frames the submitted records remain in the last staging buffer.
                    lock (Member(renderer, "stateRoot"))
                    {
                        if (!(bool)Member(renderer, "renderingActive") || (bool)Member(renderer, "failed")) return false;
                        object buffer = Member(renderer, "publishedOverflow") ?? Member(renderer, "stagingBuffer");
                        if (buffer == null) return false;
                        int index = (int)buffer.GetType().GetMethod("GetHead").Invoke(buffer, new object[] { tile });
                        if (index == 0) return false;
                        object record = buffer.GetType().GetMethod("GetRecord").Invoke(buffer, new object[] { index });
                        return (int)Member(record, "TileId") == tile && (int)Member(record, "Category") == 0x6B &&
                            (int)Member(record, "SpriteId") == 0x52 && (int)Member(record, "Layer") == 0xC &&
                            (int)Member(record, "VerticalOffset") == 6 && (int)Member(record, "Flags") == 2;
                    }
                }
            });
            AcceptLog.Info($"CLIMB_MARKER actor={id} anchor={target} markerTile={tile} beforeLanding=True");
        }

        private static IEnumerable<Wait> EditorMoatClick(Step step)
        {
            RequireLocalEditor();
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            var target = TestMapTile(step, "target");
            List<ManualLadderMember> actors;
            lock (WorldActions.Engine())
            {
                EditorDirector.instance.SetEditorPlayerID(2);
                owner = WorldActions.Local();
                Runner.Require(owner == 2, "Expected editor player 2");
                var centre = (X: 396, Y: 401);
                actors = ManualLadderUnitsIn(RegressionRegion(centre), centre, 8, out int player)
                    .Where(m => m.Type == eChimps.CHIMP_TYPE_MACEMAN).ToList();
                Runner.Require(player == owner && actors.Count > 0, "Missing island Macemen");
                if (step.Args.Contains("reverse")) actors.Reverse();
                AcceptLog.Info($"EDITOR_MOAT_CLICK player={owner} target={target} actors={DescribeManualLadderMembers(actors)}");
            }
            var centreTile = (X: 396, Y: 401);
            var start = GroupSquare(centreTile, 5).First(tile => RegressionRegion(tile) == RegressionRegion(centreTile)
                && IsFreeGround(tile.X, tile.Y) && Chebyshev(tile, target) > 4);
            int sword = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_SWORDSMAN);
            uint swordGlobal = ReadRegressionActorIdentity(sword);
            try
            {
                yield return new Until("Swordsman initialized on the island", () => IsAlive(sword));
                for (int run = 0; run < 10; run++)
                {
                    var goal = run % 2 == 0 ? target : (X: 398, Y: 394);
                    actors.Reverse();
                    var before = actors.Select(m => ReadRegressionOrder(m.Id, m.Global).Position).ToArray();
                    var selected = actors.Select(m => m.Id).ToList();
                    var prior = ReadRegressionOrder(sword, swordGlobal);
                    if (run >= 6) selected.Insert(run % 2 == 0 ? 0 : selected.Count, sword);
                    foreach (Wait wait in SelectRegressionActors(selected.ToArray())) yield return wait;
                    if (step.Args.Contains("formation"))
                    {
                        foreach (Wait wait in EditorFormationClick(goal, run % 4, run % 6, run >= 6)) yield return wait;
                    }
                    else
                    {
                        foreach (Wait wait in RegressionClick(goal, () => CursorMatchesTile(goal),
                            cursor => Runner.Require(IsKeepMoveFeedback(cursor), $"No Move cursor at {goal}: {cursor}"))) yield return wait;
                    }
                    yield return new Until($"every Maceman reaches a distinct marker near {goal}", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            var positions = actors.Select(m => ReadRegressionOrder(m.Id, m.Global).Position).ToArray();
                            return positions.Distinct().Count() == actors.Count && positions.Contains(goal) &&
                                positions.Select((p, i) => p != before[i] &&
                                    p == ReadGroupMarker(actors[i].Id, actors[i].Global) &&
                                    Math.Abs(p.X - goal.X) <= 3 && Math.Abs(p.Y - goal.Y) <= 3).All(ok => ok);
                        }
                    });
                    var held = ReadRegressionOrder(sword, swordGlobal);
                    Runner.Require(run < 6 || (held.Position == prior.Position && held.Target == prior.Target && held.AIOrder == prior.AIOrder),
                        $"ineligible Swordsman moved on moat order {run}: {held}");
                    AcceptLog.Info($"EDITOR_MOAT_ARRIVAL run={run} goal={goal} arrived={actors.Count}");
                }
            }
            finally { RemoveRegressionActor(sword, swordGlobal); }
        }

        private static unsafe List<ManualLadderMember> ManualLadderUnitsIn(int region, (int X, int Y) centre, int radius, out int player)
        {
            player = 0;
            var found = new List<ManualLadderMember>();
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId == 0 || unit->r_ControllableForPlayerId == 0 ||
                    ManualLadderNonMilitary.Contains(unit->r_UnitChimp)) continue;
                var tile = (X: (int)unit->r_CurrentTilePositionX, Y: (int)unit->r_CurrentTilePositionY);
                if (Math.Abs(tile.X - centre.X) > radius || Math.Abs(tile.Y - centre.Y) > radius || RegressionRegion(tile) != region) continue;
                if (player == 0) player = unit->r_ControllableForPlayerId;
                if (unit->r_ControllableForPlayerId != player) continue;
                found.Add(new ManualLadderMember { Id = index + 1, Global = unit->r_GlobalId, Type = unit->r_UnitChimp, Start = tile });
            }
            return found;
        }

        private static string DescribeManualLadderMembers(IEnumerable<ManualLadderMember> members) => string.Join("; ", members.Select(m =>
            $"{m.Id}/{m.Global}:{m.Type} start={m.Start} accepted={m.Accepted} moat={m.OnMoat} nativeClimb={m.NativeClimb} " +
            $"slotlessClimb={m.SlotlessClimb} ladder={m.ClimbedLadder} arrived={m.Arrived} now={DescribeRegressionActor(m.Id)}"));

        // Simulation tick: moat contact, a climb on the chosen native record or on any slotless ladder, arrival on the surface.
        private static unsafe void ObserveManualLadderMembers(List<ManualLadderMember> members, int record, Func<int, int, bool> surface)
        {
            try
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var member in members)
                {
                    if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) ||
                        unit->r_GlobalId != member.Global) continue;
                    int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                    if ((tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) & TilePropertyFlag.IsMoat) != 0) Interlocked.Exchange(ref member.OnMoat, 1);
                    // Any live ladder counts: DF720 ranks every ladder of the component pair from the member's own
                    // tile, so it may climb a neighbouring map ladder and walk along the crest (run 042: 24/26 reached
                    // record 1's exit without a climb on record 1).
                    if (SlotlessLadderState.TryGetClimbGlobal(unit, out uint climbed))
                    {
                        member.ClimbedLadder = climbed;
                        if (unit->r_SelectedConnectionRecordId != 0) Interlocked.Exchange(ref member.NativeClimb, unit->r_SelectedConnectionRecordId);
                        else Interlocked.Exchange(ref member.SlotlessClimb, 1);
                    }
                    if (Volatile.Read(ref member.Accepted) != 0 && surface(x, y) && unit->r_PathPlanStateBitFlags == 0)
                        Interlocked.Exchange(ref member.Arrived, 1);
                }
            }
            catch (Exception error) { AcceptLog.Warn("PATHFINDING_MANUAL_LADDER_OBSERVE_FAILED " + error.Message); }
        }

        private static unsafe bool StackedWhileMoving(int id, uint global)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global) return false;
            var tiles = GameTileManagerAPI.Instance;
            return unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength &&
                tiles.GetTileUnitId(tiles.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY)) != id;
        }

        // 1222A0 (LINEUP_MARKERS.md, 2026-12-11): a selected living member of the viewing player with +0x29C == 0 and
        // +0x354 == 0 draws the persistent marker at +0x2D8/+0x2DA while the countdown +0x78 runs, or while
        // cursor +0xF6 < length +0xF8 and the last tribe command +0x398 is neither 4, 5 nor 0x10.
        private static unsafe (bool Drawn, bool Routing, (int X, int Y) Marker, (int X, int Y) RouteTarget, int Length) ReadMarkerState(int id, uint global, int local)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global)
                return (false, false, (-1, -1), (-1, -1), -1);
            int order = unit->r_AI_LastIssuedTribeCommand;
            short countdown = unchecked((short)unit->N00000062);
            bool routing = unchecked((short)unit->r_CurrentPathPlanIndex) < unchecked((short)unit->r_PathPlanLength);
            bool route = routing && (uint)(order - 4) > 1 && order != 0x10;
            bool drawn = unit->r_IsKilledByProjectile == 0 && unit->r_AIObjectiveState == 0 &&
                unit->r_ControllableForPlayerId == local && (countdown != 0 || route);
            return (drawn, routing, (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY),
                (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2), unit->r_PathPlanLength);
        }

        private static int WallOwnerAt(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            return (tiles.GetWallOwnerLayer()[tiles.GetTileId(x, y)] & 7) + 1;
        }

        private static (int X, int Y) NearestFreeInRegion((int X, int Y) centre, int region, int radius)
        {
            for (int r = 0; r <= radius; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        var tile = (X: centre.X + dx, Y: centre.Y + dy);
                        if (IsFreeGround(tile.X, tile.Y) && RegressionRegion(tile) == region) return tile;
                    }
            return default;
        }

        private static unsafe string DescribeMoatOwners((int X, int Y) centre, int radius)
        {
            var tiles = GameTileManagerAPI.Instance;
            var owners = new SortedDictionary<string, int>();
            for (int y = centre.Y - radius; y <= centre.Y + radius; y++)
                for (int x = centre.X - radius; x <= centre.X + radius; x++)
                {
                    if (!IsGroupMoatTile(x, y)) continue;
                    string key = tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull
                        ? $"owner{work.Pointer->r_OwnerPlayerId}/progress{work.Pointer->r_Progress}" : "no-record";
                    owners[key] = owners.TryGetValue(key, out int count) ? count + 1 : 1;
                }
            return string.Join(" ", owners.Select(p => $"{p.Key}:{p.Value}"));
        }
    }
}
