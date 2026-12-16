using System;
using System.Collections.Generic;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        [ThreadStatic] private static NativeLadderProbe nativeLadderProbe;
        private const int NativePortalRegistrationCapacity = 50;
        private const ushort NativeInstalledLadderState = 3;
        // A synchronous cursor decision snapshots the native portal table once per player
        // (ReadLadderCursorFingerprint); Reuse only within one such decision.
        private struct PortalFingerprintCache
        {
            internal bool Reuse;
            internal int Player;
            internal ulong? Value;
        }
        private PortalFingerprintCache buildingPortalFingerprint;
        // Route graph candidates one building cursor decision may ask (cursor pool, sliced per frame).
        private const int BuildingRouteGraphCheckLimit = 64;
        private int buildingRouteGraphChecks;
        private struct NativeLadderProbe
        {
            internal int Player, Source, Destination, Mode, Next;
            internal GroundPortalLadderSelection? SelectedLadder;
        }

        private void ObserveNativeLadderProbeRegion(IntPtr manager, int player, int source, int destination, int mode, int result)
        {
            if (nativeManualProbe && manager == nativePathManager && nativeLadderProbe.Player != 0 &&
                player == nativeLadderProbe.Player && source == nativeLadderProbe.Source &&
                destination == nativeLadderProbe.Destination && mode == nativeLadderProbe.Mode)
                nativeLadderProbe.Next = result;
        }

        private bool ProbeNativePathWithLadderSegments(byte* manager, GameUnit* unit, int unitId,
            int x, int y, out bool usedLadder)
        {
            usedLadder = false;
            bool assassinClimb = CanUseAssassinClimb(unit);
            int mode = unchecked((short)unit->r_PathConnectionMode);
            if (!ManualCommandsEnabled || *(int*)manager <= 1 ||
                !IncludesLadders(mode))
                return RunNativeProbeSegment(manager, unitId, x, y, assassinClimb);

            var tiles = GameTileManagerAPI.Instance;
            int destination = tiles.GetTileId(x, y);
            int start = unchecked((int)unit->r_CurrentPositionTileId);
            if (!IsValidTileId(start) || !IsValidTileId(destination) || IsCompletedMoatTile(start) ||
                pathRegionGrid[start] == pathRegionGrid[destination])
                return RunNativeProbeSegment(manager, unitId, x, y, assassinClimb);

            if (assassinClimb && RunNativeProbeSegment(manager, unitId, x, y, true)) return true;
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            int bound = Math.Min(*(int*)manager, records.Length);
            if (assassinClimb && !HasEnabledLadder(records, bound)) return false;

            if (RunLadderProbeSegment(manager, unit, unitId, x, y, mode, start, destination, out NativeLadderProbe probe))
                return !assassinClimb;
            if (probe.Next <= 0 && !probe.SelectedLadder.HasValue) return false;

            // 18E1E0 asks the dry builder for the final tile. 196280 instead builds
            // to DF720's chosen endpoint and continues after crossing the portal.
            // DF720's gate fallback uses the full table, even when the ladder scan
            // used the shorter live bound. No probe reserves a real participant slot.
            Span<bool> visited = stackalloc bool[records.Length];
            visited.Clear();
            var surface = ResolveMovementSurface(unit);
            int player = unit->r_ControllableForPlayerId;
            bool crossedLadder = false;
            while (true)
            {
                int index, entryX, entryY, exitX, exitY, exitTile;
                bool ladder;
                if (probe.SelectedLadder is GroundPortalLadderSelection selected)
                {
                    if (!TryReadSelectedLadder(records, bound, player, selected, out index,
                        out entryX, out entryY, out exitX, out exitY, out exitTile)) return false;
                    ladder = true;
                }
                else ladder = TryReadProbedLadder(manager, records, bound, player, probe, out index,
                    out entryX, out entryY, out exitX, out exitY, out exitTile);
                if (!ladder)
                {
                    if (!TryReadProbedGate(manager, records, UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp), probe,
                        out index, out exitX, out exitY, out exitTile)) return false;
                    // The gate fallback chooses the far endpoint. The exact dry
                    // probe must cross to it using the original movement profile.
                    entryX = exitX;
                    entryY = exitY;
                }
                if (visited[index] || !IsMovementSurfaceAllowed(surface, exitTile) ||
                    !RunNativeProbeSegment(manager, unitId, entryX, entryY, false)) return false;
                visited[index] = true;
                crossedLadder |= ladder;
                unit->r_CurrentTilePositionX = (ushort)exitX;
                unit->r_CurrentTilePositionY = (ushort)exitY;
                unit->r_CurrentPositionTileId = (uint)exitTile;
                if (RunLadderProbeSegment(manager, unit, unitId, x, y, mode, exitTile, destination, out probe))
                {
                    usedLadder = crossedLadder;
                    return !assassinClimb || crossedLadder;
                }
            }
        }

        private bool RunNativeProbeSegment(byte* manager, int unitId, int x, int y, bool assassinClimb)
        {
            *(int*)(manager + 0x80) = 0;
            *(int*)(manager + 0x84) = 0;
            *(int*)(manager + 0x88) = assassinClimb ? 1 : 0;
            return originalCentralMovementPlan((IntPtr)nativeUnitManager, unitId, x, y) > 0;
        }

        private bool RunLadderProbeSegment(byte* manager, GameUnit* unit, int unitId, int x, int y,
            int mode, int start, int destination, out NativeLadderProbe probe)
        {
            // E2610's fallback status and DF720's temporary approach coordinates live in
            // the existing FBCB9319 path-manager snapshot. Unset means no portal was chosen.
            *(int*)(manager + 0x18) = -1;
            *(int*)(manager + 0x1C) = -1;
            *(int*)(manager + 0xC0) = 0;
            nativeLadderProbe = new NativeLadderProbe { Player = unit->r_ControllableForPlayerId,
                Source = pathRegionGrid[start], Destination = pathRegionGrid[destination], Mode = mode };
            try
            {
                using var mixed = mode == (int)PathConnectionQueryMode.IncludeAll && GroundPortals.HasActiveDryLadderRoutes
                    ? GroundPortalMixedLadders.BeginProbe(unitId, nativeLadderProbe.Source, nativeLadderProbe.Destination)
                    : null;
                bool reachable = RunNativeProbeSegment(manager, unitId, x, y, false);
                if (mixed != null && mixed.TryGetSelection(out GroundPortalLadderSelection selected))
                    nativeLadderProbe.SelectedLadder = selected;
                return reachable;
            }
            finally { probe = nativeLadderProbe; nativeLadderProbe = default; }
        }

        private static bool HasEnabledLadder(Span<PathConnectionRecord> records, int bound)
        {
            for (int i = 1; i < bound; i++)
                if (IsEnabledLadder(records[i])) return true;
            return false;
        }

        private static bool IsEnabledLadder(in PathConnectionRecord record) => record.r_IsActive == 1 &&
            record.r_ConnectionClass == PathConnectionClass.LadderClimb && record.r_IsEnabledOrOpen != 0;

        private static bool IncludesLadders(int mode) => mode == (int)PathConnectionQueryMode.IncludeAll ||
            mode == (int)PathConnectionQueryMode.LadderClimbOnly;

        // Native portal records only (ladders of old saves; slotless ladders are route graph edges).
        private ulong ReadLadderCursorFingerprint(GameUnit* unit, int x, int y, bool fromMovementStart,
            ref PortalFingerprintCache search)
        {
            if (nativePathManager == IntPtr.Zero || *(int*)nativePathManager <= 1 ||
                !IncludesLadders(unchecked((short)unit->r_PathConnectionMode)) || (uint)x >= MapWidth || (uint)y >= MapWidth)
                return 0;
            var tiles = GameTileManagerAPI.Instance;
            int current = unchecked((int)unit->r_CurrentPositionTileId);
            int start = current;
            if (fromMovementStart)
            {
                GetNativeMovementStart(unit, out int sx, out int sy);
                if ((uint)sx < MapWidth && (uint)sy < MapWidth) start = tiles.GetTileId(sx, sy);
            }
            int target = tiles.GetTileId(x, y);
            if (!IsValidTileId(target) ||
                (IsValidTileId(start) && pathRegionGrid[start] == pathRegionGrid[target]))
                return 0;
            int player = unit->r_ControllableForPlayerId;
            if (search.Player == player && search.Value.HasValue)
                return search.Value.Value;

            // Participant registration can change in the same game tick without a terrain refresh.
            // Snapshot once for a synchronous cursor decision; a later decision must reread the live table.
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            var players = GamePlayerManagerAPI.Instance;
            int bound = Math.Min(*(int*)nativePathManager, records.Length);
            ulong fingerprint = 14695981039346656037UL;
            for (int i = 1; i < bound; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (!IsEnabledLadder(record)) continue;
                fingerprint = MixLadderCursorState(fingerprint, (uint)i);
                fingerprint = MixLadderCursorState(fingerprint, record.r_RecordGlobalId);
                fingerprint = MixLadderCursorState(fingerprint, record.r_SubjectGlobalId);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_UnitId);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_RegisteredUnitCount);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_OwnerOrAccessPlayerId);
                fingerprint = MixLadderCursorState(fingerprint, record.r_OwnerOrAccessPlayerId == player ||
                    players.IsPlayerAlliedTo(player, record.r_OwnerOrAccessPlayerId) ? 1u : 0u);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_PathComponentA);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_PathComponentB);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_EntryTileId);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_ExitTileId);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_EntryTilePositionX << 16 | (ushort)record.r_EntryTilePositionY);
                fingerprint = MixLadderCursorState(fingerprint, (uint)record.r_ExitTilePositionX << 16 | (ushort)record.r_ExitTilePositionY);
                if (APIShared.UnitAccess.TryGetById(record.r_UnitId, out GameUnit* ladder, out _) && ladder != null &&
                    APIShared.UnitAccess.IsReallyAlive(ladder))
                {
                    fingerprint = MixLadderCursorState(fingerprint, ladder->r_GlobalId);
                    fingerprint = MixLadderCursorState(fingerprint, (uint)ladder->r_AIState);
                }
            }
            if (search.Reuse)
            {
                search.Value = fingerprint;
                search.Player = player;
            }
            return fingerprint;
        }

        private static ulong MixLadderCursorState(ulong hash, uint value) => unchecked((hash ^ value) * 1099511628211UL);

        // Building attack cursor (B70C0 tile-pair callback), after the dry and moat answers rejected the
        // candidate: first a native portal ladder (ladders of old saves: ladder attack fix, ladder route
        // mode, no foreign route rules), then the route graph (WEG-05), exactly the stage the click asks
        // (TryResolveSlotlessBuildingAttack / TryRouteToManualBuildingAttackApproach). The native part only
        // adds a witness; its own preconditions never close the graph (since every new ladder is slotless,
        // the former early return on "no enabled native ladder" blocked every ladder chain, Serie 14 g17-building).
        private bool TryProbeBuildingCursorLadder(int unitId, GameUnit* unit, int start, int candidate, bool fromMovementStart = true)
        {
            if (nativeManualProbe || !IsValidTileId(start) || !IsValidTileId(candidate)) return false;
            int source = pathRegionGrid[start], target = pathRegionGrid[candidate];
            if (target <= 0 || !IsMovementSurfaceAllowed(ResolveMovementSurface(unit), candidate)) return false;
            // B70C0 supplied the candidate and applied its own height and range rules.
            var endpoint = GameTileManagerAPI.Instance.GetTileVectorFromId(candidate);

            int mode = unchecked((short)unit->r_PathConnectionMode);
            if (IncludesLadders(mode) && nativePathManager != IntPtr.Zero &&
                originalRegionPairReachability != null && !APIShared.Pathfinding.RouteTileRules.HasRules &&
                ManualCommandsEnabled && source > 0 && source != target && !IsCompletedMoatTile(start))
            {
                var pathing = GamePathingManagerAPI.Instance;
                Span<PathConnectionRecord> records = pathing.GetPathConnectionRecords();
                int bound = Math.Min(*(int*)nativePathManager, records.Length);
                if (HasEnabledLadder(records, bound) &&
                    UnitPathTraits.CanTypeUseConnection(UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp), PathConnectionClass.LadderClimb) &&
                    (!CanUseVanillaRegionRejection() ||
                     QueryGroupRegionPreservingState(unit->r_ControllableForPlayerId, source, target, mode, out _) > 0 ||
                     HasMixedDryLadderRoute(unitId, unit, start, candidate)) &&
                    ProbeNativeCursorPath(unitId, endpoint.X, endpoint.Y, fromMovementStart: fromMovementStart)) return true;
            }

            // Route graph (WEG-05): own/allied moat and slotless ladders in any order, cursor pool. Ladder stages are
            // a base capability, independent of the improved manual commands (user decision 12.12.2026).
            if (!(TraversalEnabled && CanDigMoat(unit) || CanClimbSlotlessLadders(unit)) || buildingRouteGraphChecks <= 0) return false;
            buildingRouteGraphChecks--;
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            bool refreshed = false;
            return ClassifyMemberRoute(unit, unitId, unit->r_ControllableForPlayerId, endpoint.X, endpoint.Y, cursor: true,
                    fullField: false, ref remaining, ref refreshed, null, out _, out _) ==
                ManualRegionAdmission.Reachable;
        }
        private bool TryReadLiveLadder(in PathConnectionRecord record, bool forward, int player, int source, int next,
            bool useRecordEntrance, out int entryX, out int entryY, out int exitX, out int exitY, out int exitTile,
            int pendingRegistrations = 0)
        {
            entryX = forward ? record.r_EntryTilePositionX : record.r_ExitTilePositionX;
            entryY = forward ? record.r_EntryTilePositionY : record.r_ExitTilePositionY;
            exitX = forward ? record.r_ExitTilePositionX : record.r_EntryTilePositionX;
            exitY = forward ? record.r_ExitTilePositionY : record.r_EntryTilePositionY;
            int entryTile = forward ? record.r_EntryTileId : record.r_ExitTileId;
            exitTile = forward ? record.r_ExitTileId : record.r_EntryTileId;
            if (record.r_RegisteredUnitCount + pendingRegistrations >= NativePortalRegistrationCapacity ||
                (record.r_OwnerOrAccessPlayerId != player &&
                 !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(player, record.r_OwnerOrAccessPlayerId)) ||
                !APIShared.UnitAccess.TryGetById(record.r_UnitId, out GameUnit* ladder, out _) || ladder == null ||
                !APIShared.UnitAccess.IsReallyAlive(ladder) || ladder->r_GlobalId != record.r_SubjectGlobalId ||
                ladder->r_AIState != NativeInstalledLadderState ||
                !IsValidTileId(exitTile) || pathRegionGrid[exitTile] != next ||
                (uint)exitX >= MapWidth || (uint)exitY >= MapWidth) return false;
            var tiles = GameTileManagerAPI.Instance;
            return tiles.GetTileId(exitX, exitY) == exitTile && (!useRecordEntrance ||
                IsValidTileId(entryTile) && pathRegionGrid[entryTile] == source && (uint)entryX < MapWidth && (uint)entryY < MapWidth &&
                tiles.GetTileId(entryX, entryY) == entryTile);
        }

        private bool HasMixedDryLadderCursorRoute(int unitId, GameUnit* unit, int x, int y, bool fromMovementStart)
        {
            if (!GroundPortals.HasActiveDryLadderRoutes ||
                unchecked((short)unit->r_PathConnectionMode) != (int)PathConnectionQueryMode.IncludeAll ||
                (uint)x >= MapWidth || (uint)y >= MapWidth) return false;
            int start = unchecked((int)unit->r_CurrentPositionTileId);
            var tiles = GameTileManagerAPI.Instance;
            if (fromMovementStart)
            {
                GetNativeMovementStart(unit, out int sx, out int sy);
                if ((uint)sx >= MapWidth || (uint)sy >= MapWidth) return false;
                start = tiles.GetTileId(sx, sy);
            }
            return HasMixedDryLadderRoute(unitId, unit, start, tiles.GetTileId(x, y));
        }

        private bool HasMixedDryLadderRoute(int unitId, GameUnit* unit, int start, int destination)
        {
            if (!GroundPortals.HasActiveDryLadderRoutes ||
                unchecked((short)unit->r_PathConnectionMode) != (int)PathConnectionQueryMode.IncludeAll ||
                !IsValidTileId(start) || !IsValidTileId(destination) || IsCompletedMoatTile(start)) return false;
            int source = pathRegionGrid[start], target = pathRegionGrid[destination];
            return source > 0 && target > 0 && source != target &&
                GroundPortals.TryGetDryLadderRoute(unit->r_ControllableForPlayerId, source, target, unitId, out _);
        }

        private bool ProbeMixedDryLadderMember(ManualRegionAdmissionBatch.Member member, int target, int x, int y)
        {
            if (member.Mode != (int)PathConnectionQueryMode.IncludeAll ||
                !APIShared.UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) ||
                unit->r_GlobalId != member.GlobalId || !APIShared.UnitAccess.IsReallyAlive(unit))
                return false;
            return GroundPortals.TryGetDryLadderRoute(unit->r_ControllableForPlayerId, member.Source,
                pathRegionGrid[target], member.Id, out _) &&
                ProbeNativeManualPath(member.Id, x, y, out bool usedLadder, fromMovementStart: true) && usedLadder;
        }

        private bool CanProbeLadderAfterRejectedClimb(int unitId, GameUnit* unit, int destination,
            ref Dictionary<(int Source, int Mode), bool> ladderStarts)
        {
            int mode = unchecked((short)unit->r_PathConnectionMode);
            int start = unchecked((int)unit->r_CurrentPositionTileId);
            if (!IncludesLadders(mode) || nativePathManager == IntPtr.Zero || *(int*)nativePathManager <= 1 ||
                !IsValidTileId(start) || !IsValidTileId(destination) || IsCompletedMoatTile(start)) return false;
            int source = pathRegionGrid[start], target = pathRegionGrid[destination];
            if (source <= 0 || target <= 0 || source == target) return false;
            var key = (source, mode);
            if (ladderStarts?.TryGetValue(key, out bool cached) == true)
                return cached || HasMixedDryLadderRoute(unitId, unit, start, destination);

            int player = unit->r_ControllableForPlayerId;
            bool possible = false;
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            int bound = Math.Min(*(int*)nativePathManager, records.Length);
            for (int i = 1; i < bound; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (!IsEnabledLadder(record) || (record.r_PathComponentA != source && record.r_PathComponentB != source) ||
                    (record.r_OwnerOrAccessPlayerId != player &&
                     !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(player, record.r_OwnerOrAccessPlayerId))) continue;
                // This is a conservative filter. An exact native proof still checks the entry, exit and unit.
                possible = originalRegionPairReachability == null || !CanUseVanillaRegionRejection() ||
                    QueryGroupRegionPreservingState(player, source, target, mode) != 0;
                break;
            }
            (ladderStarts ??= new Dictionary<(int Source, int Mode), bool>())[key] = possible;
            return possible || HasMixedDryLadderRoute(unitId, unit, start, destination);
        }

        private bool TryReadSelectedLadder(Span<PathConnectionRecord> records, int bound,
            int player, GroundPortalLadderSelection selected, out int index, out int entryX, out int entryY,
            out int exitX, out int exitY, out int exitTile)
        {
            index = selected.Slot;
            entryX = entryY = exitX = exitY = exitTile = 0;
            if (index <= 0 || index >= bound) return false;
            ref readonly PathConnectionRecord record = ref records[index];
            if (!IsEnabledLadder(record) || record.r_RecordGlobalId != selected.RecordSerial ||
                record.r_SubjectGlobalId != selected.SubjectGlobal) return false;
            bool forward = selected.Forward;
            if ((forward ? record.r_PathComponentA : record.r_PathComponentB) != selected.EntryComponent ||
                (forward ? record.r_PathComponentB : record.r_PathComponentA) != selected.ExitComponent ||
                (forward ? record.r_EntryTileId : record.r_ExitTileId) != selected.EntryTile ||
                (forward ? record.r_ExitTileId : record.r_EntryTileId) != selected.ExitTile) return false;
            // The chosen ladder can be beyond a ground portal. Prove the dry prefix to
            // this real approach, then resume at its far tile in the probe snapshot.
            return TryReadLiveLadder(record, forward, player, selected.EntryComponent, selected.ExitComponent,
                true, out entryX, out entryY, out exitX, out exitY, out exitTile);
        }

        private bool TryReadProbedLadder(byte* manager, Span<PathConnectionRecord> records, int bound,
            int player, NativeLadderProbe probe, out int index, out int entryX, out int entryY,
            out int exitX, out int exitY, out int exitTile)
        {
            index = exitX = exitY = exitTile = 0;
            entryX = *(int*)(manager + 0x18);
            entryY = *(int*)(manager + 0x1C);
            if (probe.Source <= 0 || probe.Next <= 0 || probe.Source == probe.Next || *(int*)(manager + 0xC0) != 1 ||
                (uint)entryX >= MapWidth || (uint)entryY >= MapWidth) return false;
            var tiles = GameTileManagerAPI.Instance;
            int entryTile = tiles.GetTileId(entryX, entryY);
            if (!IsValidTileId(entryTile) || pathRegionGrid[entryTile] != probe.Source) return false;
            bool forward = false;
            for (int i = 1; i < bound; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (!IsEnabledLadder(record)) continue;
                bool entersA = record.r_EntryTileId == entryTile && record.r_PathComponentA == probe.Source &&
                    record.r_PathComponentB == probe.Next;
                if (!entersA && (record.r_ExitTileId != entryTile || record.r_PathComponentB != probe.Source ||
                    record.r_PathComponentA != probe.Next)) continue;
                // DF720 ranks by distance plus load. Matching approaches have the same distance.
                if (index != 0 && record.r_RegisteredUnitCount >= records[index].r_RegisteredUnitCount) continue;
                index = i;
                forward = entersA;
            }
            if (index == 0) return false;
            return TryReadLiveLadder(records[index], forward, player, probe.Source, probe.Next,
                false, out _, out _, out exitX, out exitY, out exitTile);
        }

        private bool TryReadProbedGate(byte* manager, Span<PathConnectionRecord> records, eChimps unitType,
            NativeLadderProbe probe, out int index, out int exitX, out int exitY, out int exitTile)
        {
            index = exitTile = 0;
            exitX = *(int*)(manager + 0x18);
            exitY = *(int*)(manager + 0x1C);
            if (probe.Source <= 0 || probe.Next <= 0 || probe.Source == probe.Next || *(int*)(manager + 0xC0) != 1 ||
                (uint)exitX >= MapWidth || (uint)exitY >= MapWidth) return false;
            exitTile = GameTileManagerAPI.Instance.GetTileId(exitX, exitY);
            if (!IsValidTileId(exitTile) || pathRegionGrid[exitTile] != probe.Next) return false;

            for (int i = 1; i < records.Length; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (record.r_IsActive != 1 || record.r_IsEnabledOrOpen == 0 || record.r_PathComponentC <= 0 ||
                    (record.r_PathComponentA != probe.Next && record.r_PathComponentB != probe.Next)) continue;
                if (record.r_ConnectionClass < PathConnectionClass.LadderClimb ||
                    record.r_ConnectionClass > PathConnectionClass.Connection6) return false;
                if (!UnitPathTraits.CanTypeUseConnection(unitType, record.r_ConnectionClass)) continue;

                // DF720 takes the first eligible A/B match and prefers A within that
                // record. A different eligible portal cannot prove this continuation.
                bool exitsAtA = record.r_PathComponentA == probe.Next;
                int farTile = exitsAtA ? record.r_EntryTileId : record.r_ExitTileId;
                int nearComponent = exitsAtA ? record.r_PathComponentB : record.r_PathComponentA;
                if ((record.r_ConnectionClass != PathConnectionClass.GatehouseBig &&
                     record.r_ConnectionClass != PathConnectionClass.GatehouseSmall) || farTile != exitTile ||
                    (nearComponent != probe.Source && record.r_PathComponentC != probe.Source) ||
                    record.r_RegisteredUnitCount >= NativePortalRegistrationCapacity ||
                    !APIShared.BuildingAccess.TryGetById(record.r_BuildingId, out GameBuilding* gate, out _) ||
                    gate == null || gate->r_AliveState != AliveState.IsAlive || gate->r_GlobalId != record.r_SubjectGlobalId)
                    return false;
                index = i;
                return true;
            }
            return false;
        }
    }
}
