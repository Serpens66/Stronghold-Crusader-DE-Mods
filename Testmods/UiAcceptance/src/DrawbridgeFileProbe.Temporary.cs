using System.Linq;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static void RegisterBridgeFileProbe() =>
            Runner.Register("PathfindingTestMap.ProbeBridge", ProbeBridgeFile);

        private static unsafe bool IsMapBridgeKnight(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
            unit != null && UnitAccess.IsReallyAlive(unit) && unit->r_UnitChimp == eChimps.CHIMP_TYPE_KNIGHT &&
            unit->r_ControllableForPlayerId == 1 && unit->r_CurrentTilePositionX is >= 450 and <= 459 &&
            unit->r_CurrentTilePositionY is >= 389 and <= 398;

        private static unsafe ((int X, int Y) Position, (int X, int Y) Target) ReadBridgeKnightTiles(int id)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit != null && UnitAccess.IsReallyAlive(unit), "original bridge knight missing");
                return ((unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY),
                    (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2));
            }
        }

        private static IEnumerable<Wait> ProbeBridgeFile(Step step)
        {
            RequireLocalEditor();
            RequireCursorLayout();
            owner = HuntSteps.Local();
            Runner.Require(owner == 1, "the editor must be controlling Player 1");
            int[] knights = UnitAccess.GetAllReallyAliveUnits().Where(IsMapBridgeKnight).ToArray();
            Runner.Require(knights.Length == 3, "the map must contain its three original Player 1 knights at the eastern shore");
            foreach (Wait wait in SelectRegressionActors(knights)) yield return wait;
            int tribe = RegressionTribe(knights[0]);
            Runner.Require(tribe > 0 && knights.All(id => RegressionTribe(id) == tribe), "all knights must be in the selected tribe");
            var target = (X: step.Int(0), Y: step.Int(1));
            lock (HuntSteps.Engine())
                LogGroupSurvey(new[] { $"target:{target.X},{target.Y}", "west-end:448,405", "east-end:454,405",
                    "isolated-west-north:445,401", "isolated-west-middle:447,401", "isolated-west-corner:443,402", "dry-knight:453,393" });
            AcceptLog.Info("BRIDGE_FILE_PROBE before target=" + target + " " + string.Join(" | ", knights.Select(DescribeRegressionActor)));
            foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target),
                cursor => AcceptLog.Info("BRIDGE_FILE_PROBE cursor target=" + target + " " + cursor))) yield return wait;
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("sample HUD result", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 25);
            AcceptLog.Info("BRIDGE_FILE_PROBE hud target=" + target + " " + string.Join(" | ", knights.Select(DescribeRegressionActor)));
            if (step.Arg(2, "") == "arrival")
            {
                var assigned = knights.Select(ReadBridgeKnightTiles).ToArray();
                Runner.Require(assigned.All(unit => unit.Target != unit.Position) &&
                    assigned.Any(unit => unit.Target == target), "the HUD click did not assign the expected bridge route");
                yield return new Until("all knights on the assigned tiles", () => knights.Select((id, i) =>
                    ReadBridgeKnightTiles(id).Position == assigned[i].Target).All(arrived => arrived));
                AcceptLog.Info("BRIDGE_FILE_PROBE arrived target=" + target + " " + string.Join(" | ", knights.Select(DescribeRegressionActor)));
                yield break;
            }
            if (step.Arg(2, "") != "force") yield break;
            ProbeSteps.IssuePlayerMove(tribe, target.X, target.Y, (int)TribeMoveType.DefaultInSync);
            tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("sample native PlayerMove result", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 150);
            AcceptLog.Info("BRIDGE_FILE_PROBE forced target=" + target + " " + string.Join(" | ", knights.Select(DescribeRegressionActor)));
        }
    }
}
