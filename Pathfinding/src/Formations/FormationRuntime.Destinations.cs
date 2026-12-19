using BepInEx.Configuration;
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using R3;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Backends.NativeX64;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Input;
using SHCDESE.EventAPI.Network;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class FormationRuntime
    {
        private bool Matches(
            ActiveFormationCommand command,
            IntPtr manager,
            int targetX,
            int targetY) =>
            command != null && manager == nativePathManager &&
            command.TargetX == targetX && command.TargetY == targetY;

        private bool TryTakeDestination(
            ActiveFormationCommand command,
            out NativeDestination destination)
        {
            lock (stateSync)
            {
                if (!ReferenceEquals(activeCommand, command) ||
                    command.Cursor < 0 || command.Cursor >= command.Destinations.Length)
                {
                    destination = default;
                    return false;
                }
                destination = command.Destinations[command.Cursor++];
                return true;
            }
        }

        private NativeDestination[] ResolveFrozenSlots(FormationOrderPacket packet, FormationUnit[] units)
        {
            if (!packet.ContainsSurvivors(units, true)) return Array.Empty<NativeDestination>();
            int x = packet.TargetX, y = packet.TargetY;
            var api = GameTileManagerAPI.Instance;
            var original = new FormationPoint[units.Length];
            int member = 0;
            for (int i = 0; i < packet.UnitCount; i++)
            {
                int tile = packet.Tile(i);
                if (tile == FormationOrderPacket.Excluded) continue;
                if (!api.IsValidTileId(tile)) return Array.Empty<NativeDestination>();
                var point = api.GetTileVectorFromId(tile);
                if (!api.IsTileInsideMapBounds(point.X, point.Y) || api.GetTileId(point.X, point.Y) != tile)
                    return Array.Empty<NativeDestination>();
                if (member < units.Length && units[member].UnitId == packet.Id(i))
                    original[member++] = new FormationPoint(point.X - x, point.Y - y, 0, 0);
            }
            if (member != units.Length) return Array.Empty<NativeDestination>();
            bool assassins = IsAssassinOnly(units);
            Func<int, bool> surface = assassins ? commandRuntime.CreateTargetSurfaceFilter(x, y) : null;
            // Use the original count so a casualty cannot shrink the shared search area.
            int budget = Math.Min(Math.Max(MaximumPreviewCandidates, packet.UnitCount + 1), Math.Max(256, packet.UnitCount * 16));
            var candidates = CaptureReachableCandidates(x, y, budget, assassins && surface == null, original, surface);
            if (candidates.Count == 0) return Array.Empty<NativeDestination>();
            var points = new FormationPoint[candidates.Count];
            var ids = new int[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
            {
                ids[i] = candidates[i].TileId;
                points[i] = new FormationPoint(candidates[i].X, candidates[i].Y, 0, 0);
            }
            var choices = FormationPlacementModel.SelectCandidates(x, y, original, points, ids, preserveOriginals: true);
            if (choices.Length != units.Length) return Array.Empty<NativeDestination>();
            var result = new NativeDestination[units.Length];
            for (int i = 0; i < units.Length; i++)
            {
                var slot = candidates[choices[i]];
                result[i] = new NativeDestination(slot.TileId, slot.X, slot.Y, units[i].Role);
            }
            return result;
        }

        private NativeDestination[] BuildManagedDestinations(
            int anchorX,
            int anchorY,
            FormationKind kind,
            int density,
            int direction,
            int rows,
            RangedPlacementMode placementMode,
            FormationUnit[] units,
            bool explicitDirection,
            out FormationDirectionIndicator directionIndicator)
        {
            directionIndicator = FormationDirectionIndicator.Hidden;
            // G18/FOR-01, option A (13.12.2026): slots of a structure target follow the target component like
            // Vanilla (crest, stairs or deck, ground behind). Only an all-Assassin selection keeps the clicked
            // surface class: its Assassin ground rule (no wall/elevated slot, E0970) would otherwise reject every
            // slot including the admitted target. Preview and execution derive this from anchor and selection.
            bool assassinGroup = IsAssassinOnly(units);
            Func<int, bool> surface = assassinGroup ? commandRuntime.CreateTargetSurfaceFilter(anchorX, anchorY) : null;
            bool assassinOnly = surface == null && assassinGroup;
            List<FormationPoint> slots;
            NativeDestination[] snapped;
            if (kind == FormationKind.Vanilla)
            {
                snapped = CaptureVanillaDestinations(
                    anchorX, anchorY, units.Length, density, assassinOnly, surface);
                if (snapped.Length == 0) return Array.Empty<NativeDestination>();
                if (snapped.Length < units.Length)
                {
                    var repeated = new NativeDestination[units.Length];
                    for (int i = 0; i < repeated.Length; i++) repeated[i] = snapped[i % snapped.Length];
                    Shared.DevDiag.Count("manual.slots.shortage");
                    snapped = repeated;
                }
                slots = BuildVanillaSlotMetadata(
                    anchorX, anchorY, snapped, direction);
            }
            else
            {
                slots = FormationModel.BuildRelativeSlots(
                    kind, units.Length, rows, density, direction);
                // Command capacity is independent of sprite identities. Retain the
                // previous search budget for small groups; larger groups need slots too.
                List<NativeDestination> candidates = CaptureReachableCandidates(
                    anchorX, anchorY, Math.Min(Math.Max(MaximumPreviewCandidates, units.Length + 1),
                        Math.Max(256, units.Length * 16)), assassinOnly, slots, surface);
                if (candidates.Count == 0)
                    return Array.Empty<NativeDestination>();
                snapped = SnapSlots(anchorX, anchorY, slots, candidates);
            }
            directionIndicator = BuildDirectionIndicator(
                slots, snapped, direction, explicitDirection);
            int[] assignment = FormationModel.AssignSlotsByRole(
                units, slots, placementMode, kind);
            var result = new NativeDestination[units.Length];
            for (int unitIndex = 0; unitIndex < result.Length; unitIndex++)
            {
                int slotIndex = assignment[unitIndex];
                NativeDestination tile = snapped[slotIndex];
                result[unitIndex] = new NativeDestination(
                    tile.TileId,
                    tile.X,
                    tile.Y,
                    units[unitIndex].Role);
            }
            return result;
        }

        private static FormationDirectionIndicator BuildDirectionIndicator(
            IReadOnlyList<FormationPoint> slots,
            IReadOnlyList<NativeDestination> snapped,
            int directionSector,
            bool explicitDirection)
        {
            int count = Math.Min(slots?.Count ?? 0, snapped?.Count ?? 0);
            if (count == 0)
                return FormationDirectionIndicator.Hidden;
            int frontRank = int.MaxValue;
            for (int index = 0; index < count; index++)
                frontRank = Math.Min(frontRank, slots[index].Rank);
            long totalX = 0;
            long totalY = 0;
            int frontCount = 0;
            for (int index = 0; index < count; index++)
            {
                if (slots[index].Rank != frontRank)
                    continue;
                totalX += snapped[index].X;
                totalY += snapped[index].Y;
                frontCount++;
            }
            if (frontCount == 0)
                return FormationDirectionIndicator.Hidden;
            int centerX = (int)Math.Round((double)totalX / frontCount);
            int centerY = (int)Math.Round((double)totalY / frontCount);
            FormationModel.GetForwardVector(
                directionSector, out int forwardX, out int forwardY);
            return new FormationDirectionIndicator(
                true,
                centerX + forwardX,
                centerY + forwardY,
                centerX + forwardX * 4,
                centerY + forwardY * 4,
                explicitDirection);
        }

        private NativeDestination[] CaptureVanillaDestinations(
            int anchorX,
            int anchorY,
            int requiredCount,
            int density,
            bool assassinOnly,
            Func<int, bool> surface)
        {
            // Friendly water can be a valid order anchor without a native dry component.
            // No geometry preference in that case. The common planner owns water slots.
            if ((uint)anchorX >= MapWidth || (uint)anchorY >= MapWidth || movementTargetAvailability == null ||
                movementTargetAvailability[anchorY * MapWidth + anchorX] == 0) return Array.Empty<NativeDestination>();
            int tile = GameTileManagerAPI.Instance.GetTileId(anchorX, anchorY);
            Span<ushort> components = GameTileManagerAPI.Instance.TileManager.PathConnectionGrid;
            if ((uint)tile >= (uint)components.Length || components[tile] == 0) return Array.Empty<NativeDestination>();
            return CaptureGroundSlots(anchorX, anchorY, requiredCount, density, assassinOnly, movementTargetAvailability, surface);
        }

        // surface (G18): optional native-tile filter; the search neither enters nor assigns a tile it
        // rejects. The anchor is the proven target and is never filtered.
        internal static NativeDestination[] CaptureGroundSlots(int anchorX, int anchorY, int requiredCount,
            int density, bool assassinOnly, byte* movementTargetAvailability, Func<int, bool> surface = null,
            int inspectionLimit = int.MaxValue, Func<int, int, int, bool> edge = null)
        {
            GameTileManagerView tileManager = GameTileManagerAPI.Instance.TileManager ??
                throw new InvalidOperationException("Native tile manager is unavailable.");
            Span<byte> edges = tileManager.PathEdgeMaskGrid;
            Span<ushort> components = tileManager.PathConnectionGrid;
            Span<int> logic = tileManager.LogicGrid;
            if ((uint)anchorX >= MapWidth || (uint)anchorY >= MapWidth ||
                movementTargetAvailability == null ||
                movementTargetAvailability[anchorY * MapWidth + anchorX] == 0)
            {
                throw new InvalidOperationException(
                    "The Vanilla formation anchor is not pathable.");
            }
            int anchorTile = GameTileManagerAPI.Instance.GetTileId(anchorX, anchorY);
            if (!APIShared.IndexBounds.IsValidIndex(anchorTile, components.Length) ||
                !APIShared.IndexBounds.IsValidIndex(anchorTile, edges.Length) || components[anchorTile] == 0)
            {
                throw new InvalidOperationException(
                    "The Vanilla formation anchor is not pathable.");
            }

            int normalizedDensity = FormationModel.NormalizeDensity(density);
            int capacity = Math.Min(components.Length, MapWidth * MapWidth);
            bool[] visited = RentVisited(capacity);
            Queue<VanillaSearchNode> queue = vanillaQueueScratch;
            vanillaQueueScratch = null;
            try
            {
                if (queue == null) queue = new Queue<VanillaSearchNode>();
                var result = new List<NativeDestination>(requiredCount);
                ushort component = components[anchorTile];
                visited[anchorTile] = true;
                queue.Enqueue(new VanillaSearchNode(anchorTile, anchorX, anchorY, 1));
                int inspected = 0;
                while (queue.Count != 0 &&
                       inspected < Math.Min(inspectionLimit, Math.Max(MaximumVanillaSelectorCandidates,
                           Math.Min(requiredCount, MaximumUnitCount) + 1)) &&
                       result.Count < requiredCount)
                {
                    VanillaSearchNode current = queue.Dequeue();
                    inspected++;
                    int logicFlags = (uint)current.TileId < (uint)logic.Length
                        ? logic[current.TileId]
                        : 0x10000100;
                    if (movementTargetAvailability[current.Y * MapWidth + current.X] != 0 &&
                        FormationModel.IsNativeVanillaSlotCandidate(
                            current.X - anchorX,
                            current.Y - anchorY,
                            current.PathDistance,
                            logicFlags,
                            normalizedDensity,
                            assassinOnly))
                    {
                        result.Add(new NativeDestination(
                            current.TileId, current.X, current.Y, FormationRole.Neutral));
                    }

                    byte mask = edges[current.TileId];
                    TryEnqueueVanillaCandidate(current.X - 1, current.Y, 0x40, mask,
                        current.PathDistance + 1, component, edges, components, visited, queue, surface, edge, current, 6);
                    TryEnqueueVanillaCandidate(current.X + 1, current.Y, 0x04, mask,
                        current.PathDistance + 1, component, edges, components, visited, queue, surface, edge, current, 2);
                    TryEnqueueVanillaCandidate(current.X, current.Y - 1, 0x01, mask,
                        current.PathDistance + 1, component, edges, components, visited, queue, surface, edge, current, 0);
                    TryEnqueueVanillaCandidate(current.X - 1, current.Y - 1, 0x80, mask,
                        current.PathDistance + 2, component, edges, components, visited, queue, surface, edge, current, 7);
                    TryEnqueueVanillaCandidate(current.X + 1, current.Y - 1, 0x02, mask,
                        current.PathDistance + 2, component, edges, components, visited, queue, surface, edge, current, 1);
                    TryEnqueueVanillaCandidate(current.X, current.Y + 1, 0x10, mask,
                        current.PathDistance + 1, component, edges, components, visited, queue, surface, edge, current, 4);
                    TryEnqueueVanillaCandidate(current.X - 1, current.Y + 1, 0x20, mask,
                        current.PathDistance + 2, component, edges, components, visited, queue, surface, edge, current, 5);
                    TryEnqueueVanillaCandidate(current.X + 1, current.Y + 1, 0x08, mask,
                        current.PathDistance + 2, component, edges, components, visited, queue, surface, edge, current, 3);
                }
                Shared.DevDiag.Count("manual.slots.inspected", inspected);
                Shared.DevDiag.Count("manual.slots.available", result.Count);
                return result.ToArray();
            }
            finally
            {
                if (queue != null) { queue.Clear(); vanillaQueueScratch = queue; }
                ReturnVisited(visited);
            }
        }

        [ThreadStatic] private static Queue<VanillaSearchNode> vanillaQueueScratch;

        // Direction d of the native edge byte (bit 1 << d), as in CaptureGroundSlots and the packed routes.
        private static readonly int[] SlotStepX = { 0, 1, 1, 1, 0, -1, -1, -1 }, SlotStepY = { -1, -1, 0, 1, 1, 1, 0, -1 };

        // G18: dry suffixes anchor -> slot over the same native edges, component and surface filter as
        // CaptureGroundSlots (FIFO, fewest steps). One search per command serves every route-bound
        // member; each suffix is audited live before use (TryExtendManualMoatRoute). A slot outside the
        // anchor's component or behind the filter is never reached and gets no suffix.
        internal static Dictionary<int, byte[]> TraceGroundSlotSuffixes(int anchorX, int anchorY,
            ICollection<int> slotTiles, Func<int, bool> surface = null)
        {
            var result = new Dictionary<int, byte[]>();
            GameTileManagerView tileManager = GameTileManagerAPI.Instance.TileManager;
            if (slotTiles == null || slotTiles.Count == 0 || tileManager == null ||
                (uint)anchorX >= MapWidth || (uint)anchorY >= MapWidth) return result;
            Span<byte> edges = tileManager.PathEdgeMaskGrid;
            Span<ushort> components = tileManager.PathConnectionGrid;
            int anchorTile = GameTileManagerAPI.Instance.GetTileId(anchorX, anchorY);
            if (!APIShared.IndexBounds.IsValidIndex(anchorTile, components.Length) ||
                !APIShared.IndexBounds.IsValidIndex(anchorTile, edges.Length) || components[anchorTile] == 0) return result;
            ushort component = components[anchorTile];
            var wanted = new HashSet<int>(slotTiles);
            wanted.Remove(anchorTile);
            // Parent -1: the anchor; -2: visited but rejected by the surface filter (never a slot).
            var parents = new Dictionary<int, (int Parent, byte Direction)> { [anchorTile] = (-1, 0) };
            var queue = new Queue<(int Tile, int X, int Y)>();
            queue.Enqueue((anchorTile, anchorX, anchorY));
            while (queue.Count != 0 && wanted.Count != 0)
            {
                (int tile, int x, int y) = queue.Dequeue();
                byte mask = edges[tile];
                for (int direction = 0; direction < 8; direction++)
                {
                    if ((mask & (1 << direction)) == 0) continue;
                    int nx = x + SlotStepX[direction], ny = y + SlotStepY[direction];
                    if ((uint)nx >= MapWidth || (uint)ny >= MapWidth) continue;
                    int next = GameTileManagerAPI.Instance.GetTileId(nx, ny);
                    if (!APIShared.IndexBounds.IsValidIndex(next, components.Length) ||
                        !APIShared.IndexBounds.IsValidIndex(next, edges.Length) ||
                        components[next] != component || parents.ContainsKey(next)) continue;
                    if (surface != null && !surface(next)) { parents[next] = (-2, 0); continue; }
                    parents[next] = (tile, (byte)direction);
                    wanted.Remove(next);
                    queue.Enqueue((next, nx, ny));
                }
            }
            foreach (int slot in slotTiles)
            {
                if (result.ContainsKey(slot) || !parents.TryGetValue(slot, out var link) || link.Parent < -1) continue;
                int length = 0;
                for (int node = slot; parents[node].Parent >= 0; node = parents[node].Parent) length++;
                var suffix = new byte[length];
                for (int node = slot, at = length - 1; at >= 0; node = parents[node].Parent, at--)
                    suffix[at] = parents[node].Direction;
                result.Add(slot, suffix);
            }
            return result;
        }

        private static List<FormationPoint> BuildVanillaSlotMetadata(
            int anchorX,
            int anchorY,
            IReadOnlyList<NativeDestination> destinations,
            int directionSector)
        {
            var relative = new List<FormationPoint>(destinations.Count);
            for (int index = 0; index < destinations.Count; index++)
            {
                int localX = destinations[index].X - anchorX;
                int localY = destinations[index].Y - anchorY;
                relative.Add(new FormationPoint(localX, localY, 0, 0));
            }
            return FormationModel.OrientNativeSlots(relative, directionSector);
        }

        private static void TryEnqueueVanillaCandidate(
            int x,
            int y,
            byte requiredMask,
            byte sourceMask,
            int pathDistance,
            ushort component,
            Span<byte> edges,
            Span<ushort> components,
            bool[] visited,
            Queue<VanillaSearchNode> queue,
            Func<int, bool> surface,
            Func<int, int, int, bool> edge,
            VanillaSearchNode source,
            int direction)
        {
            if ((sourceMask & requiredMask) == 0 ||
                (uint)x >= MapWidth || (uint)y >= MapWidth)
                return;
            int tileId = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!APIShared.IndexBounds.IsValidIndex(tileId, visited.Length) || visited[tileId] ||
                !APIShared.IndexBounds.IsValidIndex(tileId, edges.Length) || components[tileId] != component)
                return;
            if (edge != null && !edge(source.Y * MapWidth + source.X, y * MapWidth + x, direction)) return;
            visited[tileId] = true; // A tile filter applies to every incoming edge.
            if (surface != null && !surface(tileId)) return;
            queue.Enqueue(new VanillaSearchNode(tileId, x, y, pathDistance));
        }

        private static NativeDestination[] SnapSlots(
            int anchorX,
            int anchorY,
            IReadOnlyList<FormationPoint> slots,
            IReadOnlyList<NativeDestination> candidates)
        {
            var points = new FormationPoint[candidates.Count];
            var tileIds = new int[candidates.Count];
            for (int index = 0; index < candidates.Count; index++)
            {
                points[index] = new FormationPoint(candidates[index].X, candidates[index].Y, 0, 0);
                tileIds[index] = candidates[index].TileId;
            }
            int[] selected = FormationPlacementModel.SelectCandidates(anchorX, anchorY, slots, points, tileIds);
            var result = new NativeDestination[slots.Count];
            for (int index = 0; index < slots.Count; index++) result[index] = candidates[selected[index]];
            return result;
        }

        private List<NativeDestination> CaptureReachableCandidates(
            int anchorX,
            int anchorY,
            int requestedCount,
            bool assassinOnly, IReadOnlyList<FormationPoint> desiredSlots, Func<int, bool> surface = null)
        {
            GameTileManagerView tileManager = GameTileManagerAPI.Instance.TileManager ??
                throw new InvalidOperationException("Native tile manager is unavailable.");
            Span<byte> edges = tileManager.PathEdgeMaskGrid;
            Span<ushort> components = tileManager.PathConnectionGrid;
            Span<int> logic = tileManager.LogicGrid;
            int anchorTile = GameTileManagerAPI.Instance.GetTileId(anchorX, anchorY);
            if ((uint)anchorX >= MapWidth || (uint)anchorY >= MapWidth ||
                movementTargetAvailability == null ||
                movementTargetAvailability[anchorY * MapWidth + anchorX] == 0 ||
                !APIShared.IndexBounds.IsValidIndex(anchorTile, components.Length) ||
                !APIShared.IndexBounds.IsValidIndex(anchorTile, edges.Length) || components[anchorTile] == 0)
                return new List<NativeDestination>();

            int capacity = Math.Min(components.Length, MapWidth * MapWidth);
            bool[] visited = RentVisited(capacity);
            try
            {
                var queue = new Queue<NativeDestination>();
                var result = new List<NativeDestination>(requestedCount);
                ushort component = components[anchorTile];
                var pending = new HashSet<int>();
                foreach (FormationPoint slot in FormationPlacementModel.EnumerateReachabilityProbes(desiredSlots))
                {
                    int x = anchorX + slot.X, y = anchorY + slot.Y;
                    if ((uint)x >= MapWidth || (uint)y >= MapWidth ||
                        movementTargetAvailability[y * MapWidth + x] == 0) continue;
                    int tile = GameTileManagerAPI.Instance.GetTileId(x, y);
                    if ((uint)tile < (uint)capacity && APIShared.IndexBounds.IsValidIndex(tile, edges.Length) &&
                        components[tile] == component && (!assassinOnly ||
                        (APIShared.IndexBounds.IsValidIndex(tile, logic.Length) && (logic[tile] & 0x10000100) == 0)) &&
                        (surface == null || surface(tile)))
                        pending.Add(tile);
                }
                visited[anchorTile] = true;
                queue.Enqueue(new NativeDestination(
                    anchorTile, anchorX, anchorY, FormationRole.Neutral));
                int examined = 0;
                while (queue.Count != 0 && examined++ < MaximumVanillaSelectorCandidates &&
                    (result.Count < requestedCount || pending.Count != 0))
                {
                    NativeDestination current = queue.Dequeue();
                    bool available = movementTargetAvailability[
                        current.Y * MapWidth + current.X] != 0;
                    bool assassinAllowed = !assassinOnly ||
                        ((uint)current.TileId < (uint)logic.Length &&
                         (logic[current.TileId] & 0x10000100) == 0);
                    bool desired = pending.Remove(current.TileId);
                    if (available && assassinAllowed && (result.Count < requestedCount || desired))
                        result.Add(current);
                    byte mask = edges[current.TileId];
                    TryEnqueueCandidate(current.X - 1, current.Y, 0x40, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X + 1, current.Y, 0x04, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X, current.Y - 1, 0x01, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X - 1, current.Y - 1, 0x80, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X + 1, current.Y - 1, 0x02, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X, current.Y + 1, 0x10, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X - 1, current.Y + 1, 0x20, mask,
                        component, edges, components, visited, queue, surface);
                    TryEnqueueCandidate(current.X + 1, current.Y + 1, 0x08, mask,
                        component, edges, components, visited, queue, surface);
                }
                return result;
            }
            finally { ReturnVisited(visited); }
        }

        // Preview rebuilds run repeatedly while a formation is dragged; reuse the large visited
        // array instead of allocating it per build. Only an array of exactly the requested
        // length is reused, so every visited.Length bound check is unchanged. A nested or
        // failed build simply allocates its own array.
        [ThreadStatic] private static bool[] visitedScratch;

        private static bool[] RentVisited(int capacity)
        {
            bool[] buffer = visitedScratch;
            visitedScratch = null;
            if (buffer == null || buffer.Length != capacity)
                return new bool[capacity];
            Array.Clear(buffer, 0, buffer.Length);
            return buffer;
        }

        private static void ReturnVisited(bool[] buffer) => visitedScratch = buffer;

        private static bool IsAssassinOnly(IReadOnlyList<FormationUnit> units)
        {
            if (units == null || units.Count == 0)
                return false;
            for (int index = 0; index < units.Count; index++)
            {
                if (units[index].UnitType != (int)eChimps.CHIMP_TYPE_ARAB_ASSASIN)
                    return false;
            }
            return true;
        }

        private static void TryEnqueueCandidate(
            int x,
            int y,
            byte requiredMask,
            byte sourceMask,
            ushort component,
            Span<byte> edges,
            Span<ushort> components,
            bool[] visited,
            Queue<NativeDestination> queue,
            Func<int, bool> surface)
        {
            if ((sourceMask & requiredMask) == 0 ||
                (uint)x >= MapWidth || (uint)y >= MapWidth)
                return;
            int tileId = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!APIShared.IndexBounds.IsValidIndex(tileId, visited.Length) || visited[tileId] ||
                !APIShared.IndexBounds.IsValidIndex(tileId, edges.Length) ||
                components[tileId] != component)
                return;
            visited[tileId] = true; // Also for a filtered tile: the filter depends on the tile only.
            if (surface != null && !surface(tileId)) return;
            queue.Enqueue(new NativeDestination(
                tileId, x, y, FormationRole.Neutral));
        }

        private FormationUnit[] CaptureOrderedGroupUnits(int tribeId)
        {
            if (tribeId <= 0 || tribeId >= MaximumTribeCount)
                return Array.Empty<FormationUnit>();
            byte* tribe = (byte*)nativeTribeManager.ToPointer() + tribeId * TribeRecordSize;
            int count = *(ushort*)(tribe + TribeUnitCountOffset);
            if (count <= 0 || count > MaximumUnitCount)
                return Array.Empty<FormationUnit>();

            int owner = ReadFormationTribe(tribeId).Player;
            if (owner <= 0) return Array.Empty<FormationUnit>();
            var result = new List<FormationUnit>(count);
            for (int ordinal = 0; ordinal < count; ordinal++)
            {
                int unitId = getGroupUnitId(nativeTribeManager, tribeId, ordinal);
                if (unitId <= 0 ||
                    !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                    unit->r_TribeId != tribeId)
                    continue;
                if (unit->r_ControllableForPlayerId != owner) return Array.Empty<FormationUnit>();
                int unitType = (int)unit->r_UnitChimp;
                result.Add(new FormationUnit(
                    unitId, unit->r_GlobalId, unitType, Classify((eChimps)unitType)));
            }
            result.Sort((left, right) => left.UnitId.CompareTo(right.UnitId));
            return result.ToArray();
        }

        private static ulong ComputePlanHash(
            IReadOnlyList<FormationUnit> units,
            IReadOnlyList<NativeDestination> destinations,
            RangedPlacementMode placementMode, int rows)
        {
            int count = Math.Min(units?.Count ?? 0, destinations?.Count ?? 0);
            ulong hash = FormationPlanHash.Begin(count, placementMode, rows);
            for (int index = 0; index < count; index++)
            {
                FormationUnit unit = units[index];
                NativeDestination destination = destinations[index];
                FormationPlanHash.AddEntry(
                    ref hash,
                    unit.UnitId,
                    unit.GlobalId,
                    destination.X,
                    destination.Y,
                    destination.Role);
            }
            return hash;
        }

        private static ulong ComputeSelectionHash(IReadOnlyList<FormationUnit> units)
        {
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < units.Count; i++)
            {
                hash = unchecked((hash ^ (uint)units[i].UnitId) * 1099511628211UL);
                hash = unchecked((hash ^ units[i].GlobalId) * 1099511628211UL);
            }
            return hash == 0 ? 1UL : hash;
        }

        private static ulong ComputeSelectionHash(IReadOnlyList<SelectionIdentity> units)
        {
            // CaptureOrderedGroupUnits uses ascending native IDs as its stable order.
            var ordered = new SelectionIdentity[units.Count];
            for (int i = 0; i < units.Count; i++) ordered[i] = units[i];
            Array.Sort(ordered, (a, b) => a.UnitId.CompareTo(b.UnitId));
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < ordered.Length; i++)
            {
                hash = unchecked((hash ^ (uint)ordered[i].UnitId) * 1099511628211UL);
                hash = unchecked((hash ^ ordered[i].GlobalId) * 1099511628211UL);
            }
            return hash == 0 ? 1UL : hash;
        }

        private static ulong CombineAdmissionPlanHash(ulong plan, ulong selection,
            FormationUnit[] selected, FormationUnit[] movers)
        {
            ulong hash = unchecked((plan ^ selection) * 1099511628211UL);
            int cursor = 0;
            foreach (FormationUnit unit in selected)
            {
                bool admitted = cursor < movers.Length && movers[cursor].UnitId == unit.UnitId;
                if (admitted) cursor++;
                hash = unchecked((hash ^ (admitted ? 1UL : 0UL)) * 1099511628211UL);
            }
            return hash;
        }

        private static FormationRole Classify(eChimps type)
        {
            switch (type)
            {
                case eChimps.CHIMP_TYPE_SPEARMAN:
                case eChimps.CHIMP_TYPE_PIKEMAN:
                case eChimps.CHIMP_TYPE_MACEMAN:
                case eChimps.CHIMP_TYPE_SWORDSMAN:
                case eChimps.CHIMP_TYPE_KNIGHT:
                case eChimps.CHIMP_TYPE_MONK:
                case eChimps.CHIMP_TYPE_LORD:
                case eChimps.CHIMP_TYPE_WAR_DOG:
                case eChimps.CHIMP_TYPE_ARAB_SLAVE:
                case eChimps.CHIMP_TYPE_ARAB_ASSASIN:
                case eChimps.CHIMP_TYPE_ARAB_HORSEMAN:
                case eChimps.CHIMP_TYPE_ARAB_SWORDSMAN:
                case eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER:
                case eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH:
                case eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL:
                    return FormationRole.Front;

                case eChimps.CHIMP_TYPE_HEALER:
                case eChimps.CHIMP_TYPE_BEDOUIN_HEALER:
                case eChimps.CHIMP_TYPE_PORTABLE_SHIELD:
                    return FormationRole.Protected;

                case eChimps.CHIMP_TYPE_ARCHER:
                case eChimps.CHIMP_TYPE_ARCHER_debug:
                case eChimps.CHIMP_TYPE_XBOWMAN:
                case eChimps.CHIMP_TYPE_ARAB_BOW:
                case eChimps.CHIMP_TYPE_ARAB_SLINGER:
                case eChimps.CHIMP_TYPE_ARAB_GRENADIER:
                case eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER:
                case eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER:
                case eChimps.CHIMP_TYPE_CATAPULT:
                case eChimps.CHIMP_TYPE_TREBUCHET:
                case eChimps.CHIMP_TYPE_MANGONEL:
                case eChimps.CHIMP_TYPE_BALLISTA:
                case eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                case eChimps.CHIMP_TYPE_SIEGE_TOWER:
                case eChimps.CHIMP_TYPE_BATTERING_RAM:
                case eChimps.CHIMP_TYPE_ENGINEER:
                case eChimps.CHIMP_TYPE_LADDERMAN:
                case eChimps.CHIMP_TYPE_TUNNELER:
                case eChimps.CHIMP_TYPE_FIREMAN:
                case eChimps.CHIMP_TYPE_BEDOUIN_SAPPER:
                case eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER:
                    return FormationRole.Rear;

                default:
                    return FormationRole.Neutral;
            }
        }

        internal readonly struct NativeDestination
        {
            internal NativeDestination(
                int tileId, int x, int y, FormationRole role)
            {
                TileId = tileId;
                X = x;
                Y = y;
                Role = role;
            }

            internal int TileId { get; }
            internal int X { get; }
            internal int Y { get; }
            internal FormationRole Role { get; }
        }

        private readonly struct VanillaSearchNode
        {
            internal VanillaSearchNode(
                int tileId, int x, int y, int pathDistance)
            {
                TileId = tileId;
                X = x;
                Y = y;
                PathDistance = pathDistance;
            }

            internal int TileId { get; }
            internal int X { get; }
            internal int Y { get; }
            internal int PathDistance { get; }
        }
    }
}
