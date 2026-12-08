using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace UiAcceptance
{
    internal static partial class PairedResyncSteps
    {
        private static int WallReplayTick() =>
            SimulationClock.TryGetCurrentTick(UiAcceptancePlugin.Missions.Current, out int tick) ? tick : -1;

        private static IEnumerable<Wait> ReplayExistingDefences(Step step)
        {
            RequireRole(host: false);
            int player = UiAcceptancePlugin.Missions.Current.LocalPlayerId ?? 0;
            var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(player);
            Runner.Require(player == 2 && keep.X == 437 && keep.Y == 493, "replay requires the observed client Keep in save 6.0");
            object network = ConstructionFeature("AreaDemolition.AreaDemolitionFeature", "network");
            object runtime = ConstructionFeature("AreaDemolition.AreaDemolitionFeature", "runtime");
            object native = ReadConstruction(runtime, "native");
            Runner.Require(native != null && (bool)ReadConstruction(runtime, "LocalEnabled"), "production demolition unavailable");

            int startTick = step.Int(0);
            string mode = step.Arg(1);
            var targets = step.Args.Skip(2).Select(spec =>
            {
                var fields = spec.Split(',');
                Runner.Require(fields.Length == 3 || fields.Length == 4, "expected target kind, x, y and optional slot");
                return (Kind: fields[0], X: int.Parse(fields[1], CultureInfo.InvariantCulture),
                    Y: int.Parse(fields[2], CultureInfo.InvariantCulture),
                    Slot: fields.Length == 4 ? int.Parse(fields[3], CultureInfo.InvariantCulture) : 0);
            }).ToArray();
            Runner.Require(targets.Length != 0 && (mode == "area" || mode == "single" && targets.Length == 1),
                "expected an area batch or one single demolition");
            yield return new Until("recorded demolition window", () => WallReplayTick() >= startTick);

            if (mode == "single")
            {
                var point = targets[0];
                var target = InvokeConstruction(native, "AtTile", point.X, point.Y, player);
                Runner.Require(target != null && (int)ReadConstruction(target, "Owner") == player &&
                    ReadConstruction(target, "Kind").ToString() == point.Kind,
                    $"expected existing client {point.Kind} at {point.X},{point.Y}");
                Runner.Require((bool)InvokeConstruction(native, "VanillaSingle", point.X, point.Y, player, 0, 0, 0, false,
                    (Action)(() => EngineInterface.DeleteBuilding(point.X, point.Y, player, true, 1))),
                    $"single demolition unavailable at {point.X},{point.Y}");
            }
            else
            {
                yield return new Until("both peers proved area demolition readiness", () =>
                    (string)ReadConstruction(network, "Status") is "Ready." or "Demolition completed.");
                Type group = ConstructionType("AreaDemolition.TargetGroup");
                ushort filters = 0;
                foreach (string name in new[] { "Buildings", "Fortifications", "Walls", "DugMoats", "Decorations" })
                    filters |= (ushort)(1 << Convert.ToInt32(Enum.Parse(group, name), CultureInfo.InvariantCulture));
                var selection = NewConstruction(ConstructionType("AreaDemolition.SelectionSpec"), filters, false, null);
                var preview = InvokeConstruction(native, "BeginPreviewPreparation", player, selection);
                object[] capture = { preview, 0L, false, null };
                yield return new Until("production demolition snapshot", () =>
                {
                    capture[1] = PreviewDeadline();
                    return (bool)InvokeConstruction(native, "TryStepPreviewPreparation", capture) && (bool)capture[2];
                });
                var available = ((IEnumerable)ReadConstruction(capture[3], "Roots")).Cast<object>().ToLookup(target =>
                    (Kind: ReadConstruction(target, "Kind").ToString(), X: (int)ReadConstruction(target, "X"), Y: (int)ReadConstruction(target, "Y")));
                var roots = Array.CreateInstance(ConstructionType("AreaDemolition.DemolitionTarget"), targets.Length);
                for (int i = 0; i < targets.Length; i++)
                {
                    var point = targets[i];
                    var root = available[(point.Kind, point.X, point.Y)]
                        .SingleOrDefault(target => point.Slot == 0 || (int)ReadConstruction(target, "Slot") == point.Slot);
                    Runner.Require(root != null && (int)ReadConstruction(root, "Owner") == player,
                        $"expected existing client {point.Kind} at {point.X},{point.Y}");
                    roots.SetValue(root, i);
                }
                var quote = InvokeConstruction(native, "BeginQuote", capture[3], roots, player, selection);
                object[] approved = { quote, targets.Length, 0L, false, null };
                yield return new Until("production approval for recorded targets", () =>
                {
                    approved[2] = PreviewDeadline();
                    return (bool)InvokeConstruction(native, "TryStepQuote", approved) && (bool)approved[3];
                });
                var freeze = ConstructionType("AreaDemolition.DemolitionPolicy").GetMethod("FreezeComponents", ConstructionStatic);
                var frozen = (Array)freeze.Invoke(null, new[] { ReadConstruction(quote, "CompletedRoots") });
                Runner.Require(frozen.Length == targets.Length, "native approval changed the recorded target count");
                InvokeConstruction(network, "Submit", player, frozen);
                yield return new Until("both peers acknowledged the same area demolition result", () =>
                {
                    string status = (string)ReadConstruction(network, "Status");
                    if (status == "Demolition completed.") return true;
                    Runner.Require(status.Contains("Waiting") || status.Contains("Submitted"), status);
                    return false;
                });
            }
            AcceptLog.Info($"WALL_REPRO_REPLAY step={step.Id} kind={mode} targets={targets.Length} tick={WallReplayTick()}");
        }

        private static IEnumerable<Wait> ReplayWallBuild(Step step)
        {
            RequireRole(host: false);
            int player = UiAcceptancePlugin.Missions.Current.LocalPlayerId ?? 0;
            var players = GamePlayerManagerAPI.Instance;
            var keep = players.GetPlayerKeepPosition(player);
            Runner.Require(player == 2 && keep.X == 437 && keep.Y == 493, "replay requires the observed client Keep in save 6.0");
            var route = new[] { (X: step.Int(1), Y: step.Int(2)), (X: step.Int(3), Y: step.Int(4)) };
            yield return new Until("recorded wall construction window", () => WallReplayTick() >= step.Int(0));
            lock (Gate())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(route.All(p => tiles.IsTileInsideMapBounds(p.X, p.Y)), "recorded line outside loaded map");
                BuildWallReproLine(player, route);
            }
            AcceptLog.Info($"WALL_REPRO_REPLAY step={step.Id} kind=build tick={WallReplayTick()}");
        }

        private static IEnumerable<Wait> ObserveWallReplay(Step step)
        {
            RequireRole(host: false);
            int end = step.Int(0);
            yield return new Until("past the original delayed resync window", () =>
                WallReplayTick() >= end || AcceptLog.Count(wallReproOrigin, WallReproRepair) != 0);
            AcceptLog.Info($"WALL_REPRO_DONE tick={WallReplayTick()} repairs={AcceptLog.Count(wallReproOrigin, WallReproRepair)}");
        }
    }
}
