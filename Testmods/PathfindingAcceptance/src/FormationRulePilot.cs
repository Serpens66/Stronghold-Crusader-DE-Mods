using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static bool RulePilot => Runner.Active.Series == "MP-rule-pilot" || ObstaclePilot;
        private sealed class PilotOrder
        {
            internal int Tribe, X, Y, Kind, Direction, Width, Depth, Density, Placement;
        }
        private static readonly Dictionary<int,int> previewTiles = new Dictionary<int,int>();
        private static Array RosterForPilot(int tribe) =>
            (Array)AccessTools.Method(largeRuntime.GetType(), "CaptureOrderedGroupUnits").Invoke(largeRuntime, new object[] { tribe });

        private static PilotOrder RulesFor(LargeGroup group, int round)
        {
            var identity = ((int Player, uint GlobalId))AccessTools.Method(largeRuntime.GetType(), "ReadFormationTribe")
                .Invoke(null, new object[] { group.Tribe });
            Runner.Require(identity.Player == group.Owner && identity.GlobalId != 0, "pilot group changed");
            return new PilotOrder { Tribe = group.Tribe,
                X = group.Rows[0].x + (round == 1 ? 4 : 11), Y = group.Rows[0].y + 7,
                Kind = (byte)(group.Owner == 1 ? 1 : 4), Direction = (byte)(group.Owner * 2),
                Width = (byte)(group.Owner == 1 ? 2 : 1), Depth = 1, Density = 1, Placement = 1 };
        }

        private static void PreviewRules(PilotOrder p)
        {
            var rt = largeRuntime.GetType();
            Type TypeOf(string name) => rt.Assembly.GetType("Pathfinding.UnitCommands." + name, true);
            var units = RosterForPilot(p.Tribe);
            object kind = Enum.ToObject(TypeOf("FormationKind"), p.Kind);
            object aspect = AccessTools.Method(TypeOf("FormationAspectRatio"), "Create").Invoke(null, new object[] { (int)p.Width, (int)p.Depth });
            object rows = AccessTools.Method(TypeOf("FormationModel"), "ResolveGeometryRows").Invoke(null, new[] { kind, units.Length, aspect });
            object[] args = { null, p.Tribe, p.X, p.Y, kind, p.Density, p.Direction, rows,
                Enum.ToObject(TypeOf("RangedPlacementMode"), p.Placement), units, true, null };
            var slots = (Array)AccessTools.Method(rt, "PlanFormation").Invoke(largeRuntime, args);
            Runner.Require(units.Length == 16 && slots.Length == units.Length, "preview incomplete");
            for (int i = 0; i < slots.Length; i++)
                previewTiles[(int)Member(units.GetValue(i), "UnitId")] = (int)Member(slots.GetValue(i), "TileId");
        }

        private static bool AnchorPilot => Runner.Active.Series == "MP-rule-anchor";
        private static bool ObstaclePilot => AnchorPilot || Runner.Active.Series == "MP-rule-obstacle";

        // Fixed coop fixture, reference tiles from the unobstructed run. Neither peer
        // selects the obstacle from its local preview. Both verify map and occupancy.
        private static int ObstacleTile(int owner) => owner == 1 ? 57130 : AnchorPilot ? 69673 : 71801;

        private static void BlockPilotTile(LargeGroup group, bool owner)
        {
            int tile = ObstacleTile(group.Owner);
            var api = GameTileManagerAPI.Instance;
            var point = api.GetTileVectorFromId(tile);
            var p = RulesFor(group, 1);
            Runner.Require(Math.Abs(point.X - p.X) <= 5 && Math.Abs(point.Y - p.Y) <= 5 &&
                (point.X != p.X || point.Y != p.Y) && IsFreeGround(point.X, point.Y), "pilot building position invalid");
            Runner.Require(api.GetTileId(point.X, point.Y) == tile, "unexpected map layout");
            GameBuildingManagerAPI.Instance.CreatePrefab(group.Owner, point.X, point.Y, eMappers.MAPPER_HOVEL,
                BuildingScales.GetScale(eMappers.MAPPER_HOVEL), WorldActions.AutomaticSpriteVariation, true, true);
            AcceptLog.Info($"RULE_BUILDING owner={group.Owner} tile={tile} previewed={owner && previewTiles.ContainsValue(tile)}");
            if (owner) Runner.Require(previewTiles.ContainsValue(tile), "building missed preview");
        }

        private static void RulePilotTick(int tick)
        {
            if (tick != 110 && tick != 165 && tick != 200 && tick != 260) return;
            int local = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            int round = tick < 200 ? 1 : 2;
            foreach (var group in largeGroups)
            {
                if (tick == 165 || tick == 260) { CheckRules(group, round, local); continue; }
                if (local == group.Owner)
                {
                    var p = RulesFor(group, round);
                    PreviewRules(p);
                    SendFormation(group,p.X,p.Y,p.Kind,p.Width,p.Depth,p.Placement);
                }
                if (ObstaclePilot && round == 1) BlockPilotTile(group, local == group.Owner);
                if (round == 2)
                {
                    foreach (int i in new[] { 2, 6 }) DeleteWallActor(group.Rows[i].id, group.Rows[i].global);
                    Runner.Require(GameTribeManagerAPI.Instance.AssignUnit(group.Tribe, group.Rows[16].id), "join failed");
                }
            }
            if (tick == 260) largeChecked = true;
        }

        private static void CheckRules(LargeGroup group, int round, int local)
        {
            CheckHistory(group,round);
            var p = RulesFor(group, round);
            if (ObstaclePilot)
            {
                var api = GameTileManagerAPI.Instance;
                Runner.Require(api.GetTileBuildingId(ObstacleTile(group.Owner))>0,"missing obstacle");
                bool blocked = AnchorPilot && group.Owner==2 && round==1;
                Runner.Require((api.GetTileBuildingId(api.GetTileId(p.X,p.Y))>0)==blocked,"unexpected anchor occupancy");
            }
            var tiles = new HashSet<int>();
            var plan = new List<string>();
            for (int i = 0; i < (round == 1 ? 16 : 17); i++)
            {
                var r = group.Rows[i];
                if (round == 2 && (i == 2 || i == 6)) { Runner.Require(WallUnitGlobalId(r.id) != r.global, "victim alive"); continue; }
                var o = ReadRegressionOrder(r.id, r.global);
                var target = o.Target;
                int tile = GameTileManagerAPI.Instance.GetTileId(target.Item1, target.Item2);
                plan.Add($"{r.id}/{r.global}={tile}");
                Runner.Require(Math.Abs(target.Item1-p.X) <= 6 && Math.Abs(target.Item2-p.Y) <= 6 && tiles.Add(tile),
                    $"unexpected target {r.id} {o} anchor={p.X},{p.Y}");
                if (ObstaclePilot) Runner.Require(tile != ObstacleTile(group.Owner) && GameTileManagerAPI.Instance.GetTileBuildingId(tile) == 0, "building slot used");
                if (!ObstaclePilot && round == 1 && group.Owner == local)
                    Runner.Require(previewTiles[r.id] == tile, $"preview mismatch {r.id} expected={previewTiles[r.id]} actual={tile}");
            }
            AcceptLog.Info($"RULE_PLAN owner={group.Owner} round={round} count={tiles.Count} {string.Join(" ",plan)}");
        }
    }
}
