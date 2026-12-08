using BepInEx.Logging;
using APIShared;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Pathfinding.UnitCommands;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;

namespace Pathfinding.Engine
{
    // Moved from Pathfinding UnitCommandPathRuntime.TargetResolution.cs: friendly-moat code runs only with Pathfinding.
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        internal bool TryProbeBuildingApproachCursorRoute(
            AttackCursorPairScope scope,
            bool canDig,
            RouteSurfaceClass surface,
            ref BuildingApproachCandidate[] approaches,
            out RouteProbeSummary summary)
        {
            summary = default;
            if (scope == null || scope.BuildingId <= 0 ||
                !APIShared.BuildingAccess.TryGetById(
                    scope.BuildingId, out GameBuilding* building, out _) || building == null ||
                building->r_AliveState != AliveState.IsAlive ||
                building->r_GlobalId != scope.BuildingGlobalId ||
                building->r_PlayerIdOwner != scope.BuildingOwnerId ||
                building->r_BuildingType != scope.BuildingType ||
                IsWallStairOrRampStructure(building->r_BuildingType))
            {
                return false;
            }

            RouteProbeSummary observed = new RouteProbeSummary(scope.PlayerId);
            long run = SimulationRunScope.Current;
            bool useBuildingSearch = surface == RouteSurfaceClass.Any && run != 0 &&
                buildingPreviewLeftState != null && buildingPreviewRightUp != null;
            if (useBuildingSearch) buildingPreviewCandidates.Clear();
            var tiles = GameTileManagerAPI.Instance;
            if (tiles.GetTileManager() == IntPtr.Zero || !GamePlayerManagerAPI.Instance.IsPlayerIdValid(scope.PlayerId))
                return false;

            approaches ??= runtime.CaptureManualBuildingAttackApproaches(scope.BuildingId, building);
            bool ordinary = surface == RouteSurfaceClass.Any && !APIShared.Pathfinding.RouteTileRules.HasRules;
            foreach (BuildingApproachCandidate approach in approaches)
            {
                int tileId = approach.ApproachTileId;
                bool alreadyThere = scope.StartTileId == tileId;
                if (!alreadyThere && !runtime.IsAllowedBuildingAttackApproach(scope.PlayerId, surface, tileId)) continue;
                if (alreadyThere || ordinary && IsSamePositiveGroundRegion(scope.StartTileId, tileId))
                {
                    summary = new RouteProbeSummary(scope.PlayerId) {
                        StartRegion = runtime.pathRegionGrid[scope.StartTileId], TargetRegion = runtime.pathRegionGrid[tileId],
                        RouteFound = true, ReachedWithoutMoat = true, AttackProbeEvaluated = true
                    };
                    return true;
                }
                if (useBuildingSearch)
                {
                    var target = tiles.GetTileVectorFromId(tileId);
                    buildingPreviewCandidates.Add(target.Y * MapWidth + target.X);
                    continue;
                }
                if (!TryProbeFastCursorRoute(scope.PlayerId, scope.StartTileId, tileId, surface,
                    out RouteProbeSummary candidate, allowWetWitness: canDig)) continue;
                if (candidate.ReachedWithoutMoat || canDig && candidate.ReachedWithMoat)
                {
                    summary = candidate;
                    return true;
                }
                observed.MergeObservations(candidate);
            }

            if (useBuildingSearch && buildingPreviewCandidates.Count > 0)
            {
                summary = ProbeBuildingPreview(scope, run, canDig);
                return summary.ReachedWithoutMoat || canDig && summary.ReachedWithMoat;
            }

            summary = observed;
            return false;
        }
    }
}
