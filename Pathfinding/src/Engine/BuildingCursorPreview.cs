using System;
using System.Collections.Generic;
using SHCDESE.API;
using Pathfinding.UnitCommands;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;

namespace Pathfinding.Engine
{
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        private int* buildingPreviewLeftState;
        private byte* buildingPreviewRightUp;
        private readonly List<int> buildingPreviewCandidates = new List<int>();
        private readonly List<int> buildingPreviewRoots = new List<int>();
        private BuildingCursorSearch buildingPreviewSearch;
        private FastTraversalCache buildingPreviewTerrain;
        private CursorTopology buildingPreviewTopology;
        private int buildingPreviewPlayer, buildingPreviewBuilding;
        private uint buildingPreviewGlobal;
        private long buildingPreviewRules, buildingPreviewTerrainRevision, buildingPreviewRun;
        private ulong buildingPreviewAccess;

        private void InstallBuildingPreviewInput(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            if (!Shared.DebugLogHelper.IsCurrentNativeLibraryVersion()) return;
            try
            {
                ValidateBuildingPreviewInput(memory);
                ValidateBuildingPreviewInput(new ReadOnlySpan<byte>((void*)libraryBase, memory.Length));
                buildingPreviewLeftState = (int*)(libraryBase + 0x8EBA98);
                buildingPreviewRightUp = (byte*)(libraryBase + 0x8EBA9C);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(log, "Pathfinding building preview input unavailable: " + ex.Message);
            }
        }

        private static void ValidateBuildingPreviewInput(ReadOnlySpan<byte> memory)
        {
            ValidatePin(memory, 0x879BF, "89 0D D3 40 86 00", "left mouse state writer");
            ValidatePin(memory, 0x879D1, "44 88 05 C4 40 86 00", "right release writer");
            ValidatePin(memory, 0x868F0, "8B 0D A2 51 86 00", "left mouse state at dispatch");
            ValidatePin(memory, 0x86910, "0F B6 05 85 51 86 00 40 88 74 24 28 88 44 24 20 E8 CB 5C 00 00",
                "release and command dispatcher");
        }

        private RouteProbeSummary ProbeBuildingPreview(AttackCursorPairScope scope, long run, bool canDig)
        {
            var summary = new RouteProbeSummary(scope.PlayerId);
            if (!IsValidTileId(scope.StartTileId)) return summary;
            var tile = GameTileManagerAPI.Instance.GetTileVectorFromId(scope.StartTileId);
            if ((uint)tile.X >= MapWidth || (uint)tile.Y >= MapWidth) return summary;

            RefreshBuildingPreviewTerrain(scope.PlayerId, run);
            if (buildingPreviewBuilding != scope.BuildingId || buildingPreviewGlobal != scope.BuildingGlobalId ||
                buildingPreviewTerrainRevision != buildingPreviewTerrain.Revision ||
                !BuildingPreviewRootsMatch())
            {
                buildingPreviewBuilding = scope.BuildingId;
                buildingPreviewGlobal = scope.BuildingGlobalId;
                buildingPreviewTerrainRevision = buildingPreviewTerrain.Revision;
                buildingPreviewRoots.Clear();
                buildingPreviewRoots.AddRange(buildingPreviewCandidates);
                buildingPreviewSearch.Reset(buildingPreviewRoots);
            }

            // Either scheme can generate a command. An extra synchronous check for
            // the inactive scheme is harmless and keeps the decision timing exact.
            bool release = *buildingPreviewLeftState == 3 || *buildingPreviewRightUp != 0;
            int expandedBefore = buildingPreviewSearch.Expanded;
            FastRouteStatus status = buildingPreviewSearch.Probe(tile.Y * MapWidth + tile.X, run, release, canDig,
                out bool usesMoat, out int distance);
            Shared.DevDiag.Count("moat.buildingCursor.expandedNodes", buildingPreviewSearch.Expanded - expandedBefore);
            summary.StartRegion = runtime.pathRegionGrid[scope.StartTileId];
            summary.AttackProbeEvaluated = status != FastRouteStatus.Pending;
            summary.RouteFound = status == FastRouteStatus.Found;
            summary.ReachedWithoutMoat = summary.RouteFound && !usesMoat;
            summary.ReachedWithMoat = summary.RouteFound && usesMoat;
            summary.FriendlyMoatTiles = summary.ReachedWithMoat ? 1 : 0;
            summary.RouteDistance = distance;
            return summary;
        }

        private void RefreshBuildingPreviewTerrain(int player, long run)
        {
            if (buildingPreviewTerrain != null && buildingPreviewPlayer == player && buildingPreviewRun == run) return;
            CursorTopology topology = EnsureCursorTopology(player, false);
            ulong access = ReadFastAccessFingerprint();
            long rules = APIShared.Pathfinding.RouteTileRules.Version;
            if (buildingPreviewTerrain == null)
            {
                buildingPreviewTerrain = new FastTraversalCache(MapWidth, MapWidth, BuildingPreviewLiveEdge, GroundEqualsFriendly);
                buildingPreviewSearch = new BuildingCursorSearch(MapWidth, MapWidth, BuildingPreviewGroundEdge, BuildingPreviewFriendlyEdge);
            }
            else if (buildingPreviewPlayer != player || !ReferenceEquals(buildingPreviewTopology, topology) ||
                buildingPreviewAccess != access || buildingPreviewRules != rules)
            {
                buildingPreviewTerrain.Forget();
            }

            buildingPreviewPlayer = player;
            buildingPreviewRun = run;
            buildingPreviewTopology = topology;
            buildingPreviewAccess = access;
            buildingPreviewRules = rules;
            long before = buildingPreviewTerrain.Revision;
            IReadOnlyCollection<int> changes = buildingPreviewTerrain.Refresh();
            AdvanceFastMarkEpoch();
            if (buildingPreviewTerrainRevision == before && !TouchesBuildingPreview(changes))
                buildingPreviewTerrainRevision = buildingPreviewTerrain.Revision;
        }

        private bool TouchesBuildingPreview(IReadOnlyCollection<int> changes)
        {
            foreach (int node in changes)
            {
                int x = node % MapWidth, y = node / MapWidth;
                // Reverse expansion also tested incoming edges from cells it did not discover.
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if ((uint)(x + dx) < MapWidth && (uint)(y + dy) < MapWidth &&
                            buildingPreviewSearch.HasDiscovered((y + dy) * MapWidth + x + dx))
                            return true;
            }
            return false;
        }

        private bool BuildingPreviewRootsMatch()
        {
            if (buildingPreviewRoots.Count != buildingPreviewCandidates.Count) return false;
            for (int i = 0; i < buildingPreviewRoots.Count; i++)
                if (buildingPreviewRoots[i] != buildingPreviewCandidates[i]) return false;
            return true;
        }

        private bool BuildingPreviewLiveEdge(int from, int to, int direction, bool ground, out bool wet, out bool structure) =>
            FastLiveEdge(buildingPreviewPlayer, from, to, direction, ground, out wet, out structure);

        private bool BuildingPreviewGroundEdge(int from, int to, int direction, out bool wet, out bool structure) =>
            buildingPreviewTerrain.Edge(from, to, direction, true, out wet, out structure);

        private bool BuildingPreviewFriendlyEdge(int from, int to, int direction, out bool wet, out bool structure) =>
            buildingPreviewTerrain.Edge(from, to, direction, false, out wet, out structure);
    }
}
