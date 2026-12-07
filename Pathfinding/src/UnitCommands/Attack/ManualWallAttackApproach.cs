using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private sealed class WetWallAttackScope
        {
            internal WetWallAttackScope Parent;
            internal int Tribe, Tile, Epoch;
            internal TribeAICommand Command;
            internal Dictionary<int, ManualUnitAttackRoute> Routes;
            internal PlanScope PublishedPlan;

            internal bool Matches(TribeIssueOrderWithTargetEventArgs args) =>
                Tribe == args.TribeId && Tile == args.TargetValue1 && Command == args.AICommand;
        }

        private WetWallAttackScope wetWallAttack;
        private (APIShared.LocalSelectionSnapshot Selection, int Tile, int Mode, int Epoch, int Tick, long Placement, ulong Diplomacy, long RuleVersion) wetWallCursorKey;
        private int wetWallCursorAnswer;
        private AttackCursorPairScope wetWallCursorMoveWitness;

        private static bool IsWallAttackCommand(TribeAICommand command) =>
            command == TribeAICommand.AttackWallTileId || command == TribeAICommand.Unknown35;

        private void BeginWetWallAttack(TribeIssueOrderWithTargetEventArgs args)
        {
            if (!manualWallAttackReady || !TraversalEnabled || args.SkipOriginalFunction || !IsWallAttackCommand(args.AICommand)) return;
            wetWallAttack = new WetWallAttackScope {
                Parent = wetWallAttack, Tribe = args.TribeId, Tile = args.TargetValue1, Command = args.AICommand, Epoch = mapEpoch
            };
        }

        private void EndWetWallAttack(TribeIssueOrderWithTargetEventArgs args)
        {
            WetWallAttackScope scope = wetWallAttack;
            if (scope == null || !scope.Matches(args)) return;
            if (scope.PublishedPlan != null && ReferenceEquals(pendingPlan, scope.PublishedPlan)) pendingPlan = null;
            wetWallAttack = scope.Parent;
        }

        private bool TryGetWetWallAttackContacts(int player, int targetTile, Span<int> contacts, out int count)
        {
            count = 0;
            if (!TraversalEnabled || !IsValidTileId(targetTile) || nativeBuildingLayer[targetTile] != 0 ||
                (tileFlags[targetTile] & ((uint)TilePropertyFlag.IsWall | 2u)) != (uint)TilePropertyFlag.IsWall) return false;
            var tiles = GameTileManagerAPI.Instance;
            IntPtr manager = tiles.GetTileManager();
            if (manager == IntPtr.Zero || *(int*)((byte*)manager + MoatRecordCountOffset) == 0) return false;
            int owner = (tiles.GetTilePlayerOwnerId(targetTile) & 7) + 1;
            var players = GamePlayerManagerAPI.Instance;
            if (!players.IsPlayerIdValid(player) || !players.IsPlayerIdValid(owner) || owner == player ||
                players.IsPlayerAlliedTo(player, owner)) return false;

            var center = tiles.GetTileVectorFromId(targetTile);
            // DC3C0 links only the four cardinal, non-structure contact banks to a wall.
            for (int direction = 0; direction < 8; direction += 2)
            {
                int x = center.X + WeightedMoatRoutePlanner.DirectionX[direction];
                int y = center.Y + WeightedMoatRoutePlanner.DirectionY[direction];
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int contact = tiles.GetTileId(x, y);
                if (IsValidTileId(contact) && nativeBuildingLayer[contact] == 0 && !IsCompletedMoatTile(contact) &&
                    IsWalkableBuildingApproachEndpoint(contact) && !IsForbiddenMoveDestination(player, x, y))
                    contacts[count++] = contact;
            }
            return count != 0;
        }

        private bool TryPrepareWetWallAttack(int tribe, int command, int targetTile, int player, byte* manager)
        {
            WetWallAttackScope scope = wetWallAttack;
            if (scope == null || scope.Tribe != tribe || (int)scope.Command != command ||
                scope.Epoch != mapEpoch || scope.Tile != targetTile) return false;
            Span<int> contacts = stackalloc int[4];
            if (!TryGetWetWallAttackContacts(player, targetTile, contacts, out int count) ||
                !TryCaptureOrderedActiveGroupUnits(nativeTribeManager, tribe, out int[] units)) return false;

            var tiles = GameTileManagerAPI.Instance;
            Span<int> dryBankRegions = stackalloc int[4];
            int dryRegionCount = 0;
            if (!APIShared.Pathfinding.RouteTileRules.HasRules)
            {
                for (int i = 0; i < VanillaAttackFloodResultCapacity && dryRegionCount < dryBankRegions.Length; i++)
                {
                    byte* entry = manager + PathManagerFloodResultTileOffset + i * PathManagerFloodResultStride;
                    int approach = *(int*)(entry + BuildingCandidateApproachTileOffset);
                    if (approach == 0) break;
                    if (*(int*)(entry + BuildingCandidateFootprintTileOffset) != targetTile || !IsValidTileId(approach)) continue;
                    int region = pathRegionGrid[approach];
                    if (region > 0 && dryBankRegions.Slice(0, dryRegionCount).IndexOf(region) < 0)
                        dryBankRegions[dryRegionCount++] = region;
                }
            }
            int remaining = 32768, first = 0;
            bool refreshed = false;
            foreach (int id in units)
            {
                if (!TryReadManualAttackMember(id, tribe, out GameUnit* unit) || unit->r_ControllableForPlayerId != player ||
                    !IsManualUnitAttackMelee(unit->r_UnitChimp) || !CanDigMoat(unit) ||
                    !TryReadManualAttackStart(unit, out int start)) continue;
                if ((tileFlags[start] & CursorSpecialStructureTileFlagMask) == 0 && !IsCompletedMoatTile(start) &&
                    dryBankRegions.Slice(0, dryRegionCount).IndexOf((int)pathRegionGrid[start]) >= 0) continue;

                var origin = tiles.GetTileVectorFromId(start);
                foreach (int approach in contacts.Slice(0, count))
                {
                    var target = tiles.GetTileVectorFromId(approach);
                    var plan = new PlanScope(id, target.X, target.Y) {
                        UnitGlobalId = unit->r_GlobalId, PlayerId = player, IdentityBound = true,
                        RouteStartX = origin.X, RouteStartY = origin.Y, AttackMovementQualified = true,
                        ExactRouteEndpoints = true, VanillaFailureProven = true
                    };
                    if (Traversal.ClassifyManualMoatRoute(plan, unit, ref remaining, ref refreshed) != ManualRegionAdmission.Reachable)
                        continue;
                    plan.FriendlyRouteQualified = true;
                    (scope.Routes ??= new Dictionary<int, ManualUnitAttackRoute>()).Add(id,
                        new ManualUnitAttackRoute(unit->r_GlobalId, approach, false, plan));
                    if (first == 0) first = approach;
                    break;
                }
            }
            if (first == 0) return false;
            // Keep the native loop open when the dry candidates are empty. The wet member
            // adapter uses the admitted route; an unrelated member cannot use this marker.
            if (*(int*)(manager + PathManagerFloodResultTileOffset + BuildingCandidateFootprintTileOffset) == 0)
                WriteBuildingApproachCandidate(manager, 0, new BuildingApproachCandidate(first, -1, 0));
            return true;
        }

        private int ChooseWetWallAttackContact(int unitId, int tile)
        {
            WetWallAttackScope scope = wetWallAttack;
            if (scope?.Routes == null || scope.Tile != tile || scope.Epoch != mapEpoch) return 0;
            try
            {
                if (!scope.Routes.TryGetValue(unitId, out ManualUnitAttackRoute route) ||
                    !TryReadManualAttackMember(unitId, scope.Tribe, out GameUnit* unit) || route.GlobalId != unit->r_GlobalId ||
                    GetReusableQualifiedRoute(route.MoatPlan, unit) == null) return 0;
                pendingPlan = scope.PublishedPlan = route.MoatPlan;
                return route.Tile;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("manual-wall-attack-contact", exception);
                return 0;
            }
        }

        private int ObserveWallCursorReachability(IntPtr manager, int tile, int representative)
        {
            int native = wallCursorDetour.Original(manager, tile, representative);
            if (native != 0 || !manualWallAttackReady || !TraversalEnabled || nativeManualProbe) return native;
            try
            {
                if (!APIShared.UnitAccess.TryGetById(representative, out GameUnit* selected, out _) || selected == null) return native;
                int player = selected->r_ControllableForPlayerId;
                if (!APIShared.LocalSelectionAPI.TryCapture(player, out APIShared.LocalSelectionSnapshot selection)) return native;
                int tick = CaptureCurrentGameTick();
                int mode = manualGroundCommandMode?.Read() ?? -1;
                var key = (selection, tile, mode, mapEpoch, tick, placementRevision, cursorDiplomacy,
                    APIShared.Pathfinding.RouteTileRules.Version);
                if (tick >= 0 && wetWallCursorKey == key)
                {
                    if (wetWallCursorMoveWitness != null) priorityFortificationWitness = wetWallCursorMoveWitness;
                    return wetWallCursorAnswer;
                }
                wetWallCursorKey = key;
                wetWallCursorAnswer = 0;
                wetWallCursorMoveWitness = null;
                Span<int> contacts = stackalloc int[4];
                if (!TryGetWetWallAttackContacts(player, tile, contacts, out int count)) return native;
                var tiles = GameTileManagerAPI.Instance;
                for (int index = 0; index < selection.Count; index++)
                {
                    if (!APIShared.UnitAccess.TryGetById(selection[index].UnitId, out GameUnit* unit, out _) || unit == null ||
                        !APIShared.UnitAccess.IsReallyAlive(unit) ||
                        unit->r_ControllableForPlayerId != player || !IsManualUnitAttackMelee(unit->r_UnitChimp) || !CanDigMoat(unit)) continue;
                    foreach (int contact in contacts.Slice(0, count))
                    {
                        var target = tiles.GetTileVectorFromId(contact);
                        if (!Traversal.TryProbeShortManualMoatRoute(player, unit, target.X, target.Y)) continue;
                        // B72C0 runs before the ordinary ground dispatcher. A new attack
                        // witness must leave that dispatcher available to a proved ascent.
                        if (mode == APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode &&
                            TryChooseFortificationMove(0, representative) != 0 && priorityFortificationWitness?.TargetTileId == tile)
                        {
                            wetWallCursorMoveWitness = priorityFortificationWitness;
                            return native;
                        }
                        return wetWallCursorAnswer = 1;
                    }
                }
            }
            catch (Exception exception) { ReportNativeDetourBarrier("manual-wall-cursor", exception); }
            return native;
        }
    }
}
