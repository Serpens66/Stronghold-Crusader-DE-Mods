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

            // 18E1E0 checks a portal but asks F4930 for the final tile. F4930's dry region
            // gate excludes ladders. 196280 builds the route to DF720's chosen endpoint,
            // crosses the portal, then replans from its other side. Probe those tile legs
            // without calling F4630, which registers a real unit with the portal.
            Span<bool> visited = stackalloc bool[bound];
            visited.Clear();
            var surface = ResolveMovementSurface(unit);
            int player = unit->r_ControllableForPlayerId;
            while (TryReadProbedLadder(manager, records, bound, player, probe, out int index,
                out int entryX, out int entryY, out int exitX, out int exitY, out int exitTile))
            {
                if (visited[index] || !IsMovementSurfaceAllowed(surface, exitTile) ||
                    !RunNativeProbeSegment(manager, unitId, entryX, entryY, false)) return false;
                visited[index] = true;
                unit->r_CurrentTilePositionX = (ushort)exitX;
                unit->r_CurrentTilePositionY = (ushort)exitY;
                unit->r_CurrentPositionTileId = (uint)exitTile;
                if (RunLadderProbeSegment(manager, unit, unitId, x, y, mode, exitTile, destination, out probe))
                {
                    usedLadder = true;
                    return true;
                }
            }
            return false;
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
            ref readonly PathConnectionRecord selected = ref records[index];
            // F4630 has 50 registration entries per portal. The probe never reserves one.
            if (selected.r_RegisteredUnitCount >= NativePortalRegistrationCapacity ||
                (selected.r_OwnerOrAccessPlayerId != player &&
                 !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(player, selected.r_OwnerOrAccessPlayerId)) ||
                !APIShared.UnitAccess.TryGetById(selected.r_UnitId, out GameUnit* ladder, out _) || ladder == null ||
                !APIShared.UnitAccess.IsReallyAlive(ladder) || ladder->r_GlobalId != selected.r_SubjectGlobalId ||
                ladder->r_AIState != NativeInstalledLadderState) return false;
            exitTile = forward ? selected.r_ExitTileId : selected.r_EntryTileId;
            exitX = forward ? selected.r_ExitTilePositionX : selected.r_EntryTilePositionX;
            exitY = forward ? selected.r_ExitTilePositionY : selected.r_EntryTilePositionY;
            return IsValidTileId(exitTile) && pathRegionGrid[exitTile] == probe.Next && (uint)exitX < MapWidth &&
                (uint)exitY < MapWidth && tiles.GetTileId(exitX, exitY) == exitTile;
        }
    }
}
