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
    // Moved from Pathfinding UnitCommandPathRuntime.Selection.cs: friendly-moat code runs only with Pathfinding.
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        internal override bool TryQualifySelectedGroupCursorRouteTraversal(
            AttackCursorPairScope template, int[] ids, string token,
            ref AttackCursorPairScope boundScope, out CursorGroupRouteSummary group)
        {
            group = default; group.SelectionSignature = token;
            EnsureCursorTopology(template.PlayerId, false);
            cursorSources.Clear();
            bool directMove = template.FallbackKind == CursorPairFallbackKind.DirectTile;
            bool buildingAttack = template.FallbackKind == CursorPairFallbackKind.BuildingApproach;
            Span<byte> moveSurfaceByType = stackalloc byte[(int)eChimps.CHIMP_NUM_TYPES];
            moveSurfaceByType.Clear();
            foreach (int id in ids)
            {
                if (!TryGetLivingControlledCursorUnit(id, template.PlayerId, out GameUnit* unit)) continue;
                group.SelectedUnits++;
                // Ranged attacks keep their native range rule. Only command-9
                // melee members can witness a new approach through the moat.
                if (buildingAttack && !IsManualBuildingMelee(unit)) continue;
                bool canDig = runtime.CanDigMoat(unit);
                if (canDig) group.DiggerUnits++;
                int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                RouteSurfaceClass surface = RouteSurfaceClass.Any;
                if (directMove || buildingAttack)
                {
                    if (directMove && !CanWitnessGroundMove(unit)) continue;
                    GetNativeMovementStart(unit, out x, out y);
                    int type = (int)unit->r_UnitChimp;
                    if ((uint)type >= moveSurfaceByType.Length) continue;
                    if (APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp) != unit->r_UnitChimp)
                        surface = runtime.ResolveMovementSurface(unit);
                    else
                    {
                        if (moveSurfaceByType[type] == 0)
                            moveSurfaceByType[type] = (byte)((int)runtime.ResolveMovementSurface(unit) + 1);
                        surface = (RouteSurfaceClass)(moveSurfaceByType[type] - 1);
                    }
                }
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int tile = GameTileManagerAPI.Instance.GetTileId(x, y);
                // Only unrestricted terrain members can share a component proof. Surface
                // filters can disconnect two starts within the same native component.
                int node = surface == RouteSurfaceClass.Any ? runtime.CursorNode(template.PlayerId, tile) : tile;
                if (node < 0) continue;
                var key = (node, canDig, surface);
                if (cursorSources.TryGetValue(key, out var previous))
                    cursorSources[key] = (previous.Unit, previous.Count + 1);
                else
                    cursorSources.Add(key, (new SelectedCursorUnitSnapshot(id, x, y, tile, canDig), 1));
            }
            AttackCursorPairScope probe = null;
            BuildingApproachCandidate[] buildingApproaches = null;
            bool prioritizeDigger = buildingAttack && group.DiggerUnits != 0 && group.DiggerUnits != group.SelectedUnits;
            int passes = prioritizeDigger ? 2 : 1;
            for (int pass = 0; pass < passes && (!buildingAttack || boundScope == null); pass++)
            {
                foreach (var entry in cursorSources)
                {
                    var member = entry.Value.Unit;
                    if (prioritizeDigger && member.CanDig != (pass == 0)) continue;
                    if (probe == null) probe = CreateCursorScopeForSnapshot(template, member);
                    else probe.SetSource(member);
                    RouteProbeSummary summary = default;
                    bool reached = buildingAttack
                        ? TryProbeBuildingApproachCursorRoute(probe, member.CanDig, entry.Key.Surface, ref buildingApproaches, out summary)
                        : entry.Key.Surface == RouteSurfaceClass.Any
                        ? TryQualifyCursorScope(probe, member.CanDig, out summary)
                        : runtime.IsMovementSurfaceAllowed(entry.Key.Surface, probe.TargetTileId) &&
                          (uint)probe.TargetX < MapWidth && (uint)probe.TargetY < MapWidth &&
                          runtime.movementTargetAvailability[probe.TargetY * MapWidth + probe.TargetX] != 0 &&
                          (runtime.tileFlags[probe.TargetTileId] & MovementBlockedLowTileFlagMask) == 0 &&
                          TryProbeFastCursorRoute(probe.PlayerId, probe.StartTileId, probe.TargetTileId, entry.Key.Surface, out summary,
                              allowWetWitness: directMove && member.CanDig);
                    if (!reached || (!member.CanDig && !summary.ReachedWithoutMoat)) continue;
                    group.ObservedRoute.MergeObservations(summary);
                    group.LegallyReachableUnits += entry.Value.Count;
                    if (summary.ReachedWithMoat && !summary.ReachedWithoutMoat) group.FriendlyMoatSeparatedUnits += entry.Value.Count;
                    if (boundScope != null) continue;
                    boundScope = CreateCursorScopeForSnapshot(template, member);
                    group.RepresentativeUnitId = member.UnitId; group.RepresentativeStartX = member.StartX;
                    group.RepresentativeStartY = member.StartY; group.RepresentativeStartTileId = member.StartTileId;
                    group.RepresentativeCanDig = member.CanDig;
                    // The cursor needs a witness. Dispatch still admits units individually.
                    if (directMove || buildingAttack) break;
                }
            }
            group.AllowFallback = boundScope != null;
            if (boundScope != null) { boundScope.GroupCursorAuthorized = true; boundScope.GroupSelectionSignature = token; }
            return group.SelectedUnits > 0;
        }

        internal bool TryProbeDirectCursorRoute(
            AttackCursorPairScope scope,
            out bool normalReachable,
            out bool friendlyMoatSeparated,
            out RouteProbeSummary summary, bool allowWetWitness = false)
        {
            normalReachable = false; friendlyMoatSeparated = false; summary = default;
            if (scope == null || (uint)scope.TargetX >= MapWidth || (uint)scope.TargetY >= MapWidth ||
                !IsValidTileId(scope.TargetTileId) || runtime.movementTargetAvailability[scope.TargetY * MapWidth + scope.TargetX] == 0 ||
                (runtime.tileFlags[scope.TargetTileId] & MovementBlockedLowTileFlagMask) != 0)
            { runtime.RecordCursorDecision("invalid-move-target", scope); return false; }
            if (allowWetWitness && !IsSamePositiveGroundRegion(scope.StartTileId, scope.TargetTileId))
            {
                if (!TryProbeFastCursorRoute(scope.PlayerId, scope.StartTileId, scope.TargetTileId, RouteSurfaceClass.Any,
                    out summary, allowWetWitness: true)) return false;
            }
            else if (!runtime.ProbeCursorConnectivity(scope.PlayerId, scope.StartTileId, scope.TargetTileId, out summary)) return false;
            normalReachable = summary.ReachedWithoutMoat;
            friendlyMoatSeparated = summary.ReachedWithMoat && !normalReachable;
            return true;
        }

        internal bool TryProbeUnitApproachCursorRoute(
            AttackCursorPairScope scope,
            out bool normalReachable,
            out bool friendlyMoatSeparated,
            out RouteProbeSummary summary)
        {
            normalReachable = false; friendlyMoatSeparated = false; summary = default;
            if (scope == null || !runtime.CursorScopeMatchesTargetTile(scope, scope.TargetTileId))
            { runtime.RecordCursorDecision("invalid-attack-target", scope); return false; }
            // 8C5F0 passes the actual target unit tile to E2CA0. Reachability is not
            // a melee approach search; weapon and command eligibility stay native.
            if (!runtime.ProbeCursorConnectivity(scope.PlayerId, scope.StartTileId, scope.TargetTileId, out summary)) return false;
            normalReachable = summary.ReachedWithoutMoat;
            friendlyMoatSeparated = summary.ReachedWithMoat;
            return true;
        }

        internal bool TryQualifyCursorScope(
            AttackCursorPairScope scope,
            bool canDig,
            out RouteProbeSummary summary)
        {
            summary = default;
            if (!runtime.ExtensionsEnabled || scope == null) return false;
            bool normal, friendly;
            if (scope.FallbackKind == CursorPairFallbackKind.DirectTile)
            {
                return TryProbeDirectCursorRoute(scope, out normal, out friendly, out summary, allowWetWitness: canDig) && (normal || friendly);
            }
            if (scope.FallbackKind == CursorPairFallbackKind.UnitApproach)
                return TryProbeUnitApproachCursorRoute(scope, out normal, out friendly, out summary) && (normal || friendly);
            return false;
        }
    }
}
