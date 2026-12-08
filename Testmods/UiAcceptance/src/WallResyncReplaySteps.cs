using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
            yield return new Until("recorded demolition window", () => WallReplayTick() >= startTick);

            int count;
            if (mode == "single")
            {
                int x = step.Int(2), y = step.Int(3);
                var target = InvokeConstruction(native, "AtTile", x, y, player);
                Runner.Require(target != null && (int)ReadConstruction(target, "Owner") == player &&
                    ReadConstruction(target, "Kind").ToString() == "Wall", $"expected existing client wall at {x},{y}");
                Runner.Require((bool)InvokeConstruction(native, "VanillaSingle", x, y, player, 0, 0, 0, false,
                    (Action)(() => EngineInterface.DeleteBuilding(x, y, player, true, 1))),
                    $"single demolition unavailable at {x},{y}");
                count = 1;
            }
            else
            {
                Runner.Require(mode == "area", "unsupported replay operation");
                yield return new Until("both peers proved area demolition readiness", () =>
                    (string)ReadConstruction(network, "Status") is "Ready." or "Demolition completed.");
                // Replay the original frozen selection through the real sender and both live receivers.
                // A fresh screen selection would change dependency membership in mixed wall/tower batches.
                MethodInfo unpack = ConstructionType("AreaDemolition.ProtocolPolicy").GetMethod("UnpackTargets", ConstructionStatic);
                var frozen = (Array)unpack.Invoke(null, new object[] { Convert.FromBase64String(step.Arg(2)) });
                count = step.Int(3);
                Runner.Require(frozen.Length == count, "recorded batch count changed");
                foreach (var target in frozen)
                    Runner.Require((int)ReadConstruction(target, "Owner") == player, "recorded target has another owner");
                InvokeConstruction(network, "Submit", player, frozen);
                yield return new Until("both peers acknowledged the same area demolition result", () =>
                {
                    string status = (string)ReadConstruction(network, "Status");
                    if (status == "Demolition completed.") return true;
                    Runner.Require(status.Contains("Waiting") || status.Contains("Submitted"), status);
                    return false;
                });
            }
            AcceptLog.Info($"WALL_REPRO_REPLAY step={step.Id} kind={mode} targets={count} tick={WallReplayTick()}");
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
