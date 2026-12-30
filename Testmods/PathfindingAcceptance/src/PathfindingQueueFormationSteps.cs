using APIShared;
using APIShared.Patching;
using APIShared.Units;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace InGameTestFramework
{
    // Pathfinding FOR-01 (formation through the game's input path), QUE-01/02 (Shift queue lifecycle) and the GRP-04
    // remainder (one-pass Shift chain, members Vanilla itself skips). Reuses the hostile ring, own moat island and
    // own ladder of the group-rule fixtures.
    internal static partial class PathfindingHoverSteps
    {
        private static List<GroupActor> replayGroup;
        private static (int X, int Y) replayDestination;
        private static (int Id, uint Global) replayTarget;

        private static string AttackSave => System.IO.Path.Combine(ConfigSettings.GetSavesPath(),
            "SerpAcceptance-" + AcceptLog.RunId + ".sav");

        private static void SaveAttack()
        {
            string path = AttackSave;
            Runner.Require(!System.IO.File.Exists(path), "unexpected queue save");
            var location = CameraControls2D.instance.getScreenXYForSaveCentring(
                (int)((float)(UnityEngine.Screen.width / 64) / PerfectPixelWithZoom.instance.getZoom()),
                (int)((float)(UnityEngine.Screen.height / 16) / PerfectPixelWithZoom.instance.getZoom()));
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            Runner.Require(EngineInterface.SaveSaveGame(path, location.x, location.y, x, y, false, false, false) &&
                System.IO.File.Exists(path), "cannot save pending attack");
        }

        private static IEnumerable<Wait> ReplayAttack(Step step)
        {
            Runner.Require(replayGroup != null, "missing reference group");
            foreach (var wait in GameSteps.LoadSave(new Step { Id = step.Id, Args = new[] { AttackSave } })) yield return wait;
            Runner.Require(ReadRegressionActorIdentity(replayTarget.Id) == replayTarget.Global &&
                replayGroup.All(a => ReadRegressionActorIdentity(a.Id) == a.Global), "actors changed on load");
            var queues = QueueCohorts();
            int count = QueueCohortCount(queues);
            bool attacking = replayGroup.Any(a => ReadRegressionOrder(a.Id, a.Global).AIOrder == (int)TribeAICommand.AttackUnit);
            RemoveRegressionActor(replayTarget.Id, replayTarget.Global);
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("follow-up observation", () => AllNear(replayGroup, replayDestination) ||
                Volatile.Read(ref FrameworkPlugin.Ticks) - start > 1200);
            bool reached = AllNear(replayGroup, replayDestination);
            AcceptLog.Info($"QUEUE_REPLAY cohorts={count} attack={attacking} reached={reached} remaining={QueueCohortCount(queues)}");
            Runner.Require(attacking && reached && QueueCohortCount(queues) == 0, "queued destination not reproduced on load");
        }

        private static void RegisterQueueFormationSteps()
        {
            Runner.Register("PathfindingQueue.Replay", ReplayAttack);
            Runner.Register("PathfindingFormation.Input", FormationInputCase);
            Runner.Register("Economy.Breach", BreachEconomy);
            Runner.Register("Economy.Compare", CompareActiveEconomy);
            Runner.Register("Economy.CaptureGate", CaptureEconomyGate);
            Runner.Register("Economy.Check", CheckActiveEconomy);
            Runner.Register("Economy.Save", SaveActiveEconomy);
            Runner.Register("Economy.Load", LoadActiveEconomy);
            Runner.Register("PathfindingVariants.Register", RegisterVariants);
            Runner.Register("PathfindingVariants.Check", CheckVariants);
            Runner.Register("PathfindingVariants.Pace", CheckVariantPace);
            Runner.Register("PathfindingVariants.Range", CheckVariantRange);
            Runner.Register("PathfindingVariants.Save", SaveMarkedVariant);
            Runner.Register("PathfindingVariants.Reload", ReloadMarkedVariant);
            RegisterLadderInfantrySteps();
            Runner.Register("PathfindingQueue.Case", QueueLifecycleCase);
            Runner.Register("PathfindingGroupPatrol.Once", GroupPatrolOnce);
            Runner.Register("PathfindingGroupPatrol.Skipped", GroupPatrolSkipped);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Formation input. Pathfinding's formation starts on the Script Extender key events that KeyManager.Update
        // raises for the command mouse button, takes its anchor and facing from GameMap.CalcMapTileFromMousePos(
        // Input.mousePosition) and claims the release from EditorDirector's engine mouse fields. The test feeds those
        // three seams instead of the Windows mouse: KeyManager reads a held synthetic button, the map pointer maps to a
        // fixed tile, and the release edge is written where EditorDirector.Update writes it. The native press edge stays
        // masked by the map hover (InputSteps.AfterMouseState), like every other hover click of this test mod.
        private static KeyCode? formationKey, formationModifier;
        private static (int X, int Y)? formationPointer;
        private static bool formationDirectorPatched;
        private static bool formationGesture, formationOverUi, formationInputPatched, formationKeyApplied;
        private static readonly MethodInfo InputGetKey = AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) });
        private static MethodInfo KeyManagerUpdate => AccessTools.Method(typeof(KeyManager), "Update");

        private static void EnsureFormationInput()
        {
            if (!formationInputPatched)
            {
                formationInputPatched = true;
                // Validate first so a changed game fails here instead of silently never pressing the button.
                InsertFormationKey(PatchProcessor.GetOriginalInstructions(KeyManagerUpdate));
                var harmony = FrameworkPlugin.Harmony;
                harmony.Patch(KeyManagerUpdate, transpiler: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(TranspileFormationKey)));
                harmony.Patch(AccessTools.Method(typeof(GameMap), nameof(GameMap.CalcMapTileFromMousePos)),
                    postfix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterFormationMapTile)));
                harmony.Patch(AccessTools.Method(typeof(FatControler), nameof(FatControler.overNoesisGUI)),
                    postfix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterFormationOverUi)));
            }
            Runner.Require(Volatile.Read(ref formationKeyApplied), "the KeyManager button transpiler is not installed (see the Patching error in the log)");
        }

        private static IEnumerable<CodeInstruction> TranspileFormationKey(IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(FrameworkPlugin.Guid, "formation-key", instructions, InsertFormationKey, FrameworkPlugin.Log,
                applied => Volatile.Write(ref formationKeyApplied, applied));

        private static List<CodeInstruction> InsertFormationKey(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var sites = code.Where(instruction => instruction.opcode == OpCodes.Call && Equals(instruction.operand, InputGetKey)).ToList();
            // KeyManager.Update reads every slot once in the selector branch and once in the normal branch.
            if (sites.Count != 2) throw new InvalidOperationException($"KeyManager.Update has {sites.Count} Input.GetKey(KeyCode) calls, expected 2");
            var helper = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(FormationGetKey));
            foreach (var site in sites) site.operand = helper;
            return code;
        }

        private static bool FormationGetKey(KeyCode key) => Input.GetKey(key) || formationKey == key || formationModifier == key;

        // EditorDirector samples the modifier keys separately for DLL_RunTick and the Shift queue.
        private static void AfterFormationDirectorUpdate(EditorDirector __instance)
        {
            if (formationModifier == KeyCode.LeftControl) __instance.ctrlPressed = true;
            if (formationModifier == KeyCode.LeftAlt) __instance.altPressed = true;
            if (formationModifier == KeyCode.LeftShift) __instance.shiftPressed = true;
        }

        private static bool DirectorHeld(KeyCode modifier) =>
            modifier == KeyCode.LeftControl ? EditorDirector.instance.ctrlPressed :
            modifier == KeyCode.LeftAlt ? EditorDirector.instance.altPressed :
            modifier == KeyCode.LeftShift && EditorDirector.instance.shiftPressed;

        // Only the reads of the real mouse position; screen-centre calls pass other positions.
        private static void AfterFormationMapTile(Vector3 mousePosition, ref Vector3Int mouseTileMapVector)
        {
            if (!(formationPointer is { } tile) || GameMap.instance == null || mousePosition != Input.mousePosition) return;
            GameMap.instance.mapGameTileToTilemapCoord(tile.X, tile.Y, out int mapX, out int mapY);
            mouseTileMapVector = new Vector3Int(mapX, mapY, 0);
        }

        private static void AfterFormationOverUi(ref bool __result)
        {
            if (formationGesture) __result = formationOverUi;
        }

        private static void ResetFormationInput()
        {
            formationKey = formationModifier = null;
            formationPointer = null;
            formationGesture = formationOverUi = false;
        }

        private static (int X, int Y) FormationPointerTile()
        {
            Vector3 map = Vector3.zero;
            Vector3Int tile = Vector3Int.zero;
            int depth = 0;
            GameMap.instance.CalcMapTileFromMousePos(Input.mousePosition, ref map, ref tile, ref depth);
            var mapTile = GameMap.instance.getMapTile(tile.x, tile.y);
            return mapTile == null ? (-1, -1) : (mapTile.gameMapX, mapTile.gameMapY);
        }

        private static object FormationRuntime()
        {
            object commands = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            object formations = AccessTools.Field(commands.GetType(), "formationRuntime")?.GetValue(commands);
            Runner.Require(formations != null, "Pathfinding has no formation runtime");
            Runner.Require((bool)AccessTools.Property(formations.GetType(), "Enabled").GetValue(formations), "the formation runtime is disabled");
            return formations;
        }

        private static object Member(object owner, string name)
        {
            if (owner == null) return null;
            // Plain reflection: AccessTools.Field logs a HarmonyX warning for every property lookup.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            for (Type type = owner.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, flags);
                if (field != null) return field.GetValue(owner);
                var property = type.GetProperty(name, flags);
                if (property != null) return property.GetValue(owner, null);
            }
            throw new StepFailure($"Pathfinding formation member {owner.GetType().Name}.{name} is missing");
        }

        // Preview state of the running gesture: confirmed, admitted preview count, explicit facing.
        private static (bool Active, bool Confirmed, int Preview, bool Facing) ReadFormationDrag(object formations)
        {
            object drag = Member(formations, "drag");
            if (drag == null) return (false, false, -1, false);
            bool confirmed = (bool)Member(Member(drag, "Authorization"), "IsConfirmed");
            var preview = Member(drag, "PreviewUnits") as Array;
            bool captured = (bool)Member(drag, "PreviewAdmissionCaptured");
            bool facing = (bool)Member(Member(drag, "Geometry"), "ExplicitDirection");
            return (true, confirmed, captured && preview != null ? preview.Length : -1, facing);
        }

        private static readonly FieldInfo DirectorRightDown = AccessTools.Field(typeof(EditorDirector), "rightDownForEngine");
        private static readonly FieldInfo DirectorRightUp = AccessTools.Field(typeof(EditorDirector), "rightUpForEngine");

        // The engine edges EditorDirector.Update writes for a press or release over the map.
        private static void WriteFormationEngineEdge(bool rightButton, bool press)
        {
            lock (WorldActions.Engine())
            {
                var director = EditorDirector.instance;
                Runner.Require(director != null && DirectorRightDown?.FieldType == typeof(bool) && DirectorRightUp?.FieldType == typeof(bool),
                    "the EditorDirector engine mouse contract has changed");
                if (rightButton) (press ? DirectorRightDown : DirectorRightUp).SetValue(director, true);
                else director.updateLeftMouseStateForEngine(press ? 1 : 3);
            }
        }

        // The release edge still waits for the next engine run (not yet read by Pathfinding or the native reader).
        private static bool FormationReleaseEdgePending(bool rightButton)
        {
            lock (WorldActions.Engine())
            {
                var director = EditorDirector.instance;
                return director != null && (rightButton ? (bool)DirectorRightUp.GetValue(director) : director.peekleftMouseStateForEngine() == 3);
            }
        }

        private static string DescribeFormationDrag(object formations)
        {
            object drag = Member(formations, "drag");
            if (drag == null) return "drag=none";
            object gate = Member(drag, "ReleaseGate");
            bool selection = LocalSelectionAPI.TryCapture(GamePlayerManagerAPI.Instance.GetLocalPlayerId(), out var selected);
            return $"drag=active confirmed={Member(Member(drag, "Authorization"), "IsConfirmed")} releaseSeen={Member(gate, "ReleaseEventSeen")} " +
                $"claimed={Member(gate, "VanillaReleaseClaimed")} deferred={Member(drag, "ReleaseDeferred")} selection={(selection ? selected.Count.ToString() : "unavailable")}";
        }

        private static bool TryFindGroundNear((int X, int Y) from, int region, int minimum, int maximum, (int X, int Y) direction, out (int X, int Y) found)
        {
            for (int distance = minimum; distance <= maximum; distance++)
            for (int side = 0; side <= 4; side++)
            foreach (int sign in new[] { 1, -1 })
            {
                var point = (X: from.X + direction.X * distance + direction.Y * side * sign, Y: from.Y + direction.Y * distance + direction.X * side * sign);
                if (GroupSquare(point, 1).All(p => GameTileManagerAPI.Instance.IsTileInsideMapBounds(p.X, p.Y) && IsFreeGround(p.X, p.Y) &&
                    !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region))
                {
                    found = point;
                    return true;
                }
            }
            found = default;
            return false;
        }

        private static (int X, int Y) FindGroundNear((int X, int Y) from, int region, int minimum, int maximum, (int X, int Y) direction) =>
            TryFindGroundNear(from, region, minimum, maximum, direction, out var found) ? found :
                throw new StepFailure($"no free 3x3 ground {minimum}-{maximum} tiles from {from} towards {direction} in component {region}");

        private static GroupTarget GroundTarget((int X, int Y) tile)
        {
            int region = RegressionRegion(tile);
            return new GroupTarget
            {
                Kind = "ground", Tile = tile,
                // Formation slots and G18 places spread around the anchor on the same component.
                Surface = (x, y) => Math.Max(Math.Abs(x - tile.X), Math.Abs(y - tile.Y)) <= 8 && RegressionRegion((x, y)) == region,
                Arrived = id => { var p = PathfindingShiftOrders.Tile(id); return Math.Max(Math.Abs(p.X - tile.X), Math.Abs(p.Y - tile.Y)) <= 8; },
                Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                    GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
            };
        }

        // args: <click|drag|abort> <start dry|moat> <target crest|ground> <composition>
        // click: press and release on one tile (default facing); drag: the pointer moves 4 tiles before the release
        // (explicit facing); abort: the release happens over the UI, so neither the formation nor Vanilla may order.
        // G6/FOR-01: admitted preview count = members that receive the order = distinct destination markers; excluded
        // members keep their previous order.
        private static IEnumerable<Wait> FormationInputCase(Step step)
        {
            string gesture = step.Arg(0), startKind = step.Arg(1), targetKind = step.Arg(2);
            Runner.Require(new[] { "click", "drag", "abort" }.Contains(gesture), "PathfindingFormation.Input expects click|drag|abort");
            var composition = ParseGroupComposition(step.Arg(3));
            string label = $"{step.Id}:{gesture}:{startKind}->{targetKind}";
            bool rightButton = !ConfigSettings.Settings_SH1RTSControls;
            KeyCode button = rightButton ? KeyCode.Mouse1 : KeyCode.Mouse0;
            GroupTarget target;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                pool = GroupStartPool(startKind);
                if (targetKind == "ground")
                {
                    // Away from the ring (east of the dry pool); the first direction with free ground wins.
                    int region = RegressionRegion(pool[0]);
                    (int X, int Y) anchor = default;
                    Runner.Require(new[] { (X: -1, Y: 0), (X: 0, Y: -1), (X: 0, Y: 1) }.Any(direction =>
                        TryFindGroundNear(pool[0], region, 14, 24, direction, out anchor)), $"no free formation ground next to {pool[0]}");
                    target = GroundTarget(anchor);
                }
                else
                {
                    target = ResolveGroupTarget(targetKind);
                    VerifyGroupLadders();
                }
            }
            // The ring has stairs. Like the tower test, prove both the connected
            // component and physical arrival at the assigned slot, even past the crest.
            int crestRegion = targetKind == "crest" ? RegressionRegion(target.Tile) : 0;
            bool LegalSlot(int x, int y) => crestRegion == 0 ? target.Surface(x, y)
                : IsGroupTowerSlot(target, -1, crestRegion, x, y);
            bool ReachedSlot(GroupActor actor) => crestRegion == 0 ? target.Arrived(actor.Id)
                : ArrivedAtGroupTowerSlot(actor, target, -1);
            object formations = FormationRuntime();
            EnsureFormationInput();
            var actors = SpawnGroupActors(composition, pool, false);
            bool checkSelection = step.Arg(4, "") == "selection";
            if (checkSelection && !formationDirectorPatched)
            {
                FrameworkPlugin.Harmony.Patch(AccessTools.DeclaredMethod(typeof(EditorDirector), "Update"),
                    postfix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterFormationDirectorUpdate)));
                formationDirectorPatched = true;
            }
            bool missingEdge = checkSelection && step.Arg(6, "") == "missing-release";
            KeyCode modifier = checkSelection ? (KeyCode)Enum.Parse(typeof(KeyCode), step.Arg(5)) : KeyCode.None;
            bool issueDuringDrag = step.Arg(4, "") == "unit-order";
            int programmatic = 0;
            uint programmaticGlobal = 0;
            (int X, int Y) programmaticGoal = default;
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            var keyEvents = new List<(EventHookPhase Phase, string Kind)>();
            var problems = new List<string>();
            int clicked = 0, preview = -1, attackOrders = 0;
            bool confirmed = false, facing = false, finished = false;
            Action<int> observe = _ => ObserveGroupActors(actors, target);
            long logMark = AcceptLog.Position;
            try
            {
                if (step.Arg(4, "") == "variants")
                {
                    yield return new Until("all formation carriers are live", () => actors.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                    MarkVariantActors(actors);
                }
                if (issueDuringDrag)
                {
                    (int X, int Y) start = default;
                    lock (WorldActions.Engine())
                    {
                        int region = RegressionRegion(pool[0]);
                        var directions = new[] { (X: 0, Y: -1), (X: -1, Y: 0), (X: 1, Y: 0), (X: 0, Y: 1) };
                        Runner.Require(directions.Any(direction =>
                            TryFindGroundNear(target.Tile, region, 12, 25, direction, out start) &&
                            TryFindGroundNear(start, region, 6, 18, direction, out programmaticGoal)),
                            $"no separate free route for the API actor near formation anchor {target.Tile}");
                    }
                    programmatic = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
                    programmaticGlobal = ReadRegressionActorIdentity(programmatic);
                    yield return new Until("the API order actor is active", () => IsRegressionActorAlive(programmatic, programmaticGlobal));
                }
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                if (excluded.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("excluded members hold their own live Move before the formation", () =>
                        excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                }
                foreach (var actor in actors) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                var preMarkers = actors.ToDictionary(actor => actor.Id, actor => ReadGroupMarker(actor.Id, actor.Global));
                GameTimeManagerAPI.Instance.OnTick += observe;
                using var keyDowns = InputR3EventHooks.OnKeyDown.Observable.Subscribe(args => { if (args.Key == button) lock (keyEvents) keyEvents.Add((args.Phase, "down")); });
                using var keyUps = InputR3EventHooks.OnKeyUp.Observable.Subscribe(args => { if (args.Key == button) lock (keyEvents) keyEvents.Add((args.Phase, "up")); });
                using var moves = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1 || Volatile.Read(ref clicked) == 0) return;
                    var actor = actors.FirstOrDefault(member => member.Id == args.UnitId);
                    if (actor == null || !LegalSlot(args.TileX, args.TileY)) return;
                    lock (actors)
                        if (actor.Accepted == 0) { actor.Accepted = 1; actor.AcceptedTile = (args.TileX, args.TileY); }
                });
                using var targeted = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && Volatile.Read(ref clicked) != 0) Interlocked.Increment(ref attackOrders);
                });
                try
                {
                    if (checkSelection)
                    {
                        PerfectPixelWithZoom.instance.SetZoomImmediate(0.7f);
                        GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(pool[0].X, pool[0].Y));
                        yield return new Delay(700);
                        AcceptLog.Info($"FORMATION_HUD zoom={PerfectPixelWithZoom.instance.currentZoomScale} screen={Screen.width}x{Screen.height}");
                        GameSteps.CaptureScreenshot(step.Id);
                        yield return new Delay(500);
                    }
                    // Hover first: the gesture is authorized by Vanilla's own move feedback on the anchor tile.
                    GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.Tile.X, target.Tile.Y));
                    lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.Tile.X, target.Tile.Y);
                    int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until($"the native hover is published at {target.Tile}", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < hoverTick + 120, "the native cursor did not reach the formation anchor");
                            return Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverTick + 4 && target.Hover();
                        }
                    });
                    CloseSyntheticBox();
                    formationGesture = true;
                    formationPointer = target.Tile;
                    yield return NextFrame.Instance;
                    var pointer = FormationPointerTile();
                    Runner.Require(pointer == target.Tile, $"the synthetic map pointer resolves to {pointer}, not {target.Tile}");
                    AcceptLog.Info($"PATHFINDING_FORMATION_SETUP case={label} anchor={target.Tile} button={button} cursor={ReadCursorFeedback()} " +
                        $"tribe={tribe} members={DescribeGroupActors(actors)}");

                    Interlocked.Exchange(ref clicked, -1);
                    formationKey = button;
                    WriteFormationEngineEdge(rightButton, press: true);
                    int pressTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("KeyManager published the button press through the Script Extender", () =>
                    {
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < pressTick + 120, "no OnKeyDown for the synthetic button");
                        lock (keyEvents) return keyEvents.Contains((EventHookPhase.Post, "down"));
                    });
                    yield return new Until("the formation gesture is confirmed with an admitted preview", () =>
                    {
                        var state = ReadFormationDrag(formations);
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < pressTick + 240,
                            $"the formation gesture did not confirm (active={state.Active} confirmed={state.Confirmed} preview={state.Preview} " +
                            $"anchorCursor={ReadCursorFeedback()}; Pathfinding confirms only Vanilla's ordinary move cursor 0x6B)");
                        return state.Active && state.Confirmed && state.Preview >= 0;
                    });
                    if (gesture == "drag")
                    {
                        // Like a real mouse the native hover follows the pointer; the confirmed press keeps the anchor.
                        formationPointer = (target.Tile.X, target.Tile.Y + 4);
                        lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.Tile.X, target.Tile.Y + 4);
                        int dragTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("the drag set an explicit facing", () =>
                        {
                            Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < dragTick + 240, "the drag never set an explicit facing");
                            return ReadFormationDrag(formations).Facing;
                        });
                    }
                    if (issueDuringDrag)
                    {
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(UnitOrders.TryMove(owner, new[] { programmatic }, programmaticGoal.X, programmaticGoal.Y,
                                out var order, out string why), $"API move during formation drag was refused: {why}");
                            Runner.Require(order.GroupedUnits == 1 && order.GroupId != tribe && order.Disposition != UnitOrderDisposition.Unconfirmed,
                                $"API move did not reach its own group: {order.GroupId}/{order.GroupedUnits}/{order.Disposition}");
                            Runner.Require(ReadFormationDrag(formations).Confirmed, "API move cleared the confirmed formation gesture");
                            AcceptLog.Info($"UNIT_ORDERS_FORMATION actor={programmatic} group={order.GroupId} formation={tribe} disposition={order.Disposition}");
                        }
                    }
                    var held = ReadFormationDrag(formations);
                    (confirmed, preview, facing) = (held.Confirmed, held.Preview, held.Facing);
                    AcceptLog.Info($"PATHFINDING_FORMATION_PREVIEW case={label} confirmed={confirmed} preview={preview} facing={facing} capable={capable.Count}");

                    if (checkSelection)
                    {
                        formationModifier = modifier;
                        yield return new Until("modifier held during drag", () => DirectorHeld(modifier) && APIShared.Input.InputState.IsGameKeyHeld(modifier, true));
                        AcceptLog.Info($"FORMATION_MODIFIER key={modifier} active={ReadFormationDrag(formations).Active} button={button}");
                        WriteFormationEngineEdge(!rightButton, press: true);
                    }
                    if (gesture == "abort") formationOverUi = true;
                    formationKey = null;
                    int releaseTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("KeyManager published the button release", () =>
                    {
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < releaseTick + 120, "no OnKeyUp for the synthetic button");
                        lock (keyEvents) return keyEvents.Contains((EventHookPhase.Post, "up"));
                    });
                    // Over the UI EditorDirector writes no engine release; over the map it does.
                    if (gesture != "abort" && !missingEdge) WriteFormationEngineEdge(rightButton, press: false);
                    if (missingEdge)
                    {
                        Runner.Require(held.Confirmed && !FormationReleaseEdgePending(rightButton), "missing-edge precondition");
                        AcceptLog.Info($"FORMATION_MISSING_RELEASE key={modifier} {DescribeFormationDrag(formations)}");
                    }
                    Interlocked.Exchange(ref clicked, Volatile.Read(ref FrameworkPlugin.Ticks));
                    if (checkSelection)
                    {
                        yield return NextFrame.Instance;
                        WriteFormationEngineEdge(!rightButton, press: false);
                        formationModifier = null;
                        yield return new Until("modifier released", () => !DirectorHeld(modifier) && !APIShared.Input.InputState.IsGameKeyHeld(modifier, true));
                    }
                    int dispatchTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    int lostEdges = 0;
                    yield return new Until("the gesture ended and the dispatch window closed", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        object drag = Member(formations, "drag");
                        bool active = drag != null;
                        // Order matters: gesture, then edge, then claim (the claim precedes the edge cleanup).
                        if (!checkSelection && gesture != "abort" && active && !FormationReleaseEdgePending(rightButton) &&
                            !(bool)Member(Member(drag, "ReleaseGate"), "VanillaReleaseClaimed"))
                        {
                            // Run 023 f2: the gesture stayed active for two minutes after the edge was gone. The hook reads the
                            // engine mouse fields before the engine lock, so an edge written in between reaches only the
                            // native reader (masked by the hover). Logged as evidence, then the same edge is offered again.
                            Runner.Require(++lostEdges <= 3, $"the release edge was lost {lostEdges - 1} times; {DescribeFormationDrag(formations)}");
                            AcceptLog.Warn($"PATHFINDING_FORMATION_RELEASE_EDGE_LOST case={label} attempt={lostEdges} tick={now - dispatchTick} {DescribeFormationDrag(formations)}");
                            WriteFormationEngineEdge(rightButton, press: false);
                        }
                        Runner.Require(now < dispatchTick + 600, $"the gesture did not end within 600 ticks: {DescribeFormationDrag(formations)}");
                        return !active && (gesture == "abort" ? now >= dispatchTick + 90
                            : capable.All(actor => Volatile.Read(ref actor.Accepted) != 0) || now >= dispatchTick + 90);
                    });
                    if (lostEdges > 0) AcceptLog.Warn($"PATHFINDING_FORMATION_RELEASE_EDGE_RETRIED case={label} lost={lostEdges}");
                }
                finally
                {
                    ResetFormationInput();
                    lock (WorldActions.Engine()) InputSteps.ClearMapHover();
                }
                foreach (var actor in actors) actor.Marker = ReadGroupMarker(actor.Id, actor.Global);
                var movers = actors.Where(actor => actor.Accepted != 0).ToList();
                AcceptLog.Info($"PATHFINDING_FORMATION_MARKERS case={label} preview={preview} movers={movers.Count}/{capable.Count} " +
                    $"distinct={movers.Select(actor => actor.Marker).Distinct().Count()} markers=[{string.Join(" ", movers.Select(actor => $"{actor.Id}@{actor.Marker}"))}]");
                if (AcceptLog.Count(logMark, new Regex("FORMATION_ORDER_FELL_BACK_TO_VANILLA|FORMATION_ORDER_PARTIAL_FALLBACK")) != 0)
                    problems.Add("the formation fell back to Vanilla");
                if (checkSelection)
                {
                    if (missingEdge)
                        Runner.Require(movers.Count == 0, "missing release replayed a formation move");
                    var model = MainViewModel.Instance;
                    Runner.Require(!model.Show_HUD_IngameMenu, "menu already open");
                    for (int attempt = 0; attempt < 3 && !model.Show_HUD_IngameMenu; attempt++)
                    {
                        formationKey = KeyCode.Escape;
                        yield return NextFrame.Instance;
                        formationKey = null;
                        yield return new Delay(300);
                        AcceptLog.Info($"FORMATION_ESCAPE key={modifier} press={attempt + 1} open={model.Show_HUD_IngameMenu} " +
                            $"shift={KeyManager.instance.isShiftDown()} ctrl={KeyManager.instance.isCtrlDown()} alt={KeyManager.instance.isAltDown()}");
                    }
                    bool opened = model.Show_HUD_IngameMenu;
                    if (opened)
                    {
                        formationKey = KeyCode.Escape;
                        yield return NextFrame.Instance;
                        formationKey = null;
                        yield return new Until("Escape closed menu", () => !model.Show_HUD_IngameMenu);
                    }
                    // One gesture only. Repeating a failed selection here would mask the reported symptom.
                    int[] subset = { actors[0].Id };
                    Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(subset.ToList()), "new selection refused");
                    int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("selection processed", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 10);
                    string unmet = RegressionSelectionUnmet(subset);
                    AcceptLog.Info($"FORMATION_RESELECT key={modifier} menu={opened} selection={unmet ?? "ok"} moves={movers.Count}");
                    Runner.Require(opened && unmet == null, $"menu={opened} selection={unmet}");
                }
                else if (gesture == "abort")
                {
                    if (movers.Count != 0) problems.Add($"an aborted gesture moved members: [{string.Join(",", movers.Select(actor => actor.Id))}]");
                    foreach (var actor in actors)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder) problems.Add($"abort changed {actor.Id}: {actor.Before} -> {after}");
                    }
                }
                else
                {
                    if (preview != capable.Count) problems.Add($"G6 preview admitted {preview} members, {capable.Count} are capable");
                    var missing = capable.Where(actor => actor.Accepted == 0).Select(actor => actor.Id).ToList();
                    if (missing.Count > 0) problems.Add($"capable members without the formation order: [{string.Join(",", missing)}]");
                    var wrong = excluded.Where(actor => actor.Accepted != 0).Select(actor => actor.Id).ToList();
                    if (wrong.Count > 0) problems.Add($"excluded members received the formation order: [{string.Join(",", wrong)}]");
                    int distinct = movers.Select(actor => actor.Marker).Distinct().Count();
                    if (distinct != movers.Count || movers.Count != preview) problems.Add($"G6 preview={preview} orders={movers.Count} markers={distinct}");
                    var offSurface = movers.Where(actor => !LegalSlot(actor.Marker.X, actor.Marker.Y)).Select(actor => $"{actor.Id}@{actor.Marker}").ToList();
                    if (offSurface.Count > 0) problems.Add($"markers off the target surface: [{string.Join(",", offSurface)}]");
                    if (gesture == "drag" && !facing) problems.Add("the drag had no explicit facing at the release");
                    if (Volatile.Read(ref attackOrders) != 0) problems.Add($"the formation issued {attackOrders} targeted orders");
                    foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder) problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                    }
                    int arriveTick = Volatile.Read(ref FrameworkPlugin.Ticks), lastLog = arriveTick;
                    yield return new Until("all formation members reached the target surface", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_FORMATION_PROGRESS case={label} tick={now - arriveTick} {DescribeGroupActors(movers)}");
                        }
                        return movers.All(ReachedSlot) || now >= arriveTick + 9000;
                    });
                    var late = movers.Where(actor => !ReachedSlot(actor)).Select(actor => actor.Id).ToList();
                    if (late.Count > 0) problems.Add($"members without arrival: [{string.Join(",", late)}]");
                    var excludedOnTarget = excluded.Where(actor => actor.OnTarget != 0 && targetKind != "ground").Select(actor => actor.Id).ToList();
                    if (excludedOnTarget.Count > 0) problems.Add($"excluded members reached the target surface: [{string.Join(",", excludedOnTarget)}]");
                }
                if (issueDuringDrag)
                {
                    int deadline = Volatile.Read(ref FrameworkPlugin.Ticks) + 3000;
                    yield return new Until("the separate API actor reaches its own destination", () =>
                    {
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < deadline, "the API actor missed its destination while the formation resolved");
                        return NearGroupWaypoint(PathfindingShiftOrders.Tile(programmatic), programmaticGoal);
                    });
                }
                finished = true;
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                if (programmatic != 0) ReleaseRegressionActors((programmatic, programmaticGlobal));
                ResetFormationInput();
                GameTimeManagerAPI.Instance.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_FORMATION_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} preview={preview} " +
                    $"confirmed={confirmed} facing={facing} keys=[{string.Join(" ", keyEvents)}] problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                ReleaseRegressionActors(actors.Select(actor => (actor.Id, actor.Global)).ToArray());
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
        }

        // ---------------------------------------------------------------------------------------------------------
        // QUE-01/02: Shift queue lifecycle with real Shift clicks (PathfindingShiftOrders, mouse path).

        private static IDictionary QueueCohorts()
        {
            object queue = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime");
            return AccessTools.Field(queue?.GetType(), "cohorts")?.GetValue(queue) as IDictionary ??
                throw new StepFailure("the Pathfinding Shift queue state (cohorts) is not readable");
        }

        private static int QueueCohortCount(IDictionary cohorts) { lock (WorldActions.Engine()) return cohorts.Count; }

        private static HashSet<int> QueuedUnitIds(IDictionary cohorts)
        {
            lock (WorldActions.Engine())
            {
                var ids = new HashSet<int>();
                foreach (DictionaryEntry entry in cohorts)
                    foreach (object member in (Member(entry.Value, "Members") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
                        ids.Add((int)Member(member, "UnitId"));
                return ids;
            }
        }

        private static bool NearGroupWaypoint((int X, int Y) tile, (int X, int Y) waypoint) =>
            Math.Max(Math.Abs(tile.X - waypoint.X), Math.Abs(tile.Y - waypoint.Y)) <= 4;

        private sealed class QueueWatch : IDisposable
        {
            private readonly IDisposable moves, targets;
            private readonly Dictionary<int, uint> identities;
            internal readonly List<(int Tick, int Unit, uint Global, (int X, int Y) Tile)> Moves =
                new List<(int, int, uint, (int, int))>();
            internal readonly List<(int Tick, int Tribe, TribeAICommand Command, int Target, long Result)> Targets =
                new List<(int, int, TribeAICommand, int, long)>();

            internal QueueWatch(IEnumerable<GroupActor> actors)
            {
                identities = actors.ToDictionary(actor => actor.Id, actor => actor.Global);
                Runner.Require(identities.Values.All(id => id != 0), "queue observer needs stable actor identities");
                moves = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.ReturnValue == 1 && identities.ContainsKey(args.UnitId))
                    {
                        // Slots are reused even during a single waypoint. Capture identity now, not at assertion time.
                        uint global = WallUnitGlobalId(args.UnitId);
                        lock (Moves) Moves.Add((Volatile.Read(ref FrameworkPlugin.Ticks), args.UnitId, global, (args.TileX, args.TileY)));
                    }
                });
                targets = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post)
                        lock (Targets) Targets.Add((Volatile.Read(ref FrameworkPlugin.Ticks), args.TribeId, args.AICommand, args.TargetValue1, args.ReturnValue));
                });
            }

            // Accepted moves of these units near the waypoint after the given tick.
            internal List<int> MovedTowards((int X, int Y) waypoint, int after, IEnumerable<int> units)
            {
                lock (Moves) return Moves.Where(move => move.Tick > after && units.Contains(move.Unit) &&
                        move.Global == identities[move.Unit] && NearGroupWaypoint(move.Tile, waypoint))
                    .Select(move => move.Unit).Distinct().ToList();
            }

            public void Dispose() { moves.Dispose(); targets.Dispose(); }
        }

        // Selection across native tribes (run 025 q4): Vanilla forms the common tribe with the selection itself (Chore 16,
        // handler 0x10960 -> 0x191250 moves every unit with +0xAE == player into one fresh tribe). The Shift queue then
        // isolates its selected members into their own tribe again, so a plain selection keeps their queue (run 027).
        // SelectRegressionActors demands one tribe and is therefore the wrong precondition; only the exact roster is
        // required, the tribes are logged.
        private static IEnumerable<Wait> SelectAcrossTribes(int[] units)
        {
            yield return new Until("all selected queue actors are alive", () => units.All(IsAlive));
            int start = Volatile.Read(ref FrameworkPlugin.Ticks), issued = start, retries = 0;
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(units.ToList()), "queue selection refused");
            yield return new Until("the native roster holds exactly the selected queue actors", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                bool exact;
                lock (WorldActions.Engine())
                    exact = CaptureRegressionRoster(out int[] roster) != "unavailable" && roster.OrderBy(id => id).SequenceEqual(units.OrderBy(id => id));
                if (exact && now >= issued + 4) return true;
                if (now >= issued + 40)
                {
                    Runner.Require(++retries <= 4, $"the native roster never matched {string.Join(",", units)}: {CaptureRegressionRoster(out _)}");
                    issued = now;
                    GamePlayerManagerAPI.Instance.SetSelectedChimps(units.ToList());
                }
                return false;
            });
            AcceptLog.Info($"PATHFINDING_QUEUE_SELECTION units=[{string.Join(",", units)}] tribes=[{string.Join(",", units.Select(RegressionTribe))}] " +
                $"retries={retries} ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - start}");
        }

        // Cases must not inherit queue state: a failed case skips its own trailing cleanup (the exception leaves the
        // iterator after its finally), so every case first waits for the queue entries of removed actors to drain.
        private static IEnumerable<Wait> AwaitEmptyQueue(IDictionary cohorts, string label)
        {
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("no Shift queue entries remain from earlier cases", () =>
            {
                if (QueueCohortCount(cohorts) == 0) return true;
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 600,
                    $"{label}: {QueueCohortCount(cohorts)} queue cohorts survive their removed actors for 600 ticks: {DescribeQueueCohorts(cohorts)}");
                return false;
            });
            int waited = Volatile.Read(ref FrameworkPlugin.Ticks) - start;
            if (waited > 0) AcceptLog.Info($"PATHFINDING_QUEUE_DRAINED case={label} ticks={waited}");
        }

        private static string DescribeQueueCohorts(IDictionary cohorts)
        {
            lock (WorldActions.Engine())
            {
                var parts = new List<string>();
                foreach (DictionaryEntry entry in cohorts)
                {
                    var members = (Member(entry.Value, "Members") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();
                    parts.Add($"{entry.Key}:[{string.Join(",", members.Select(member => $"{Member(member, "UnitId")}/{Member(member, "GlobalId")}"))}]");
                }
                return string.Join(" ", parts);
            }
        }

        // Ground waypoint hover. The test hover sets only the tile; the unit under the cursor still comes from the real
        // OS pointer (EditorDirector.Update). Run 026: that pointer happened to lie on an own fixture Maceman (rawUnit=73)
        // and every queue case timed out. An own unit under the pointer is accepted while Vanilla's feedback is the plain
        // Move cursor, because the cursor shows what the click issues (BEF-01); the cases then verify the movement itself.
        private static unsafe bool QueueGroundHover((int X, int Y) tile)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!CursorMatchesTile(tile) || players.GetHoveredBuildingId() != 0) return false;
            int hovered = players.GetHoveredUnitId();
            if (hovered == 0) return true;
            bool own = UnitAccess.TryGetById(hovered, out GameUnit* unit, out _) && unit != null && unit->r_ControllableForPlayerId == owner;
            bool accepted = own && ReadCursorFeedback() == (0x6B, 0, 1, 0);
            if (accepted) AcceptLog.Info($"PATHFINDING_QUEUE_HOVER_OWN_UNIT tile={tile} unit={hovered} feedback={ReadCursorFeedback()}");
            return accepted;
        }

        private static IEnumerable<Wait> EnqueueByMouse(int[] units, IEnumerable<((int X, int Y) Tile, int Unit)> entries, bool acrossTribes = false)
        {
            foreach (Wait wait in acrossTribes ? SelectAcrossTribes(units) : SelectRegressionActors(units)) yield return wait;
            foreach (var entry in entries)
            {
                var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
                Func<bool> hover = entry.Unit != 0
                    ? () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == entry.Unit
                    : () => QueueGroundHover(entry.Tile);
                foreach (Wait wait in RegressionClick(entry.Tile, hover, actual => cursor = actual, entry.Unit, shift: true)) yield return wait;
                AcceptLog.Info($"PATHFINDING_QUEUE_ENTRY target={entry.Tile} unit={entry.Unit} cursor={cursor}");
            }
        }

        private static bool AllNear(IEnumerable<GroupActor> actors, (int X, int Y) waypoint) =>
            actors.All(actor => NearGroupWaypoint(PathfindingShiftOrders.Tile(actor.Id), waypoint));

        // args: <stop|replace|death|split-merge|target-loss>. Dry start outside the hostile ring, waypoints westwards.
        // stop/replace: after the first entry started, HUD Stop or a plain click must end the whole queue (no later entry).
        // death: one member dies with a full queue, the others finish it. split-merge: two queued members plus two fresh ones
        // are selected; a plain click keeps the queued pair on its queue (a selection alone never ends a queue), the HUD
        // Stop gathers the whole selection into one tribe and ends its queues, the next click reaches all four, the two
        // unselected members finish their own queue; then all six receive one new queue together.
        // target-loss: the queued attack target disappears before it is due; the entry is skipped and the next move runs.
        private static IEnumerable<Wait> QueueLifecycleCase(Step step)
        {
            string kind = step.Arg(0);
            Runner.Require(new[] { "stop", "replace", "death", "split-merge", "target-loss", "active-loss", "split-loss", "api-replace" }.Contains(kind), $"unknown queue case {kind}");
            string label = $"{step.Id}:{kind}";
            List<(int X, int Y)> pool;
            (int X, int Y) w1, w2, w3, replacement, v1 = default, v2 = default, enemyTile = default;
            lock (WorldActions.Engine())
            {
                pool = GroupStartPool("dry");
                int region = RegressionRegion(pool[0]);
                // The dry pool lies west of the ring: the waypoints lead away from it, the first direction with
                // free ground for all three wins (logged), the replacement lies to the side.
                (int X, int Y) direction = default;
                w1 = w2 = w3 = default;
                foreach (var candidate in new[] { (X: -1, Y: 0), (X: 0, Y: -1), (X: 0, Y: 1) })
                    // Run 023: at 10/18/26 tiles the group finished the whole queue while the later entries were still
                    // being clicked. The first leg must outlast the clicks of the later entries (scenario: Speed 40).
                    if (TryFindGroundNear(pool[0], region, 22, 26, candidate, out w1) && TryFindGroundNear(pool[0], region, 32, 36, candidate, out w2) &&
                        TryFindGroundNear(pool[0], region, 42, 48, candidate, out w3))
                    {
                        direction = candidate;
                        break;
                    }
                Runner.Require(direction != default, $"no free waypoint line away from the ring next to {pool[0]}");
                replacement = direction.X != 0
                    ? (TryFindGroundNear(pool[0], region, 12, 20, (0, -1), out var north) ? north : FindGroundNear(pool[0], region, 12, 20, (0, 1)))
                    : FindGroundNear(pool[0], region, 12, 20, (-1, 0));
                if (kind == "split-merge")
                {
                    v1 = FindGroundNear(replacement, region, 6, 10, direction);
                    v2 = FindGroundNear(replacement, region, 12, 16, direction);
                }
                // Beside the second waypoint, on the side away from the first leg's straight line.
                if (kind == "target-loss" || kind == "active-loss" || kind == "split-loss")
                    enemyTile = TryFindGroundNear(w2, region, 7, 10, (direction.Y, direction.X), out var side) ? side
                        : FindGroundNear(w2, region, 7, 10, (-direction.Y, -direction.X));
            }
            int queued = kind == "split-merge" ? 6 : 4;
            var actors = SpawnGroupActors(Enumerable.Repeat((eChimps.CHIMP_TYPE_MACEMAN, true), queued).ToList(), pool, false);
            var group = actors.Take(4).ToList();
            int enemyUnit = 0;
            uint enemyGlobal = 0;
            var cohorts = QueueCohorts();
            var problems = new List<string>();
            bool finished = false;
            QueueWatch watch = null;
            try
            {
                foreach (Wait wait in AwaitEmptyQueue(cohorts, label)) yield return wait;
                watch = new QueueWatch(actors);
                var entries = new List<((int X, int Y) Tile, int Unit)> { (w1, 0) };
                if (kind == "target-loss" || kind == "active-loss" || kind == "split-loss")
                {
                    enemyUnit = SpawnRegressionActor(enemy, enemyTile, eChimps.CHIMP_TYPE_SWORDSMAN);
                    enemyGlobal = ReadRegressionActorIdentity(enemyUnit);
                    foreach (Wait wait in HoldRegressionDefender(enemyUnit, enemyTile)) yield return wait;
                    entries.Add((enemyTile, enemyUnit));
                }
                else entries.Add((w2, 0));
                entries.Add((w3, 0));
                AcceptLog.Info($"PATHFINDING_QUEUE_SETUP case={label} w1={w1} w2={w2} w3={w3} replacement={replacement} v1={v1} v2={v2} " +
                    $"enemy={enemyUnit}@{enemyTile} members={DescribeGroupActors(actors)}");
                foreach (Wait wait in EnqueueByMouse(group.Select(actor => actor.Id).ToArray(), entries)) yield return wait;
                int enqueued = Volatile.Read(ref FrameworkPlugin.Ticks);
                // The first entry runs from its own click on (native order); the event must hit while it is still the
                // running entry. A queue that already moved on is a test-timing error, not a product result.
                yield return new Until("the group left its start for the first waypoint", () =>
                {
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < enqueued + 300,
                        $"no member left its start after the clicks: {DescribeGroupActors(group)}");
                    return group.Any(actor => PathfindingShiftOrders.Tile(actor.Id) != actor.Start);
                });
                Runner.Require(!group.Any(actor => NearGroupWaypoint(PathfindingShiftOrders.Tile(actor.Id), w1)) &&
                    watch.MovedTowards(w2, 0, group.Select(actor => actor.Id)).Count == 0 &&
                    watch.MovedTowards(w3, 0, group.Select(actor => actor.Id)).Count == 0,
                    $"test timing: the queue already passed its first entry before the event: {DescribeGroupActors(group)}");
                AcceptLog.Info($"PATHFINDING_QUEUE_RUNNING case={label} tick={Volatile.Read(ref FrameworkPlugin.Ticks) - enqueued} cohorts={QueueCohortCount(cohorts)}");
                int eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                int lastLog = eventTick;
                bool Progress(string what, Func<bool> done, int deadline)
                {
                    int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                    if (now - lastLog >= 500)
                    {
                        lastLog = now;
                        AcceptLog.Info($"PATHFINDING_QUEUE_PROGRESS case={label} {what} tick={now - eventTick} cohorts={QueueCohortCount(cohorts)} {DescribeGroupActors(actors)}");
                    }
                    return done() || now >= eventTick + deadline;
                }
                switch (kind)
                {
                    case "stop":
                    case "replace":
                    {
                        if (kind == "stop") MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                        else foreach (Wait wait in RegressionClick(replacement, () => QueueGroundHover(replacement), _ => { })) yield return wait;
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        AcceptLog.Info($"PATHFINDING_QUEUE_EVENT case={label} event={kind} tick={eventTick} cohorts={QueueCohortCount(cohorts)}");
                        if (kind == "replace")
                            yield return new Until("the group reached the replacement", () => Progress("replace", () => AllNear(group, replacement), 4000));
                        else
                            yield return new Until("the stopped group stays idle", () => Progress("stop", () => false, 600));
                        if (kind == "replace" && !AllNear(group, replacement)) problems.Add("not all members reached the replacement target");
                        var later = watch.MovedTowards(w2, eventTick, group.Select(a => a.Id)).Concat(watch.MovedTowards(w3, eventTick, group.Select(a => a.Id))).Distinct().ToList();
                        if (later.Count > 0) problems.Add($"queued waypoints still ran after {kind}: [{string.Join(",", later)}]");
                        if (group.Any(actor => NearGroupWaypoint(PathfindingShiftOrders.Tile(actor.Id), w3))) problems.Add($"members reached the last waypoint after {kind}");
                        if (QueueCohortCount(cohorts) != 0) problems.Add($"{QueueCohortCount(cohorts)} queue cohorts survive the {kind}");
                        break;
                    }
                    case "death":
                    {
                        var victim = group[0];
                        lock (WorldActions.Engine()) Runner.Require(WorldActions.TryKillUnit(victim.Id), "the queue member disappeared before it could be killed");
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        var survivors = group.Skip(1).ToList();
                        yield return new Until("the survivors finished the queue", () =>
                            Progress("death", () => AllNear(survivors, w3) && QueueCohortCount(cohorts) == 0, 6000));
                        if (!AllNear(survivors, w3)) problems.Add("the survivors did not reach the last waypoint");
                        if (QueueCohortCount(cohorts) != 0) problems.Add("the queue did not finish after the death");
                        (int Tick, int Unit, uint Global, (int X, int Y) Tile)[] later;
                        lock (watch.Moves)
                            later = watch.Moves.Where(move => move.Unit == victim.Id && move.Tick > eventTick + 2).ToArray();
                        if (later.Any(move => move.Global == 0)) problems.Add("unresolved moving identity after death");
                        if (later.Any(move => move.Global == victim.Global)) problems.Add("the dead member still received queued moves");
                        if (later.Any(move => move.Global != 0 && move.Global != victim.Global &&
                            (NearGroupWaypoint(move.Tile, w1) || NearGroupWaypoint(move.Tile, w2) || NearGroupWaypoint(move.Tile, w3))))
                            problems.Add("a replacement in the dead member's slot moved towards a queued waypoint");
                        AcceptLog.Info($"QUEUE_DEATH_AUDIT victim={victim.Id}/{victim.Global} later={later.Length} " +
                            string.Join(" ", later.Take(8).Select(move => $"{move.Tick}:{move.Global}@{move.Tile}")));
                        break;
                    }
                    case "api-replace":
                    {
                        var moved = group.Take(2).ToList();
                        var stay = group.Skip(2).ToList();
                        var ids = moved.Select(actor => actor.Id).ToArray();
                        var queuedBefore = QueuedUnitIds(cohorts);
                        Runner.Require(group.All(actor => queuedBefore.Contains(actor.Id)), "all four actors must have a live Shift queue");
                        int vetoes = 0;
                        using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                        {
                            if (args.Phase != EventHookPhase.Pre || !UnitOrders.IsProgrammaticOrder(args.TribeId)) return;
                            vetoes++;
                            args.SkipOriginalFunction = true;
                            args.ReturnValue = 0;
                        }))
                        {
                            lock (WorldActions.Engine())
                            {
                                Runner.Require(!UnitOrders.TryMove(owner, ids, replacement.X, replacement.Y, out var veto, out _) &&
                                    veto.Disposition == UnitOrderDisposition.Rejected && veto.GroupedUnits == ids.Length && veto.NativeResult == null,
                                    $"veto returned {veto.Disposition}/{veto.GroupedUnits}/{veto.NativeResult}");
                            }
                        }
                        Runner.Require(vetoes == 1 && group.All(actor => QueuedUnitIds(cohorts).Contains(actor.Id)),
                            "the veto must visit the shared publisher once and preserve all running queue members");

                        lock (WorldActions.Engine())
                        {
                            var director = EditorDirector.instance;
                            bool previousShift = director.shiftPressed;
                            director.shiftPressed = true;
                            try
                            {
                                Runner.Require(UnitOrders.TryMove(owner, ids, replacement.X, replacement.Y, out var order, out string why) &&
                                    order.GroupedUnits == ids.Length && order.Disposition != UnitOrderDisposition.Unconfirmed,
                                    $"API replacement was refused or unobserved: {order.Disposition}/{order.NativeResult}: {why}");
                                AcceptLog.Info($"UNIT_ORDERS_SHIFT disposition={order.Disposition} group={order.GroupId} shift={director.shiftPressed} vetoes={vetoes}");
                            }
                            finally { director.shiftPressed = previousShift; }
                        }
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("API recipients reach the replacement while other members finish their queue", () =>
                            Progress("api-replace", () => AllNear(moved, replacement) && AllNear(stay, w3) &&
                                QueueCohortCount(cohorts) == 0, 6500));
                        if (!AllNear(moved, replacement)) problems.Add("API recipients missed the replacement with Shift held");
                        if (!AllNear(stay, w3)) problems.Add("the other members lost their queued destination");
                        if (QueuedUnitIds(cohorts).Overlaps(ids)) problems.Add("API recipients still have queued work");
                        break;
                    }
                    case "split-merge":
                    {
                        var split = new[] { group[0], group[1], actors[4], actors[5] };
                        var queuedSplit = new[] { group[0], group[1] };
                        var stay = new[] { group[2], group[3] };
                        foreach (Wait wait in SelectAcrossTribes(split.Select(actor => actor.Id).ToArray())) yield return wait;
                        foreach (Wait wait in RegressionClick(replacement, () => QueueGroundHover(replacement), _ => { })) yield return wait;
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        AcceptLog.Info($"PATHFINDING_QUEUE_EVENT case={label} event=split tick={eventTick} cohorts={QueueCohortCount(cohorts)}");
                        // (a) A plain click to the mixed selection: the queued pair keeps its queue (intended), only the
                        // fresh pair takes the click. Run 034: the player's group move raised no recorded OnUnitMoveHere for
                        // the fresh pair although it arrived, so arrival is judged by position, like every other target here.
                        var fresh = new[] { actors[4], actors[5] };
                        yield return new Until("the plain click brought the fresh pair to the replacement", () => Progress("split-click",
                            () => AllNear(fresh, replacement), 400));
                        var queuedBeforeStop = QueuedUnitIds(cohorts);
                        Runner.Require(queuedSplit.All(actor => queuedBeforeStop.Contains(actor.Id)),
                            $"test timing: the queued pair finished its queue before the HUD Stop: {DescribeGroupActors(actors)}");
                        if (queuedSplit.Any(actor => NearGroupWaypoint(PathfindingShiftOrders.Tile(actor.Id), replacement)) ||
                            watch.MovedTowards(replacement, eventTick, queuedSplit.Select(a => a.Id)).Count > 0)
                            problems.Add("a plain click to the mixed selection ended the queue of the queued pair");
                        if (!AllNear(fresh, replacement))
                            problems.Add("the plain click did not reach the fresh pair");
                        // (b) HUD Stop: the whole selection joins the commanded selection tribe, the queued pair's queue ends.
                        MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        AcceptLog.Info($"PATHFINDING_QUEUE_EVENT case={label} event=stop tick={eventTick} cohorts={QueueCohortCount(cohorts)}");
                        yield return new Until("the HUD Stop gathered the selection into one tribe", () => Progress("split-stop", () =>
                            split.Select(actor => RegressionTribe(actor.Id)).Distinct().Count() == 1 &&
                            !queuedSplit.Any(actor => QueuedUnitIds(cohorts).Contains(actor.Id)), 200));
                        var stopTribes = split.Select(actor => RegressionTribe(actor.Id)).ToList();
                        AcceptLog.Info($"PATHFINDING_QUEUE_STOP_GATHER case={label} tribes=[{string.Join(",", stopTribes)}] " +
                            $"queued=[{string.Join(",", QueuedUnitIds(cohorts))}] cohorts={QueueCohortCount(cohorts)}");
                        if (stopTribes.Distinct().Count() != 1) problems.Add($"the HUD Stop left the selection in several tribes [{string.Join(",", stopTribes)}]");
                        if (queuedSplit.Any(actor => QueuedUnitIds(cohorts).Contains(actor.Id))) problems.Add("the HUD Stop kept the queue of the queued pair");
                        if (problems.Count > 0) break;
                        int stopTick = eventTick;
                        foreach (Wait wait in RegressionClick(replacement, () => QueueGroundHover(replacement), _ => { })) yield return wait;
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        AcceptLog.Info($"PATHFINDING_QUEUE_EVENT case={label} event=replacement tick={eventTick} cohorts={QueueCohortCount(cohorts)}");
                        yield return new Until("the stopped selection reached the replacement and the rest finished its queue", () =>
                            Progress("split", () => AllNear(split, replacement) && AllNear(stay, w3) && QueueCohortCount(cohorts) == 0, 6000));
                        if (!AllNear(split, replacement)) problems.Add("the click after the HUD Stop did not bring the whole selection to the replacement");
                        if (!AllNear(stay, w3)) problems.Add("the unselected members did not finish their own queue");
                        var leaked = watch.MovedTowards(w3, stopTick, split.Select(a => a.Id));
                        if (leaked.Count > 0) problems.Add($"selected members still ran the old queue after the HUD Stop: [{string.Join(",", leaked)}]");
                        if (problems.Count > 0) break;
                        int maxCohorts = 0;
                        foreach (Wait wait in EnqueueByMouse(actors.Select(actor => actor.Id).ToArray(), new[] { (v1, 0), (v2, 0) }, acrossTribes: true)) yield return wait;
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        AcceptLog.Info($"PATHFINDING_QUEUE_EVENT case={label} event=merge tick={eventTick} cohorts={QueueCohortCount(cohorts)}");
                        yield return new Until("the merged group finished its new queue", () =>
                        {
                            maxCohorts = Math.Max(maxCohorts, QueueCohortCount(cohorts));
                            return Progress("merge", () => AllNear(actors, v2) && QueueCohortCount(cohorts) == 0, 6000);
                        });
                        if (!AllNear(actors, v2)) problems.Add("the merged group did not reach its last waypoint");
                        if (maxCohorts > 1) problems.Add($"the merged selection ran in {maxCohorts} cohorts");
                        break;
                    }
                    case "split-loss":
                    case "active-loss":
                    case "target-loss":
                    {
                        if (kind == "active-loss" || kind == "split-loss")
                        {
                            yield return new Until("the middle attack is active before removing its target", () =>
                            {
                                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < enqueued + 3000,
                                    "no accepted attack on the fixture target");
                                lock (watch.Targets)
                                    if (!watch.Targets.Any(o => o.Command == TribeAICommand.AttackUnit &&
                                        o.Target == enemyUnit && o.Result == 1 && o.Tick >= enqueued)) return false;
                                return group.Any(actor => ReadRegressionOrder(actor.Id, actor.Global).AIOrder ==
                                    (int)TribeAICommand.AttackUnit);
                            });
                            Runner.Require(ReadRegressionActorIdentity(enemyUnit) == enemyGlobal &&
                                QueueCohortCount(cohorts) > 0, "target or follow-up disappeared before cancellation");
                            if (kind == "split-loss")
                            {
                                foreach (var wait in SelectAcrossTribes(group.Take(2).Select(a => a.Id).ToArray())) yield return wait;
                                var tribes = group.Select(a => RegressionTribe(a.Id)).ToArray();
                                AcceptLog.Info($"QUEUE_SPLIT tribes={string.Join(",", tribes)} cohorts={QueueCohortCount(cohorts)}");
                                Runner.Require(tribes.All(id => id > 0) && tribes[0] == tribes[1] && tribes[2] == tribes[3] &&
                                    tribes[0] != tribes[2] && ReadRegressionActorIdentity(enemyUnit) == enemyGlobal, "split preconditions");
                            }
                            else
                            {
                                replayGroup = group.ToList();
                                replayDestination = w3;
                                replayTarget = (enemyUnit, enemyGlobal);
                                SaveAttack();
                                AcceptLog.Info($"QUEUE_ACTIVE_TARGET enemy={enemyUnit}/{enemyGlobal} tick={Volatile.Read(ref FrameworkPlugin.Ticks)}");
                            }
                        }
                        RemoveRegressionActor(enemyUnit, enemyGlobal);
                        eventTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        AcceptLog.Info($"PATHFINDING_QUEUE_EVENT case={label} event=target-removed tick={eventTick} cohorts={QueueCohortCount(cohorts)}");
                        yield return new Until("the group skipped the lost target and finished the queue", () =>
                            Progress("target-loss", () => AllNear(group, w3) && QueueCohortCount(cohorts) == 0, 6000));
                        if (kind == "split-loss")
                        {
                            lock (watch.Moves)
                            {
                                var counts = group.Select(a => watch.Moves.Count(m => m.Tick >= eventTick &&
                                    m.Unit == a.Id && m.Global == a.Global && NearGroupWaypoint(m.Tile, w3))).ToArray();
                                AcceptLog.Info("QUEUE_FOLLOW_UP acceptedPerUnit=" + string.Join(",", counts));
                                if (counts.Any(n => n != 1)) problems.Add("expected one accepted move per split member");
                            }
                        }
                        if (!AllNear(group, w3)) problems.Add("the move after the lost attack target did not run");
                        if (QueueCohortCount(cohorts) != 0) problems.Add("the queue did not finish after the lost target");
                        lock (watch.Targets)
                            foreach (var order in watch.Targets.Where(order => order.Tick > eventTick && order.Target == enemyUnit && order.Result == 1))
                                problems.Add($"an attack on the removed target was accepted at tick {order.Tick} ({order.Command})");
                        if (group.Any(actor => ReadRegressionOrder(actor.Id, actor.Global).AIOrder == (int)TribeAICommand.AttackUnit))
                            problems.Add("members still hold an AttackUnit order");
                        break;
                    }
                }
                finished = true;
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                watch?.Dispose();
                AcceptLog.Info($"PATHFINDING_QUEUE_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} cohorts={QueueCohortCount(cohorts)} " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                // The killed member of the death case is left to the game (its corpse slot may be reused).
                ReleaseRegressionActors(actors.Where(actor => kind != "death" || actor != actors[0]).Select(actor => (actor.Id, actor.Global)).ToArray());
                if (enemyUnit != 0) RemoveRegressionActor(enemyUnit, enemyGlobal);
            }
            foreach (Wait wait in RemoveGroupActors(actors.Where(actor => kind != "death" || actor != actors[0]).ToList())) yield return wait;
            yield return new Until("the queue state is empty after cleanup", () => QueueCohortCount(cohorts) == 0);
        }

        // ---------------------------------------------------------------------------------------------------------
        // GRP-04 remainder.

        // args: <start moat|dry> <target crest|inside> <composition>. The first Shift waypoint of a one-pass chain is a new
        // native order with the PatrolOnce sentinel; the excluded members leave into one new tribe with the previous order
        // fields, are deselected and keep their order; the admitted members run the chain to the clicked surface.
        private static IEnumerable<Wait> GroupPatrolOnce(Step step)
        {
            string startKind = step.Arg(0), targetKind = step.Arg(1);
            var composition = ParseGroupComposition(step.Arg(2));
            string label = $"{step.Id}:{startKind}->{targetKind}";
            GroupTarget target;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                target = ResolveGroupTarget(targetKind);
                pool = GroupStartPool(startKind);
                VerifyGroupLadders();
            }
            var actors = SpawnGroupActors(composition, pool, excludedFirst: false);
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            Runner.Require(excluded.Count > 0, "the one-pass case needs excluded members");
            var problems = new List<string>();
            bool finished = false;
            int tribe = 0, splitTribe = 0, orders = 0;
            long result = -1;
            PatrolTribeState before = null, after = null, split = null;
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            Action<int> observe = _ => ObserveGroupActors(actors, target);
            var cohorts = QueueCohorts();
            try
            {
                foreach (Wait wait in AwaitEmptyQueue(cohorts, label)) yield return wait;
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                tribe = RegressionTribe(actors[0].Id);
                int leader = GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe);
                Runner.Require(capable.Any(actor => actor.Id == leader), $"test precondition: native leader {leader} is not an admitted member");
                lock (WorldActions.Engine())
                    foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                yield return new Until("excluded members hold their own live Move before the Shift waypoint", () =>
                    excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                GameTimeManagerAPI.Instance.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.TribeId != tribe || !args.IsNewOrder || args.IsPatrolPath != (short)TribePatrolMode.PatrolOnce) return;
                    if (args.Phase == EventHookPhase.Pre) { if (before == null) before = ReadPatrolTribe(tribe); return; }
                    if (Interlocked.Increment(ref orders) != 1) return;
                    result = args.ReturnValue;
                    after = ReadPatrolTribe(tribe);
                    var tribes = excluded.Select(actor => RegressionTribe(actor.Id)).Distinct().ToList();
                    if (tribes.Count == 1 && tribes[0] > 0 && tribes[0] != tribe) { splitTribe = tribes[0]; split = ReadPatrolTribe(splitTribe); }
                }))
                {
                    foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual, shift: true)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the one-pass order reached the native tribe", () =>
                        Volatile.Read(ref orders) > 0 || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                }
                AcceptLog.Info($"PATHFINDING_PATROL_ONCE_ORDER case={label} cursor={cursor} result={result} before=[{before}] after=[{after}] split=[{split}]");
                if (orders == 0) problems.Add("no native PatrolOnce order for the first Shift waypoint");
                else
                {
                    if (result != 1) problems.Add($"PatrolOnce order result {result}");
                    if (after == null || after.Mode != (short)TribePatrolMode.PatrolOnce) problems.Add($"the tribe did not store the one-pass chain: [{after}]");
                    if (splitTribe == 0 || split == null) problems.Add($"excluded members did not move into one new tribe: [{string.Join(",", excluded.Select(actor => RegressionTribe(actor.Id)))}]");
                    else
                    {
                        if (!split.SameOrder(before)) problems.Add($"split tribe order fields differ from the previous order: before=[{before}] split=[{split}]");
                        string splitMembers = PatrolMembership(splitTribe, excluded);
                        if (splitMembers != null) problems.Add("split membership: " + splitMembers);
                    }
                    string chainMembers = PatrolMembership(tribe, capable);
                    if (chainMembers != null) problems.Add("chain membership: " + chainMembers);
                    int selectTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("only the chain members stay selected", () =>
                        PatrolSelectionIs(capable, excluded) || Volatile.Read(ref FrameworkPlugin.Ticks) >= selectTick + 60);
                    if (!PatrolSelectionIs(capable, excluded)) problems.Add($"selection after the split: {DescribePatrolSelection(actors)}");
                    foreach (var actor in excluded)
                    {
                        var order = ReadRegressionOrder(actor.Id, actor.Global);
                        if (order.Target != actor.Before.Target || order.AIOrder != actor.Before.AIOrder) problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {order}");
                    }
                    int arriveTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the chain members reached the clicked surface", () =>
                        capable.All(actor => target.Arrived(actor.Id)) || Volatile.Read(ref FrameworkPlugin.Ticks) >= arriveTick + 9000);
                    var late = capable.Where(actor => !target.Arrived(actor.Id)).Select(actor => actor.Id).ToList();
                    if (late.Count > 0) problems.Add($"chain members without arrival: [{string.Join(",", late)}]");
                    var onTarget = excluded.Where(actor => actor.OnTarget != 0).Select(actor => actor.Id).ToList();
                    if (onTarget.Count > 0) problems.Add($"excluded members reached the target surface: [{string.Join(",", onTarget)}]");
                }
                finished = true;
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                GameTimeManagerAPI.Instance.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_PATROL_ONCE_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} tribe={tribe} split={splitTribe} " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                ReleaseRegressionActors(actors.Select(actor => (actor.Id, actor.Global)).ToArray());
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
            yield return new Until("the one-pass queue state is empty after cleanup", () => QueueCohortCount(cohorts) == 0);
        }

        // args: <start moat|dry> <target crest> <composition> [skipped type, default MANGONEL]. GRP-04: a member Vanilla's
        // patrol skips itself (here a stationary siege engine) stays in the patrolling tribe; only the members excluded by
        // way, surface or position leave. The patrol still advances (the idle engine does not hold the legs).
        private static IEnumerable<Wait> GroupPatrolSkipped(Step step)
        {
            string startKind = step.Arg(0), targetKind = step.Arg(1);
            var composition = ParseGroupComposition(step.Arg(2));
            string skippedName = step.Arg(3, "MANGONEL");
            Runner.Require(Enum.TryParse("CHIMP_TYPE_" + skippedName, false, out eChimps skippedType) &&
                UnitCommandStationarySiege(skippedType), $"{skippedName} is not a stationary siege engine");
            string label = $"{step.Id}:{startKind}->{targetKind}+{skippedName}";
            GroupTarget target;
            List<(int X, int Y)> pool;
            int homeRegion;
            lock (WorldActions.Engine())
            {
                target = ResolveGroupTarget(targetKind);
                pool = GroupStartPool(startKind);
                VerifyGroupLadders();
                homeRegion = RegressionRegion(pool[0]);
            }
            Func<int, int, bool> home = (x, y) => RegressionRegion((x, y)) == homeRegion && !IsGroupMoatTile(x, y);
            var actors = SpawnGroupActors(composition, pool, excludedFirst: false);
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            Runner.Require(pool.Count > actors.Count + 2 * excluded.Count, "no free start tile for the stationary siege engine");
            var engineTile = pool[actors.Count];
            int engine = SpawnRegressionActor(owner, engineTile, skippedType);
            var engineActor = new GroupActor { Id = engine, Global = ReadRegressionActorIdentity(engine), Type = skippedType, Start = engineTile };
            var problems = new List<string>();
            bool finished = false;
            PatrolWatch watch = null;
            PatrolPhase phase = null;
            int tribe = 0;
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).Append(engine).ToArray())) yield return wait;
                tribe = RegressionTribe(actors[0].Id);
                uint tribeGlobal;
                lock (WorldActions.Engine()) tribeGlobal = ReadPatrolTribe(tribe)?.Global ?? 0;
                Runner.Require(tribe > 0 && tribeGlobal != 0 && RegressionTribe(engine) == tribe,
                    $"test precondition: the siege engine is not in the selected tribe ({RegressionTribe(engine)} vs {tribe})");
                int leader = GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe);
                Runner.Require(capable.Any(actor => actor.Id == leader), $"test precondition: native leader {leader} is not an admitted member");
                lock (WorldActions.Engine())
                    foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                yield return new Until("excluded members hold their own live Move before the patrol", () =>
                    excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                watch = new PatrolWatch(actors, target);
                phase = watch.Begin(label, tribe, tribeGlobal, target.Tile, home, target.Surface);
                foreach (Wait wait in IssueHudPatrol(watch, phase, target.Tile)) yield return wait;
                if (phase.Result != 1) problems.Add($"patrol order result {phase.Result}");
                if (RegressionTribe(engine) != tribe) problems.Add($"the {skippedName} left the patrol tribe (now {RegressionTribe(engine)})");
                string members = PatrolMembership(tribe, capable.Append(engineActor));
                if (members != null) problems.Add("patrol membership: " + members);
                if (excluded.Count > 0)
                {
                    if (phase.SplitTribe == 0) problems.Add("excluded members did not leave into one new tribe");
                    else
                    {
                        string splitMembers = PatrolMembership(phase.SplitTribe, excluded);
                        if (splitMembers != null) problems.Add("split membership: " + splitMembers);
                    }
                }
                int orderTick = phase.PostTick;
                yield return new Until("the patrol advanced two legs with the idle siege engine in its tribe", () =>
                {
                    lock (WorldActions.Engine()) return phase.Changes.Count >= 2 || Volatile.Read(ref FrameworkPlugin.Ticks) >= orderTick + 20000;
                });
                lock (WorldActions.Engine())
                    if (phase.Changes.Count < 2) problems.Add($"only {phase.Changes.Count}/2 patrol legs with the {skippedName} in the tribe");
                if (PathfindingShiftOrders.Tile(engine) != engineTile) problems.Add($"the {skippedName} moved to {PathfindingShiftOrders.Tile(engine)}");
                if (RegressionTribe(engine) != tribe) problems.Add($"the {skippedName} left the patrol tribe during the legs");
                finished = true;
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                watch?.Dispose();
                AcceptLog.Info($"PATHFINDING_PATROL_SKIPPED_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} tribe={tribe} " +
                    $"split={phase?.SplitTribe ?? 0} legs={phase?.Changes.Count ?? 0} engine={DescribeRegressionActor(engine)} problems=[{string.Join("; ", problems)}] " +
                    $"members={DescribeGroupActors(actors)}");
                ReleaseRegressionActors(actors.Select(actor => (actor.Id, actor.Global)).Append((engine, engineActor.Global)).ToArray());
            }
            foreach (Wait wait in RemoveGroupActors(actors.Append(engineActor).ToList())) yield return wait;
        }

        // Pathfinding's list (UnitCommandPathRuntime.IsStationarySiege): Trebuchet, Mangonel, Ballista.
        private static bool UnitCommandStationarySiege(eChimps type) =>
            type == eChimps.CHIMP_TYPE_TREBUCHET || type == eChimps.CHIMP_TYPE_MANGONEL || type == eChimps.CHIMP_TYPE_BALLISTA;
    }
}
