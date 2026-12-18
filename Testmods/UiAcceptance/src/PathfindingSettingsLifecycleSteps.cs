using APIShared;
using APIShared.Pathfinding;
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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace UiAcceptance
{
    // Pathfinding SYS-01/SYS-02 and the WEG-05 base capability (Pathfinding/Anforderungen.md, 12.12.2026):
    // slotless ladders are always active while the mod runs, only EnableMod=false restores Vanilla; the
    // retired EnableLadderAttackPathfindingFix must not break old presets; the read-only info entry explains it.
    // Missions, save/load during a climb and the personal performance switch are covered as lifecycle cases.
    internal static partial class PathfindingHoverSteps
    {
        private const string SettingsModel = "Pathfinding.PathfindingPlugin::processRoot.Settings";
        private const string RetiredLadderSetting = "EnableLadderAttackPathfindingFix";

        private sealed class KeptClimb
        {
            internal int Id, Ladder;
            internal uint Global, LadderGlobal;
            internal (int X, int Y) Position, Target;
            internal (int X, int Y)? Replacement;
            internal int Height;
            internal bool SlotlessModel;
            internal List<GroupActor> Group;
        }

        private sealed class SimSample
        {
            internal int Offset;
            internal (int X, int Y) Position, Target, Marker;
            internal int Order, PlanIndex, PlanLength;

            internal bool Arrived => Position == Target && PlanLength > 0 && PlanIndex >= PlanLength;

            // Everything an order decides (destination, marker, command, route length), without the walk phase.
            internal string Outcome => $"target={Target} marker={Marker} order={Order} planLength={PlanLength}";

            internal bool SameState(SimSample other) => Position == other.Position && Target == other.Target &&
                Marker == other.Marker && Order == other.Order && PlanIndex == other.PlanIndex && PlanLength == other.PlanLength;

            public override string ToString() =>
                $"+{Offset} pos={Position} target={Target} marker={Marker} order={Order} plan={PlanIndex}/{PlanLength}";
        }

        private sealed class SimRun
        {
            internal string Label, World;
            internal List<eChimps> Types = new List<eChimps>();
            // One sample per simulation tick after the accepted order (offset 1..end), per member.
            internal List<SimSample>[] Samples;
            internal SimSample[] Dispatched, Arrivals;
            // Mission ticks (sim tick counter of the frame provider) at spawn and at the accepted order.
            internal int SpawnMissionTick = -1, OrderMissionTick = -1;

            // Tiles in walking order (consecutive duplicates removed): the route, independent of the walk phase.
            internal string Route(int member)
            {
                var tiles = new List<(int X, int Y)>();
                foreach (var sample in Samples[member])
                {
                    if (tiles.Count == 0 || tiles[tiles.Count - 1] != sample.Position) tiles.Add(sample.Position);
                    if (ReferenceEquals(sample, Arrivals[member])) break;
                }
                return string.Join(" ", tiles);
            }

            internal bool TrajectoryMatches(SimRun other, int shift)
            {
                for (int member = 0; member < Samples.Length; member++)
                {
                    var left = Samples[member];
                    var right = other.Samples[member];
                    if (Math.Abs(left.Count - right.Count) > Math.Abs(shift)) return false;
                    int start = Math.Max(0, -shift), end = Math.Min(left.Count, right.Count - shift);
                    for (int sample = start; sample < end; sample++)
                        if (!left[sample].SameState(right[sample + shift])) return false;
                }
                return true;
            }
        }

        // Logged offsets of the per-tick trajectory; sampling ends once every member arrived and the minimum passed.
        private static readonly int[] SimSampleOffsets = { 20, 60, 150, 300 };
        private const int SimMinimumTicks = 300, SimMaximumTicks = 2000;
        private static readonly Dictionary<string, SimRun> simRuns = new Dictionary<string, SimRun>(StringComparer.Ordinal);
        private static KeptClimb keptClimb;
        private static string climbSavePath;

        private static void RegisterSettingsLifecycleSteps()
        {
            Runner.Register("PathfindingSettings.LadderInfoEntry", SettingsLadderInfoEntry);
            Runner.Register("PathfindingSettings.ImportRetiredPreset", SettingsImportRetiredPreset);
            Runner.Register("PathfindingSettings.ExpectEffective", SettingsExpectEffective);
            Runner.Register("PathfindingSettings.ExpectLadderModel", SettingsExpectLadderModel);
            Runner.Register("PathfindingSettings.LadderMove", SettingsLadderMove);
            Runner.Register("PathfindingSettings.LadderReorder", SettingsLadderReorder);
            Runner.Register("PathfindingSettings.ModOffAttack", SettingsModOffAttack);
            Runner.Register("PathfindingSettings.ClimbSave", SettingsClimbSave);
            Runner.Register("PathfindingSettings.ClimbReload", SettingsClimbReload);
            Runner.Register("PathfindingSettings.ClimbVerify", SettingsClimbVerify);
            Runner.Register("PathfindingSettings.SimSnapshot", SettingsSimSnapshot);
            RegisterQueueFormationSteps();
        }

        private static object PathfindingSettingsModel() =>
            GameSteps.ResolveStatic(SettingsModel) ?? throw new StepFailure("Pathfinding settings model is unavailable");

        private static bool ReadPathfindingBool(object model, string name)
        {
            object value = model.GetType().GetProperty(name)?.GetValue(model, null);
            Runner.Require(value is bool, $"Pathfinding setting {name} is not a readable bool ({value ?? "missing"})");
            return (bool)value;
        }

        // Used by PathfindingRegression.ClosedWallNearOwnKeep mod-off: Pathfinding is installed but globally off.
        private static void RequirePathfindingModOff()
        {
            object model = PathfindingSettingsModel();
            Runner.Require(!ReadPathfindingBool(model, "EnableMod"), "test precondition: Pathfinding EnableMod must be false");
            AcceptLog.Info("PATHFINDING_SETTINGS_EFFECTIVE EnableMod=False");
        }

        private static string LocalizedPathfindingText(object model, string key)
        {
            object table = model.GetType().GetProperty("Text")?.GetValue(model, null);
            PropertyInfo item = table?.GetType().GetProperty("Item", new[] { typeof(string) });
            Runner.Require(item != null, "the Pathfinding settings model exposes no Text[key] table");
            return item.GetValue(table, new object[] { key }) as string;
        }

        // The info CheckBox has no x:Name; it is the visible CheckBox of the Pathfinding page with the localized title.
        private static Noesis.CheckBox FindPathfindingCheckBox(string modelType, string content)
        {
            foreach (NoesisView view in UnityEngine.Object.FindObjectsOfType<NoesisView>())
            {
                if (view == null || view.Content == null) continue;
                var pending = new Queue<Noesis.DependencyObject>();
                pending.Enqueue(view.Content);
                for (int visited = 0; pending.Count > 0 && visited < 40000; visited++)
                {
                    Noesis.DependencyObject node = pending.Dequeue();
                    if (node is Noesis.CheckBox box && box.DataContext?.GetType().Name == modelType && Equals(box.Content, content))
                        return box;
                    for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(node); i++)
                        pending.Enqueue(Noesis.VisualTreeHelper.GetChild(node, i));
                }
            }
            return null;
        }

        // args: none. Needs the open hub with the Pathfinding_Serp tab selected (ModSettings.SelectTab).
        private static IEnumerable<Wait> SettingsLadderInfoEntry(Step step)
        {
            object model = PathfindingSettingsModel();
            string title = LocalizedPathfindingText(model, "SlotlessLaddersInfo");
            string help = LocalizedPathfindingText(model, "SlotlessLaddersInfoHelp");
            Runner.Require(!string.IsNullOrWhiteSpace(title) && title != "SlotlessLaddersInfo", $"the info title is not localized: '{title}'");
            Runner.Require(!string.IsNullOrWhiteSpace(help) && help != "SlotlessLaddersInfoHelp", $"the info tooltip is not localized: '{help}'");
            Runner.Require(ReadPathfindingBool(model, "SlotlessLaddersAlwaysActive"), "SlotlessLaddersAlwaysActive must always be true");
            // The retired switch must be gone from the model (no hidden second ladder switch).
            Runner.Require(model.GetType().GetProperty(RetiredLadderSetting) == null, $"{RetiredLadderSetting} still exists on the settings model");
            Noesis.CheckBox box = null;
            yield return new Until("the slotless ladder info entry on the Pathfinding page", () =>
                (box = FindPathfindingCheckBox(model.GetType().Name, title)) != null && box.IsVisible);
            var tip = Noesis.ToolTipService.GetToolTip(box) as Noesis.ToolTip;
            Runner.Require(tip != null, "the ladder info entry has no explicit ToolTip");
            int duration = Noesis.ToolTipService.GetShowDuration(box);
            bool onDisabled = Noesis.ToolTipService.GetShowOnDisabled(box);
            // Run 023: a closed ToolTip is outside the visual tree, so its Content binding is still empty. Open it on its
            // owner like a hover does (same way as SpectatorTooltipPixels), read the shown text, then restore it.
            Noesis.UIElement previousTarget = tip.PlacementTarget;
            bool previousOpen = tip.IsOpen;
            object shown;
            try
            {
                tip.PlacementTarget = box;
                tip.IsOpen = true;
                yield return new Until("the ladder info tooltip opened", () => tip.IsOpen && tip.IsLoaded && tip.IsVisible);
                yield return NextFrame.Instance;
                shown = tip.Content;
            }
            finally
            {
                try { tip.IsOpen = false; tip.PlacementTarget = previousTarget; if (previousOpen) tip.IsOpen = true; }
                catch (Exception error) { AcceptLog.Warn("PATHFINDING_SETTINGS_LADDER_INFO tooltip restore failed: " + error.Message); }
            }
            AcceptLog.Info($"PATHFINDING_SETTINGS_LADDER_INFO visible={box.IsVisible} checked={box.IsChecked} enabled={box.IsEnabled} " +
                $"tooltip='{shown}' duration={duration} showOnDisabled={onDisabled}");
            var problems = new List<string>();
            if (box.IsChecked != true) problems.Add($"not checked ({box.IsChecked})");
            if (box.IsEnabled) problems.Add("editable");
            if (!Equals(shown, help)) problems.Add($"tooltip '{shown}' differs from '{help}'");
            if (duration != 60000) problems.Add($"tooltip duration {duration}");
            if (!onDisabled) problems.Add("tooltip hidden while disabled");
            Runner.Require(problems.Count == 0, "ladder info entry: " + string.Join("; ", problems));
        }

        private static object PresetController(object model)
        {
            for (Type type = model.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField("presetController", BindingFlags.Instance | BindingFlags.NonPublic);
                if (field != null) return field.GetValue(model) ?? throw new StepFailure("the Pathfinding preset controller is not initialized");
            }
            throw new StepFailure("the Pathfinding settings model has no preset controller");
        }

        // A personal preset as an older Pathfinding/BFQoL user exported it: still carrying the retired
        // EnableLadderAttackPathfindingFix=false. Import + load through the preset system's own entry points,
        // then the preset file is deleted again; the applied working settings stay (APIShared contract).
        private static IEnumerable<Wait> SettingsImportRetiredPreset(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "presets are loaded only outside missions");
            object model = PathfindingSettingsModel();
            object controller = PresetController(model);
            Type type = controller.GetType();
            string id = "serp-acceptance-retired-ladder-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var fixedValues = new Dictionary<string, bool>
            {
                [RetiredLadderSetting] = false,
                ["EnableMod"] = true,
                ["EnableImprovedManualUnitCommands"] = true,
                ["EnableFriendlyMoatTraversal"] = true,
                ["EnablePathfindingCore"] = true,
            };
            string json = "{\"schemaVersion\":1,\"id\":\"" + id + "\",\"name\":\"Acceptance retired ladder switch\",\"targetGuid\":\"Pathfinding_Serp\",\"settings\":{" +
                string.Join(",", fixedValues.Select(entry => $"\"{entry.Key}\":{{\"mode\":\"fixed\",\"value\":{(entry.Value ? "true" : "false")}}}")) + "}}";
            long mark = AcceptLog.Position;
            string path = null;
            object preset = null;
            try
            {
                path = (string)AccessTools.Method(type, "ImportPresetJson").Invoke(controller, new object[] { json });
                Runner.Require(File.Exists(path), $"the imported preset file {path} is missing");
                var presets = AccessTools.Field(type, "publishedPresets")?.GetValue(controller) as IEnumerable;
                Runner.Require(presets != null, "the preset catalog is not readable");
                preset = presets.Cast<object>().FirstOrDefault(entry =>
                    string.Equals(AccessTools.Property(entry.GetType(), "Id")?.GetValue(entry, null) as string ?? AccessTools.Field(entry.GetType(), "Id")?.GetValue(entry) as string,
                        id, StringComparison.OrdinalIgnoreCase));
                Runner.Require(preset != null, $"the imported preset {id} did not enter the catalog");
                AccessTools.Method(type, "LoadPreset").Invoke(controller, new[] { preset });
                foreach (var entry in fixedValues.Where(entry => entry.Key != RetiredLadderSetting))
                    Runner.Require(ReadPathfindingBool(model, entry.Key) == entry.Value, $"the loaded preset did not apply {entry.Key}={entry.Value}");
                Runner.Require(model.GetType().GetProperty(RetiredLadderSetting) == null, $"{RetiredLadderSetting} reappeared on the model");
                var errors = AcceptLog.Errors(mark);
                Runner.Require(errors.Count == 0, "preset import/load logged errors: " + string.Join(" | ", errors));
                AcceptLog.Info($"PATHFINDING_SETTINGS_RETIRED_PRESET loaded id={id} path={path} json={json}");
            }
            finally
            {
                // Delete through the preset system so its catalog stays consistent; the file is the only artifact.
                if (preset != null)
                    try { AccessTools.Method(type, "DeletePersonalPreset").Invoke(controller, new[] { preset }); }
                    catch (Exception error) { AcceptLog.Warn("PATHFINDING_SETTINGS_RETIRED_PRESET delete failed: " + (error.InnerException?.Message ?? error.Message)); }
                if (path != null && File.Exists(path)) File.Delete(path);
            }
            Runner.Require(path == null || !File.Exists(path), "the imported acceptance preset file was not removed");
            foreach (var entry in fixedValues.Where(entry => entry.Key != RetiredLadderSetting))
                Runner.Require(ReadPathfindingBool(model, entry.Key) == entry.Value, $"removing the preset file changed {entry.Key}");
            yield break;
        }

        // args: Name=value ... (bool settings of the Pathfinding model, read in or outside a mission)
        private static IEnumerable<Wait> SettingsExpectEffective(Step step)
        {
            object model = PathfindingSettingsModel();
            foreach (string pair in step.Args)
            {
                int split = pair.IndexOf('=');
                Runner.Require(split > 0, $"expected Name=value, got {pair}");
                string name = pair.Substring(0, split);
                bool expected = bool.Parse(pair.Substring(split + 1));
                Runner.Require(ReadPathfindingBool(model, name) == expected, $"unexpected effective {name} (expected {expected})");
            }
            AcceptLog.Info("PATHFINDING_SETTINGS_EFFECTIVE " + string.Join(" ", step.Args));
            yield break;
        }

        // args: native|slotless [count]. The ladder of PathfindingRegression.AttachLadder; slotless also checks that the
        // session holds exactly <count> ladders (a restarted mission must not inherit ladders of the previous one).
        private static IEnumerable<Wait> SettingsExpectLadderModel(Step step)
        {
            string expected = step.Arg(0);
            Runner.Require(expected == "native" || expected == "slotless", "ExpectLadderModel expects native|slotless");
            lock (HuntSteps.Engine())
            {
                Runner.Require(regressionLadderId != 0, "no fixture ladder (PathfindingRegression.AttachLadder)");
                Runner.Require(SlotlessLadderState.TryGet(regressionLadderId, regressionLadderGlobalId, out var ladder, out bool accepting),
                    "the fixture ladder is neither slotless nor a native ladder record: " + DescribeNativeLadderRecord(regressionLadderId));
                var session = SlotlessLadderState.Read(out bool sessionAccepting);
                AcceptLog.Info($"PATHFINDING_SETTINGS_LADDER_MODEL expected={expected} ladder=[{ladder}] accepting={accepting} " +
                    $"session=[{string.Join("; ", session)}] sessionAccepting={sessionAccepting} nativeRecord={DescribeNativeLadderRecord(regressionLadderId)}");
                Runner.Require(ladder.Installed && accepting, "the fixture ladder is not installed or does not accept orders");
                if (expected == "native")
                {
                    Runner.Require(ladder.Native, "EnableMod=false must leave Vanilla's portal ladder, found a slotless ladder");
                    Runner.Require(session.Count == 0, "EnableMod=false still runs a slotless ladder session");
                }
                else
                {
                    Runner.Require(!ladder.Native, "Pathfinding is on: the ladder must be slotless, found a native portal record");
                    if (step.Args.Length > 1)
                        Runner.Require(session.Count == step.Int(1), $"the slotless session holds {session.Count} ladders, expected {step.Int(1)}");
                }
            }
            yield break;
        }

        private static unsafe bool ReadLadderClimb(int id, uint global, out bool native, out uint ladderGlobal)
        {
            native = false;
            ladderGlobal = 0;
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global ||
                !SlotlessLadderState.TryGetClimb(unit, out var ladder)) return false;
            native = ladder.Native;
            ladderGlobal = ladder.GlobalId;
            return true;
        }

        // args: <dry> <count> <native|slotless>. <count> Macemen from the dry outside of the ring are clicked onto the crest;
        // every one must climb a ladder of the expected model and stand on the wall. With manual commands off this is
        // Vanilla's group handling where each unit takes the ladder on its own (WEG-05).
        private static IEnumerable<Wait> SettingsLadderMove(Step step)
        {
            string startKind = step.Arg(0);
            int count = step.Int(1);
            bool native = step.Arg(2) == "native";
            Runner.Require(step.Arg(2) == "native" || step.Arg(2) == "slotless", "LadderMove expects native|slotless");
            GroupTarget target;
            List<(int X, int Y)> pool;
            lock (HuntSteps.Engine())
            {
                target = ResolveGroupTarget("crest");
                pool = GroupStartPool(startKind);
                VerifyGroupLadders();
            }
            var actors = SpawnGroupActors(Enumerable.Repeat((eChimps.CHIMP_TYPE_MACEMAN, true), count).ToList(), pool, false);
            var climbs = new Dictionary<int, (bool Native, uint Ladder)>();
            var approaches = new HashSet<int>();
            Action<int> observe = tick =>
            {
                lock (climbs)
                    foreach (var actor in actors)
                    {
                        if (!climbs.ContainsKey(actor.Id) && ReadLadderClimb(actor.Id, actor.Global, out bool climbNative, out uint ladder))
                            climbs[actor.Id] = (climbNative, ladder);
                        if (SlotlessLadderState.TryGetApproach(actor.Id, actor.Global, out _, includeNative: false)) approaches.Add(actor.Id);
                    }
            };
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            bool finished = false;
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                GameTimeManagerAPI.Instance.OnTick += observe;
                foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual)) yield return wait;
                int clickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks), lastLog = clickTick;
                yield return new Until("every Maceman stands on the wall", () =>
                {
                    int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    if (now - lastLog >= 500)
                    {
                        lastLog = now;
                        AcceptLog.Info($"PATHFINDING_SETTINGS_LADDER_MOVE_PROGRESS tick={now - clickTick} {DescribeGroupActors(actors)}");
                    }
                    return actors.All(actor => IsOnWall(actor.Id)) || now >= clickTick + 6000;
                });
                var late = actors.Where(actor => !IsOnWall(actor.Id)).Select(actor => actor.Id).ToList();
                if (late.Count > 0) problems.Add($"Macemen without arrival on the wall: [{string.Join(",", late)}]");
                lock (climbs)
                {
                    var noClimb = actors.Where(actor => !climbs.ContainsKey(actor.Id)).Select(actor => actor.Id).ToList();
                    if (noClimb.Count > 0) problems.Add($"no recorded ladder climb: [{string.Join(",", noClimb)}]");
                    var wrong = climbs.Where(entry => entry.Value.Native != native).Select(entry => $"{entry.Key}:native={entry.Value.Native}").ToList();
                    if (wrong.Count > 0) problems.Add($"ladder model differs from {step.Arg(2)}: [{string.Join(",", wrong)}]");
                    if (native && approaches.Count > 0) problems.Add($"Pathfinding slotless approaches with EnableMod=false: [{string.Join(",", approaches)}]");
                }
                finished = true;
                Runner.Require(problems.Count == 0, string.Join("; ", problems));
            }
            finally
            {
                GameTimeManagerAPI.Instance.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_SETTINGS_LADDER_MOVE_RESULT case={step.Id} model={step.Arg(2)} finished={finished} pass={finished && problems.Count == 0} " +
                    $"cursor={cursor} climbs=[{string.Join(" ", climbs.Select(entry => $"{entry.Key}:{entry.Value}"))}] problems=[{string.Join("; ", problems)}] " +
                    $"members={DescribeGroupActors(actors)}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
        }

        // EnableMod=false: a Maceman attacks a held Swordsman on the crest across the own native ladder. There is no
        // Vanilla oracle in the same process, so the outcome (damage, climb) is recorded as observation; the step only
        // fails if Pathfinding's ladder mechanics take part (slotless approach or slotless climb) or the click posts nothing.
        private static IEnumerable<Wait> SettingsModOffAttack(Step step)
        {
            RequirePathfindingModOff();
            var wall = (X: west, Y: wallCenter.Y);
            var target = (X: east, Y: wallCenter.Y);
            var start = (X: west - 4, Y: wallCenter.Y + 2);
            Runner.Require(RegressionLadderConnects(wall, RegressionRegion(start), RegressionRegion(target)),
                "the far wall target must be on the crest reached by the native ladder");
            int defender = SpawnRegressionActor(enemy, target, eChimps.CHIMP_TYPE_SWORDSMAN, onWall: true);
            int maceman = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
            uint defenderGlobal = ReadRegressionActorIdentity(defender), macemanGlobal = ReadRegressionActorIdentity(maceman);
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            long result = -1;
            bool slotless = false, climbed = false, climbedNative = false;
            uint health = 0, endHealth = 0;
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, target)) yield return wait;
                foreach (Wait wait in SelectRegressionActors(new[] { maceman })) yield return wait;
                health = ReadRegressionUnitHealth(defender);
                int tribe = RegressionTribe(maceman);
                Action<int> observe = tick =>
                {
                    if (SlotlessLadderState.TryGetApproach(maceman, macemanGlobal, out _, includeNative: false)) slotless = true;
                    if (ReadLadderClimb(maceman, macemanGlobal, out bool native, out _)) { climbed = true; climbedNative |= native; slotless |= !native; }
                };
                GameTimeManagerAPI.Instance.OnTick += observe;
                try
                {
                    using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.AICommand == TribeAICommand.AttackUnit &&
                            args.TargetValue1 == defender) result = args.ReturnValue;
                    }))
                    {
                        foreach (Wait wait in RegressionClick(target, () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                            actual => cursor = actual, defender)) yield return wait;
                        int clickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                        yield return new Until("the Vanilla attack observation window", () =>
                            IsOnWall(maceman) && ReadRegressionUnitHealth(defender) < health ||
                            !IsRegressionActorAlive(maceman, macemanGlobal) || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= clickTick + 3000);
                    }
                }
                finally { GameTimeManagerAPI.Instance.OnTick -= observe; }
                endHealth = ReadRegressionUnitHealth(defender);
                Runner.Require(!slotless, "Pathfinding's slotless ladder handling took part although EnableMod=false");
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_SETTINGS_MODOFF_ATTACK cursor={cursor} orderResult={result} climbed={climbed} nativeClimb={climbedNative} " +
                    $"slotless={slotless} defenderHp={health}->{endHealth} onWall={IsOnWall(maceman)} vanillaOutcome={(endHealth < health ? "damage" : "no-damage")} " +
                    $"actor={DescribeRegressionActor(maceman)}");
                RemoveRegressionActor(maceman, macemanGlobal);
                RemoveRegressionActor(defender, defenderGlobal);
            }
            yield return new Until("both mod-off attack actors retired", () =>
            {
                lock (HuntSteps.Engine()) return RegressionIdentityRemoved(maceman, macemanGlobal) && RegressionIdentityRemoved(defender, defenderGlobal);
            });
        }

        // A new Move during the active slotless transition is applied when the native climb
        // lands. A subsequent Stop clears the pending replacement before that landing.
        private static IEnumerable<Wait> SettingsLadderReorder(Step step)
        {
            bool stop = step.Arg(0) == "stop";
            bool forbid = step.Arg(0) == "forbid-before-landing";
            GroupTarget first;
            (int X, int Y) second;
            List<(int X, int Y)> pool;
            lock (HuntSteps.Engine())
            {
                first = ResolveGroupTarget("inside");
                int region = RegressionRegion(first.Tile);
                second = GroupInteriorTiles().FirstOrDefault(tile =>
                    Chebyshev(tile, first.Tile) >= 3 && RegressionRegion(tile) == region);
                Runner.Require(second != default, "the test needs two distinct ground Moves behind the ladder");
                pool = GroupStartPool("dry");
                VerifyGroupLadders();
            }
            bool formation = step.Arg(0) == "formation";
            var composition = new List<(eChimps, bool)> { (eChimps.CHIMP_TYPE_MACEMAN, true) };
            if (formation) composition.Add((eChimps.CHIMP_TYPE_KNIGHT, false));
            var group = SpawnGroupActors(composition, pool, false);
            var actor = group[0];
            RouteTileRuleSet rules = null;
            var time = GameTimeManagerAPI.Instance;
            Action<int> forbidTarget = null;
            try
            {
                foreach (Wait wait in SelectRegressionActors(group.Select(a => a.Id).ToArray())) yield return wait;
                foreach (Wait wait in RegressionClick(first.Tile, first.Hover, _ => { })) yield return wait;
                int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the Maceman is climbing the slotless ladder", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < start + 3000, "the Maceman never started climbing");
                        return ReadLadderClimb(actor.Id, actor.Global, out bool native, out _) && !native;
                    }
                });
                foreach (Wait wait in IssueClimbingLadderMove(actor, second, formation)) yield return wait;
                if (forbid)
                {
                    int forbidden = 0;
                    forbidTarget = tick =>
                    {
                        time.OnTick -= forbidTarget;
                        bool active = ReadLadderClimb(actor.Id, actor.Global, out _, out _) &&
                            RouteTileRules.TryRegister(UiAcceptancePlugin.Guid, "climber-forbidden-landing", out rules, out _) &&
                            rules.Set(second.X, second.Y, RouteTileEffect.Forbidden, players: 1u << owner);
                        Volatile.Write(ref forbidden, active ? 1 : -1);
                    };
                    time.OnTick += forbidTarget;
                    yield return new Until("the new target becomes forbidden during the climb", () => Volatile.Read(ref forbidden) != 0);
                    Runner.Require(Volatile.Read(ref forbidden) == 1, "the forbidden target rule missed the active climb");
                }
                if (stop) MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                Director.instance.SetEngineFrameRate(250);
                var expected = stop || forbid ? first.Tile : second;
                start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                bool arrived = false;
                yield return new Until("the climber completes the expected order", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        var order = ReadRegressionOrder(actor.Id, actor.Global);
                        arrived = PathfindingShiftOrders.Tile(actor.Id) == expected &&
                            order.Target == expected && !ReadLadderClimb(actor.Id, actor.Global, out _, out _);
                        return arrived || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= start + 3000;
                    }
                });
                AcceptLog.Info($"PATHFINDING_LADDER_REORDER stop={stop} forbidden={forbid} expected={expected} arrived={arrived} actor={DescribeRegressionActor(actor.Id)}");
                Runner.Require(arrived, "the climber finished without the expected target: " + DescribeRegressionActor(actor.Id));
            }
            finally
            {
                if (forbidTarget != null) time.OnTick -= forbidTarget;
                if (rules != null)
                {
                    Action<int> clearRule = null;
                    clearRule = _ => { rules.ClearAll(); time.OnTick -= clearRule; };
                    time.OnTick += clearRule;
                }
                Director.instance.SetEngineFrameRate(20);
                foreach (var member in group) RemoveRegressionActor(member.Id, member.Global);
            }
            foreach (Wait wait in RemoveGroupActors(group)) yield return wait;
        }

        private static IEnumerable<Wait> IssueClimbingLadderMove(GroupActor actor, (int X, int Y) target, bool formation = false)
        {
            int tribe;
            lock (HuntSteps.Engine()) tribe = RegressionTribe(actor.Id);
            bool issuedDuringClimb = false;
            using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.TribeId == tribe && args.IsNewOrder &&
                    (args.TileX, args.TileY) == target && ReadLadderClimb(actor.Id, actor.Global, out _, out _))
                    Volatile.Write(ref issuedDuringClimb, true);
            }))
            {
                if (formation)
                {
                    foreach (Wait wait in EditorFormationClick(target, 0, climbing: true)) yield return wait;
                    foreach (Wait wait in ExpectClimbingMarker(actor.Id, target,
                        () => ReadLadderClimb(actor.Id, actor.Global, out _, out _))) yield return wait;
                }
                else
                {
                    foreach (Wait wait in RegressionClick(target,
                        () => CursorMatchesTile(target) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0 && IsKeepMoveFeedback(ReadCursorFeedback()),
                        cursor => Runner.Require(IsKeepMoveFeedback(cursor) && ReadLadderClimb(actor.Id, actor.Global, out _, out _),
                            $"expected a live climber and a settled Move cursor, received {cursor}")))
                        yield return wait;
                }
            }
            Runner.Require(Volatile.Read(ref issuedDuringClimb),
                "fixture timing: the replacement Move was not dispatched during the climb");
        }

        private static unsafe int ReadUnitHeight(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null ? unit->r_HeightElevation : -1;

        // Save while a Maceman climbs. A larger group covers the waiting queue, and the optional replacement
        // covers a newly accepted Move that still awaits landing at the time of capture.
        private static IEnumerable<Wait> SettingsClimbSave(Step step)
        {
            Runner.Require(keptClimb == null, "an earlier climb save was not verified");
            GroupTarget target;
            (int X, int Y)? replacement = null;
            List<(int X, int Y)> pool;
            int count = step.Int(1, 1);
            // A full crest now sends the surplus to the foot permanently. The queue
            // fixture needs a through order, then a different landing target for one actor.
            bool queue = count > SlotlessLadderState.ParticipantLimit;
            lock (HuntSteps.Engine())
            {
                target = ResolveGroupTarget(queue ? "inside" : "crest");
                if (step.Arg(2, "") == "replacement")
                {
                    if (queue)
                    {
                        var ground = GroupInteriorTiles();
                        Runner.Require(ground.Count > 1, "the replacement needs a separate free tile behind the wall");
                        replacement = ground.Last();
                        Runner.Require(replacement.Value != target.Tile, "the two movement orders must differ");
                    }
                    else replacement = ResolveGroupTarget("inside").Tile;
                }
                pool = GroupStartPool(step.Arg(0, "dry"));
                VerifyGroupLadders();
            }
            var actors = SpawnGroupActors(Enumerable.Repeat((eChimps.CHIMP_TYPE_MACEMAN, true), count).ToList(), pool, false);
            GroupActor actor = null;
            bool kept = false;
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(member => member.Id).ToArray())) yield return wait;
                foreach (Wait wait in RegressionClick(target.Tile, target.Hover, _ => { })) yield return wait;
                int clickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("the Maceman is on the ladder", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < clickTick + 3000, "no Maceman started climbing");
                        actor = actors.FirstOrDefault(member => ReadLadderClimb(member.Id, member.Global, out _, out _));
                        return actor != null;
                    }
                });
                if (replacement is { } newTarget)
                {
                    Director.instance.SetEngineFrameRate(10);
                    foreach (Wait wait in SelectRegressionActors(new[] { actor.Id })) yield return wait;
                    foreach (Wait wait in IssueClimbingLadderMove(actor, newTarget)) yield return wait;
                }
                EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 1, 1);
                yield return new Until("the game is paused during the climb", () => GamePlayerManagerAPI.Instance.IsLocalPaused());
                var climb = new KeptClimb { Id = actor.Id, Global = actor.Global, Group = actors, Replacement = replacement };
                lock (HuntSteps.Engine())
                {
                    Runner.Require(ReadLadderClimb(actor.Id, actor.Global, out bool native, out uint ladder),
                        "test timing: the climb ended before the pause took effect");
                    climb.SlotlessModel = !native;
                    climb.Ladder = regressionLadderId;
                    climb.LadderGlobal = regressionLadderGlobalId;
                    climb.Position = PathfindingShiftOrders.Tile(actor.Id);
                    climb.Height = ReadUnitHeight(actor.Id);
                    climb.Target = ReadRegressionOrder(actor.Id, actor.Global).Target;
                    if (count > SlotlessLadderState.ParticipantLimit)
                    {
                        Runner.Require(!native && SlotlessLadderState.TryGet(climb.Ladder, climb.LadderGlobal, out var savedLadder) &&
                            savedLadder.Participants == SlotlessLadderState.ParticipantLimit &&
                            actors.All(member => SlotlessLadderState.TryGetApproachGlobal(member.Id, member.Global, out _)),
                            "the save fixture needs both reserved and waiting actors on the same ladder");
                    }
                }
                string path = PatrolSavePath();
                Runner.Require(!File.Exists(path), "the run's fixture save already exists");
                yield return new Until("game safe to save", () => Director.instance.SafeToSave());
                var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
                int centreX = -1, centreY = -1;
                GameMap.instance.getRotationCentre(ref centreX, ref centreY);
                Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                    "the game rejected the climb save");
                yield return new Until("climb save written", () => File.Exists(path) && new FileInfo(path).Length > 0);
                lock (HuntSteps.Engine())
                    Runner.Require(ReadLadderClimb(actor.Id, actor.Global, out _, out _), "the climb ended while the paused game saved");
                climbSavePath = path;
                keptClimb = climb;
                kept = true;
                AcceptLog.Info($"PATHFINDING_SETTINGS_CLIMB_SAVED path={path} actor={actor.Id}/{actor.Global} pos={climb.Position} height={climb.Height} " +
                    $"target={climb.Target} replacement={climb.Replacement} slotless={climb.SlotlessModel} ladder={climb.Ladder}/{climb.LadderGlobal}");
            }
            finally
            {
                if (!kept)
                    foreach (var member in actors) RemoveRegressionActor(member.Id, member.Global);
            }
        }

        private static IEnumerable<Wait> SettingsClimbReload(Step step)
        {
            Runner.Require(keptClimb != null && climbSavePath != null && File.Exists(climbSavePath), "no climb save of this run");
            long before = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { climbSavePath } })) yield return wait;
            Runner.Require(Interlocked.Read(ref UiAcceptancePlugin.StartedSession) != before, "the reload did not start a new mission session");
        }

        // The reloaded climber is the same identity, still bound to the same installed ladder, and completes its climb.
        private static IEnumerable<Wait> SettingsClimbVerify(Step step)
        {
            var climb = keptClimb ?? throw new StepFailure("no kept climb");
            var problems = new List<string>();
            try
            {
                lock (HuntSteps.Engine())
                {
                    Runner.Require(IsRegressionActorAlive(climb.Id, climb.Global), $"climber {climb.Id}/{climb.Global} missing after the reload: {DescribeRegressionActor(climb.Id)}");
                    Runner.Require(SlotlessLadderState.TryGet(climb.Ladder, climb.LadderGlobal, out var ladder, out bool accepting) && ladder.Installed && accepting,
                        "the fixture ladder is not installed and accepting after the reload: " + SlotlessLadderState.Describe(climb.Ladder, climb.LadderGlobal));
                    if (climb.Group.Count > SlotlessLadderState.ParticipantLimit)
                    {
                        int restored = climb.Group.Count(member =>
                            SlotlessLadderState.TryGetApproachGlobal(member.Id, member.Global, out _));
                        Runner.Require(restored == climb.Group.Count,
                            $"save/load restored {restored} of {climb.Group.Count} active or queued ladder routes");
                    }
                    if (ladder.Native == climb.SlotlessModel) problems.Add($"ladder model changed by the reload (slotless before={climb.SlotlessModel})");
                    AcceptLog.Info($"PATHFINDING_SETTINGS_CLIMB_RELOADED actor={DescribeRegressionActor(climb.Id)} ladder=[{ladder}] " +
                        $"climbing={ReadLadderClimb(climb.Id, climb.Global, out _, out _)} height={ReadUnitHeight(climb.Id)}");
                }
                int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                bool reached = false;
                yield return new Until("the reloaded climber completes its landing order", () =>
                {
                    lock (HuntSteps.Engine())
                        reached = !ReadLadderClimb(climb.Id, climb.Global, out _, out _) &&
                            (climb.Replacement is { } newTarget ?
                                ReadRegressionOrder(climb.Id, climb.Global).Position == newTarget && ReadGroupMarker(climb.Id, climb.Global) == newTarget :
                                IsOnWall(climb.Id));
                    return reached || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= start + 3000;
                });
                if (!reached) problems.Add($"the restored climber did not complete its landing order: {DescribeRegressionActor(climb.Id)}");
                if (climb.Group.Count > SlotlessLadderState.ParticipantLimit)
                {
                    int targetRegion = RegressionRegion(climb.Target);
                    start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    yield return new Until("the restored ladder queue drained to the saved destination component", () =>
                    {
                        lock (HuntSteps.Engine())
                            return climb.Group.All(member => IsRegressionActorAlive(member.Id, member.Global) &&
                                RegressionRegion(PathfindingShiftOrders.Tile(member.Id)) == targetRegion) ||
                                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= start + 3500;
                    });
                    lock (HuntSteps.Engine())
                        if (climb.Group.Any(member => !IsRegressionActorAlive(member.Id, member.Global) ||
                            RegressionRegion(PathfindingShiftOrders.Tile(member.Id)) != targetRegion))
                            problems.Add("one or more restored ladder orders did not reach the saved destination component");
                }
                Runner.Require(problems.Count == 0, string.Join("; ", problems));
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_SETTINGS_CLIMB_RESULT pass={problems.Count == 0} problems=[{string.Join("; ", problems)}] actor={DescribeRegressionActor(climb.Id)}");
                foreach (var member in climb.Group) RemoveRegressionActor(member.Id, member.Global);
                keptClimb = null;
            }
            foreach (Wait wait in RemoveGroupActors(climb.Group)) yield return wait;
        }

        // Deterministic destination near the own Keep: first free 3x3 ground in a fixed search order, same component.
        private static (int X, int Y) FindSimTarget((int X, int Y) from, int region)
        {
            for (int distance = 22; distance <= 34; distance++)
            foreach (var direction in new[] { (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1) })
            {
                var point = (X: from.X + direction.Item1 * distance, Y: from.Y + direction.Item2 * distance);
                if (GroupSquare(point, 1).All(p => GameTileManagerAPI.Instance.IsTileInsideMapBounds(p.X, p.Y) && IsFreeGround(p.X, p.Y) &&
                    !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region))
                    return point;
            }
            throw new StepFailure($"no free deterministic destination 22-34 tiles from {from}");
        }

        private static unsafe SimSample ReadSimSample(int id, uint global, int offset)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global)
                return new SimSample { Offset = offset, Position = (-1, -1) };
            return new SimSample
            {
                Offset = offset,
                Position = (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY),
                Target = (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2),
                Marker = (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY),
                Order = unit->r_AI_LastIssuedTribeCommand,
                PlanIndex = unit->r_CurrentPathPlanIndex,
                PlanLength = unit->r_PathPlanLength
            };
        }

        // args: <label> [compare-label]. SYS-01: the personal EnableVanillaPerformanceOptimizations switch must produce the
        // same simulation. A fixed mixed group next to the own Keep receives the same click; member states are sampled
        // on the simulation thread every tick after the accepted tribe order until all arrived. With a compare label the
        // run must equal that earlier match (same map, start positions and fixture; set by the scenario).
        // Run 026: the two matches are not tick-identical worlds. The click lands at a wall-clock-dependent mission tick
        // (spawn, selection and hover take frames, ~4 ticks each at speed 250) and every match draws a new SE seed, so a
        // unit's walk phase on the same route may differ by a tick (one Maceman showed plan 12/23 vs 11/23 on the same tile
        // at +150, with identical targets, routes and arrival). The setting only replaces 11B520's admission member check
        // at the order, so the hard comparison covers what an order decides: per member target, marker, command, route
        // length and the walk until first arrival at the dispatched target. Later native unstacking can choose
        // different tiles in these independently timed worlds. At equal mission ticks it remains part of the full
        // comparison. Even at equal displayed mission ticks, the OnTick
        // sampler can begin one tick earlier in one match: the on/on control demonstrated the same shift for every
        // member. At equal mission ticks compare every state in the overlap with at most one common tick of alignment.
        private static IEnumerable<Wait> SettingsSimSnapshot(Step step)
        {
            string label = step.Arg(0), compare = step.Arg(1, "");
            Runner.Require(compare.Length == 0 || simRuns.ContainsKey(compare), $"no earlier simulation snapshot {compare}");
            PrepareRegressionWallReference();
            var composition = new List<(eChimps Type, bool Capable)>();
            composition.AddRange(Enumerable.Repeat((eChimps.CHIMP_TYPE_MACEMAN, true), 4));
            composition.AddRange(Enumerable.Repeat((eChimps.CHIMP_TYPE_ARCHER, true), 2));
            composition.Add((eChimps.CHIMP_TYPE_KNIGHT, true));
            List<(int X, int Y)> pool;
            (int X, int Y) target;
            lock (HuntSteps.Engine())
            {
                pool = GroupStartPool("keep");
                target = FindSimTarget(pool[0], RegressionRegion(pool[0]));
            }
            var actors = SpawnGroupActors(composition, pool, false);
            var run = new SimRun { Label = label, Samples = actors.Select(_ => new List<SimSample>()).ToArray(),
                Dispatched = new SimSample[actors.Count], Arrivals = new SimSample[actors.Count],
                Types = actors.Select(actor => actor.Type).ToList() };
            run.World = $"owner={owner} starts=[{string.Join(" ", actors.Select(actor => actor.Start))}] target={target}";
            run.SpawnMissionTick = GameTimeManagerAPI.Instance.GetFrameProvider().CurrentGameTick;
            int orderTick = -1, tribe = 0, sampled = 0;
            // Sim thread only: one sample per member and tick; sets sampled=1 once all arrived after the minimum, or at the cap.
            Action<int> sample = _ =>
            {
                int start = Volatile.Read(ref orderTick);
                if (start < 0 || Volatile.Read(ref sampled) != 0) return;
                int offset = Volatile.Read(ref UiAcceptancePlugin.Ticks) - start;
                if (offset <= 0) return;
                bool arrived = true;
                for (int i = 0; i < actors.Count; i++)
                {
                    SimSample next = ReadSimSample(actors[i].Id, actors[i].Global, offset);
                    run.Samples[i].Add(next);
                    if (run.Arrivals[i] == null && next.Arrived && next.Target == run.Dispatched[i].Target &&
                        next.Marker == run.Dispatched[i].Marker && next.Order == run.Dispatched[i].Order)
                        run.Arrivals[i] = next;
                    arrived &= run.Arrivals[i] != null;
                }
                if ((arrived && offset >= SimMinimumTicks) || offset >= SimMaximumTicks) Volatile.Write(ref sampled, 1);
            };
            var problems = new List<string>();
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                tribe = RegressionTribe(actors[0].Id);
                GameTimeManagerAPI.Instance.OnTick += sample;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.IsNewOrder && args.ReturnValue == 1 && Volatile.Read(ref orderTick) < 0)
                    {
                        run.OrderMissionTick = GameTimeManagerAPI.Instance.GetFrameProvider().CurrentGameTick;
                        for (int i = 0; i < actors.Count; i++)
                            run.Dispatched[i] = ReadSimSample(actors[i].Id, actors[i].Global, 0);
                        Volatile.Write(ref orderTick, Volatile.Read(ref UiAcceptancePlugin.Ticks));
                    }
                }))
                {
                    foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                        GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0, _ => { })) yield return wait;
                    int clickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    yield return new Until("all simulation samples were taken", () =>
                    {
                        Runner.Require(Volatile.Read(ref orderTick) >= 0 || Volatile.Read(ref UiAcceptancePlugin.Ticks) < clickTick + 60,
                            "the click posted no tribe move order");
                        return Volatile.Read(ref sampled) != 0;
                    });
                }
                GameTimeManagerAPI.Instance.OnTick -= sample;
                simRuns[label] = run;
                AcceptLog.Info($"PATHFINDING_SETTINGS_SIM_TIMING label={label} spawnMissionTick={run.SpawnMissionTick} orderMissionTick={run.OrderMissionTick} " +
                    $"sampledTicks={run.Samples[0].Count}");
                for (int i = 0; i < actors.Count; i++)
                {
                    var samples = run.Samples[i];
                    var arrival = run.Arrivals[i];
                    AcceptLog.Info($"PATHFINDING_SETTINGS_SIM label={label} member={i} {actors[i].Type} arrivedAt={arrival?.Offset ?? -1} " +
                        $"samples=[{string.Join("; ", samples.Where(s => SimSampleOffsets.Contains(s.Offset)).Concat(new[] { samples[samples.Count - 1] }))}] route=[{run.Route(i)}]");
                    if (arrival == null)
                        problems.Add($"member {i} {run.Types[i]} did not arrive at the dispatched target within {SimMaximumTicks} ticks: [{samples[samples.Count - 1]}]");
                }
                if (compare.Length > 0)
                {
                    var other = simRuns[compare];
                    Runner.Require(other.World == run.World && other.Types.SequenceEqual(run.Types),
                        $"test world differs between {compare} and {label}: [{other.World}] vs [{run.World}]");
                    bool aligned = other.SpawnMissionTick == run.SpawnMissionTick && other.OrderMissionTick == run.OrderMissionTick;
                    int? shift = null;
                    if (aligned)
                    {
                        foreach (int candidate in new[] { 0, -1, 1 })
                        {
                            if (!run.TrajectoryMatches(other, candidate)) continue;
                            shift = candidate;
                            break;
                        }
                    }
                    AcceptLog.Info($"PATHFINDING_SETTINGS_SIM_ALIGNMENT label={label} compare={compare} aligned={aligned} shift={shift}");
                    for (int i = 0; i < actors.Count; i++)
                    {
                        if (run.Dispatched[i].Outcome != other.Dispatched[i].Outcome)
                            problems.Add($"member {i} {run.Types[i]} dispatch {compare}=[{other.Dispatched[i]}] {label}=[{run.Dispatched[i]}]");
                        SimSample mine = run.Arrivals[i], theirs = other.Arrivals[i];
                        if (mine == null || theirs == null || mine.Outcome != theirs.Outcome || mine.Position != theirs.Position)
                            problems.Add($"member {i} {run.Types[i]} arrival {compare}=[{theirs}] {label}=[{mine}]");
                        if (other.Route(i) != run.Route(i))
                            problems.Add($"member {i} {run.Types[i]} route {compare}=[{other.Route(i)}] {label}=[{run.Route(i)}]");
                        if (shift.HasValue) continue;
                        int common = Math.Min(other.Samples[i].Count, run.Samples[i].Count), first = 0;
                        while (first < common && other.Samples[i][first].SameState(run.Samples[i][first])) first++;
                        if (first == common && other.Samples[i].Count == run.Samples[i].Count) continue;
                        string divergence = first < common
                            ? $"{compare}=[{other.Samples[i][first]}] {label}=[{run.Samples[i][first]}]"
                            : $"sampled ticks {other.Samples[i].Count} vs {run.Samples[i].Count}";
                        AcceptLog.Info($"PATHFINDING_SETTINGS_SIM_DIVERGENCE label={label} compare={compare} member={i} {run.Types[i]} comparable={aligned} " +
                            $"first={divergence} missionTicks spawn={other.SpawnMissionTick}/{run.SpawnMissionTick} order={other.OrderMissionTick}/{run.OrderMissionTick}");
                        if (aligned) problems.Add($"member {i} {run.Types[i]} trajectory from {divergence}");
                    }
                }
                Runner.Require(problems.Count == 0, "simulation differs: " + string.Join("; ", problems.Take(6)));
            }
            finally
            {
                GameTimeManagerAPI.Instance.OnTick -= sample;
                AcceptLog.Info($"PATHFINDING_SETTINGS_SIM_RESULT label={label} compare={compare} world=[{run.World}] pass={problems.Count == 0} differences={problems.Count}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
        }
    }
}
