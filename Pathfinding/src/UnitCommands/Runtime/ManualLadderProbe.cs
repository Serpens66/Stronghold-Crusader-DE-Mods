using System;
using System.Collections.Generic;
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
        private const int WetLadderCursorSearchBudget = 8192;
        private WetLadderCursorSearch buildingWetLadderCursorSearch;

        private struct WetLadderCursorSearch
        {
            internal int Remaining;
            internal Dictionary<(int Player, int Source, int Target, int Mode), (int Next, bool Portals)> Components;
            internal bool ReusePortalFingerprint;
            internal int PortalFingerprintPlayer;
            internal ulong? PortalFingerprint;
        }

        internal sealed class WetLadderRoute
        {
            internal WetLadderRoute(PlanScope prefix, int component, int next, int slot, uint recordIdentity)
            {
                Prefix = prefix;
                Component = component;
                Next = next;
                Slot = slot;
                RecordIdentity = recordIdentity;
                RuleVersion = APIShared.Pathfinding.RouteTileRules.Version;
            }
            internal PlanScope Prefix { get; }
            internal int Component { get; }
            internal int Next { get; }
            internal int Slot { get; }
            internal uint RecordIdentity { get; }
            internal long RuleVersion { get; }
        }

        private struct NativeLadderProbe
        {
            internal int Player, Source, Destination, Mode, Next;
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
            if (probe.Next <= 0) return false;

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
                bool ladder = TryReadProbedLadder(manager, records, bound, player, probe, out int index,
                    out int entryX, out int entryY, out int exitX, out int exitY, out int exitTile);
                if (!ladder)
                {
                    if (!TryReadProbedGate(manager, records, (eChimps)unit->r_UnitChimp, probe,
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
            try { return RunNativeProbeSegment(manager, unitId, x, y, false); }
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

        private ulong ReadLadderCursorFingerprint(GameUnit* unit, int x, int y, bool fromMovementStart,
            bool includeWetLadder, ref WetLadderCursorSearch search)
        {
            if (nativePathManager == IntPtr.Zero || *(int*)nativePathManager <= 1 ||
                !IncludesLadders(unchecked((short)unit->r_PathConnectionMode)) || (uint)x >= MapWidth || (uint)y >= MapWidth)
                return 0;
            var tiles = GameTileManagerAPI.Instance;
            int current = unchecked((int)unit->r_CurrentPositionTileId);
            int start = current;
            if (fromMovementStart || includeWetLadder)
            {
                GetNativeMovementStart(unit, out int sx, out int sy);
                if ((uint)sx < MapWidth && (uint)sy < MapWidth) start = tiles.GetTileId(sx, sy);
            }
            int target = tiles.GetTileId(x, y);
            if (!IsValidTileId(target) ||
                (IsValidTileId(start) && pathRegionGrid[start] == pathRegionGrid[target] &&
                    (!includeWetLadder || IsValidTileId(current) && pathRegionGrid[current] == pathRegionGrid[target])))
                return 0;
            int player = unit->r_ControllableForPlayerId;
            if (search.PortalFingerprintPlayer == player && search.PortalFingerprint.HasValue)
                return search.PortalFingerprint.Value;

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
            if (search.ReusePortalFingerprint)
            {
                search.PortalFingerprint = fingerprint;
                search.PortalFingerprintPlayer = player;
            }
            return fingerprint;
        }

        private static ulong MixLadderCursorState(ulong hash, uint value) => unchecked((hash ^ value) * 1099511628211UL);

        private bool TryProbeBuildingCursorLadder(int unitId, GameUnit* unit, int start, int candidate, bool fromMovementStart = true)
        {
            int mode = unchecked((short)unit->r_PathConnectionMode);
            if (!settings.EnableLadderAttackPathfindingFix || nativeManualProbe ||
                !IncludesLadders(mode) || nativePathManager == IntPtr.Zero || originalRegionPairReachability == null ||
                !IsValidTileId(start) || !IsValidTileId(candidate) ||
                APIShared.Pathfinding.RouteTileRules.HasRules) return false;

            int source = pathRegionGrid[start], target = pathRegionGrid[candidate];
            if (target <= 0 || !IsMovementSurfaceAllowed(ResolveMovementSurface(unit), candidate)) return false;

            bool canProbeDry = ManualCommandsEnabled && source > 0 && source != target && !IsCompletedMoatTile(start);
            bool canProbeWet = TraversalEnabled && CanDigMoat(unit) && buildingWetLadderCursorSearch.Remaining > 0;
            if (!canProbeDry && !canProbeWet)
                return false;

            // B70C0 supplied the candidate and applied its own height and range rules.
            var endpoint = GameTileManagerAPI.Instance.GetTileVectorFromId(candidate);
            if (canProbeDry)
            {
                var pathing = GamePathingManagerAPI.Instance;
                Span<PathConnectionRecord> records = pathing.GetPathConnectionRecords();
                int bound = Math.Min(*(int*)nativePathManager, records.Length);
                if (!HasEnabledLadder(records, bound) ||
                    !pathing.CanUnitTypeUsePathConnectionClass((eChimps)unit->r_UnitChimp, PathConnectionClass.LadderClimb))
                    return false;
                bool dryPossible = !CanUseVanillaRegionRejection() ||
                    QueryGroupRegionPreservingState(unit->r_ControllableForPlayerId, source, target, mode, out _) > 0;
                if (dryPossible && ProbeNativeCursorPath(unitId, endpoint.X, endpoint.Y, fromMovementStart: fromMovementStart)) return true;
            }

            // The attack gate can qualify a wet prefix independently of the dry
            // command setting. Its search starts at the same live movement position.
            if (!canProbeWet) return false;
            buildingWetLadderCursorSearch.Remaining--;
            int unused = 0;
            bool refreshed = false;
            return TryFindWetLadderRoute(unit, unitId, null, endpoint.X, endpoint.Y, ref unused, ref refreshed,
                ref buildingWetLadderCursorSearch, out _);
        }

        private bool TryFindWetLadderRoute(GameUnit* unit, int id, PlanScope destinationPlan, int x, int y,
            ref int remaining, ref bool refreshed)
        {
            WetLadderCursorSearch unused = default;
            return TryFindWetLadderRoute(unit, id, destinationPlan, x, y, ref remaining, ref refreshed, ref unused, out _);
        }

        private bool TryFindWetLadderRoute(GameUnit* unit, int id, PlanScope destinationPlan, int x, int y,
            ref int remaining, ref bool refreshed, ref WetLadderCursorSearch wetSearch, out bool cursorBudgetLimited)
        {
            cursorBudgetLimited = false;
            int mode = unchecked((short)unit->r_PathConnectionMode);
            if (!TraversalEnabled || !CanDigMoat(unit) || !IncludesLadders(mode) || nativePathManager == IntPtr.Zero ||
                originalRegionPairReachability == null || *(int*)nativePathManager <= 1 ||
                (uint)x >= MapWidth || (uint)y >= MapWidth) return false;
            GetNativeMovementStart(unit, out int startX, out int startY);
            if ((uint)startX >= MapWidth || (uint)startY >= MapWidth) return false;
            var tiles = GameTileManagerAPI.Instance;
            int start = tiles.GetTileId(startX, startY), target = tiles.GetTileId(x, y);
            if (!IsValidTileId(start) || !IsValidTileId(target)) return false;
            int startComponent = pathRegionGrid[start], targetComponent = pathRegionGrid[target];
            var pathing = GamePathingManagerAPI.Instance;
            if (startComponent == targetComponent || targetComponent <= 0 ||
                !pathing.CanUnitTypeUsePathConnectionClass((eChimps)unit->r_UnitChimp, PathConnectionClass.LadderClimb)) return false;
            Span<PathConnectionRecord> records = pathing.GetPathConnectionRecords();
            int bound = Math.Min(*(int*)nativePathManager, records.Length);
            if (!HasEnabledLadder(records, bound)) return false;

            int player = unit->r_ControllableForPlayerId;
            Span<int> testedComponents = stackalloc int[bound * 2];
            int componentCount = 0;
            for (int i = 1; i < bound; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (!IsEnabledLadder(record)) continue;
                for (int direction = 0; direction < 2; direction++)
                {
                    int component = direction == 0 ? record.r_PathComponentA : record.r_PathComponentB;
                    if (component <= 0 || component == targetComponent || testedComponents.Slice(0, componentCount).IndexOf(component) >= 0) continue;
                    int candidateX = direction == 0 ? record.r_EntryTilePositionX : record.r_ExitTilePositionX;
                    int candidateY = direction == 0 ? record.r_EntryTilePositionY : record.r_ExitTilePositionY;
                    bool shortPrefix = destinationPlan == null && Traversal.TryProbeShortManualMoatRoute(player, unit, candidateX, candidateY);
                    if (destinationPlan == null && !shortPrefix && wetSearch.Remaining <= 0)
                    {
                        cursorBudgetLimited = true;
                        continue;
                    }
                    testedComponents[componentCount++] = component;
                    var key = (player, component, targetComponent, mode);
                    if (destinationPlan != null || wetSearch.Components?.TryGetValue(key, out var continuation) != true)
                    {
                        int result = QueryGroupRegionPreservingState(player, component, targetComponent, mode, out bool portals);
                        continuation = (result, portals);
                        if (destinationPlan == null)
                            (wetSearch.Components ??= new Dictionary<(int, int, int, int), (int, bool)>()).Add(key, continuation);
                    }
                    int next = continuation.Next;
                    if (!continuation.Portals || next <= 0 || next == component ||
                        !TrySelectNativeLadder(records, bound, unit, component, next, out int slot, out bool forward) ||
                        !TryReadLiveLadder(records[slot], forward, player, component, next,
                            true, out int entryX, out int entryY, out int exitX, out int exitY, out int exitTile) ||
                        !IsMovementSurfaceAllowed(ResolveMovementSurface(unit), exitTile)) continue;

                    PlanScope prefix = null;
                    if (destinationPlan == null)
                    {
                        bool quick = candidateX == entryX && candidateY == entryY ? shortPrefix :
                            Traversal.TryProbeShortManualMoatRoute(player, unit, entryX, entryY);
                        if (!quick && !Traversal.TryProbeManualMoatLadderCursorRoute(player, unit, entryX, entryY, ref wetSearch.Remaining))
                        {
                            cursorBudgetLimited |= wetSearch.Remaining <= 0;
                            continue;
                        }
                    }
                    else
                    {
                        prefix = new PlanScope(id, entryX, entryY) { PlayerId = player, UnitGlobalId = unit->r_GlobalId,
                            IdentityBound = true, RouteStartX = startX, RouteStartY = startY, ExactRouteEndpoints = true };
                        if (!Traversal.TryPrepareShortManualMoatRoute(prefix, unit) &&
                            (remaining <= 0 || Traversal.ClassifyManualMoatRoute(prefix, unit, ref remaining, ref refreshed) !=
                            ManualRegionAdmission.Reachable)) continue;
                    }
                    if ((x != exitX || y != exitY) && !ProbeNativeManualPath(id, x, y, out _, false, exitX, exitY)) continue;
                    if (destinationPlan != null)
                        destinationPlan.WetLadder = new WetLadderRoute(prefix, component, next, slot, records[slot].r_RecordGlobalId);
                    return true;
                }
            }
            return false;
        }

        private static bool TrySelectNativeLadder(Span<PathConnectionRecord> records, int bound, GameUnit* unit,
            int component, int next, out int slot, out bool forward)
        {
            slot = 0;
            forward = false;
            int best = 1000;
            for (int i = 1; i < bound; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (!IsEnabledLadder(record)) continue;
                bool entersA = record.r_PathComponentA == component && record.r_PathComponentB == next;
                if (!entersA && (record.r_PathComponentB != component || record.r_PathComponentA != next)) continue;
                int x = entersA ? record.r_EntryTilePositionX : record.r_ExitTilePositionX;
                int y = entersA ? record.r_EntryTilePositionY : record.r_ExitTilePositionY;
                // DF720 uses the maximum axis distance computed by 79C0, from Current, even if 196280 uses Next2.
                int score = Math.Max(Math.Abs(unit->r_CurrentTilePositionX - x), Math.Abs(unit->r_CurrentTilePositionY - y)) +
                    8 * record.r_RegisteredUnitCount;
                if (score >= best) continue;
                best = score;
                slot = i;
                forward = entersA;
            }
            return slot != 0;
        }

        private bool TryReadLiveLadder(in PathConnectionRecord record, bool forward, int player, int source, int next,
            bool useRecordEntrance, out int entryX, out int entryY, out int exitX, out int exitY, out int exitTile)
        {
            entryX = forward ? record.r_EntryTilePositionX : record.r_ExitTilePositionX;
            entryY = forward ? record.r_EntryTilePositionY : record.r_ExitTilePositionY;
            exitX = forward ? record.r_ExitTilePositionX : record.r_EntryTilePositionX;
            exitY = forward ? record.r_ExitTilePositionY : record.r_EntryTilePositionY;
            int entryTile = forward ? record.r_EntryTileId : record.r_ExitTileId;
            exitTile = forward ? record.r_ExitTileId : record.r_EntryTileId;
            if (record.r_RegisteredUnitCount >= NativePortalRegistrationCapacity ||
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

        private bool MatchesWetLadderChoice(GameUnit* unit, WetLadderRoute route)
        {
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            int bound = Math.Min(*(int*)nativePathManager, records.Length);
            return TrySelectNativeLadder(records, bound, unit, route.Component, route.Next, out int slot, out bool forward) &&
                slot == route.Slot && records[slot].r_RecordGlobalId == route.RecordIdentity &&
                TryReadLiveLadder(records[slot], forward, route.Prefix.PlayerId, route.Component, route.Next,
                    true, out int entryX, out int entryY, out _, out _, out _) &&
                entryX == route.Prefix.TargetX && entryY == route.Prefix.TargetY;
        }

        private bool CanProbeLadderAfterRejectedClimb(GameUnit* unit, int destination,
            ref Dictionary<(int Source, int Mode), bool> ladderStarts)
        {
            int mode = unchecked((short)unit->r_PathConnectionMode);
            int start = unchecked((int)unit->r_CurrentPositionTileId);
            if (!IncludesLadders(mode) || nativePathManager == IntPtr.Zero || *(int*)nativePathManager <= 1 ||
                !IsValidTileId(start) || !IsValidTileId(destination) || IsCompletedMoatTile(start)) return false;
            int source = pathRegionGrid[start], target = pathRegionGrid[destination];
            if (source <= 0 || target <= 0 || source == target) return false;
            var key = (source, mode);
            if (ladderStarts?.TryGetValue(key, out bool cached) == true) return cached;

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
            return possible;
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

            var pathing = GamePathingManagerAPI.Instance;
            for (int i = 1; i < records.Length; i++)
            {
                ref readonly PathConnectionRecord record = ref records[i];
                if (record.r_IsActive != 1 || record.r_IsEnabledOrOpen == 0 || record.r_PathComponentC <= 0 ||
                    (record.r_PathComponentA != probe.Next && record.r_PathComponentB != probe.Next)) continue;
                if (record.r_ConnectionClass < PathConnectionClass.LadderClimb ||
                    record.r_ConnectionClass > PathConnectionClass.Connection6) return false;
                if (!pathing.CanUnitTypeUsePathConnectionClass(unitType, record.r_ConnectionClass)) continue;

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
