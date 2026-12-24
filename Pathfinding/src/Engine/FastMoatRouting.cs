using Pathfinding.UnitCommands;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;
using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.Engine
{
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        private sealed class FastRoutingState
        {
            internal FastRoutePool Pool;
            internal readonly SortedDictionary<int, FastTraversalCache> Maps = new SortedDictionary<int, FastTraversalCache>();
            internal ulong Access;
            internal bool AccessKnown;
            // Last ladder portal set per (player, surface, portal class); reused while its live
            // inputs hash equally (one pool per thread: simulation and local UI never share it).
            internal readonly Dictionary<(int Player, RouteSurfaceClass Surface, int Portals), (ulong Raw, FastPortalEdges Edges)> Ladders =
                new Dictionary<(int, RouteSurfaceClass, int), (ulong, FastPortalEdges)>();
            internal readonly List<SlotlessLadderRuntime.InstalledLadder> LadderScratch = new List<SlotlessLadderRuntime.InstalledLadder>();
            internal readonly List<FastPortalEdge> EdgeScratch = new List<FastPortalEdge>();
        }
        private FastRoutingState fastSimulationRouting, fastCursorRouting;
        private long fastNewQueries, fastNewExpanded, fastNewTooLong, fastNewInvalidations;
        private const int ShortMoatProbeEdges = 48;

        // A short positive witness uses the same directed live edges as the packed-route audit.
        // Try the diagonal first, then both orthogonal approaches to a narrow moat bank.
        private bool TryTraceShortMoatRoute(int player, int start, int target, RouteSurfaceClass surface,
            Span<byte> packed, out int steps, out int wet)
        {
            steps = wet = 0;
            int sx = start % MapWidth, sy = start / MapWidth;
            int tx = target % MapWidth, ty = target / MapWidth;
            if (Math.Abs(tx - sx) + Math.Abs(ty - sy) > ShortMoatProbeEdges) return false;
            for (int shape = 0; shape < 3; shape++)
            {
                packed.Clear();
                steps = wet = 0;
                int x = sx, y = sy;
                while (x != tx || y != ty)
                {
                    int dx = Math.Sign(tx - x), dy = Math.Sign(ty - y);
                    if (shape == 1 && dx != 0) dy = 0;
                    if (shape == 2 && dy != 0) dx = 0;
                    int direction = dy < 0 ? (dx < 0 ? 7 : dx) : dy > 0 ? 4 - dx : dx > 0 ? 2 : 6;
                    int next = (y + dy) * MapWidth + x + dx;
                    if (!FastLiveEdge(player, y * MapWidth + x, next, direction, false, out bool crossing, out _) ||
                        !runtime.IsMovementSurfaceAllowed(surface, GameTileManagerAPI.Instance.GetTileId(x + dx, y + dy)))
                        break;
                    packed[steps >> 1] |= (byte)(direction << ((steps & 1) * 4));
                    steps++;
                    if (crossing) wet++;
                    x += dx;
                    y += dy;
                }
                if (x == tx && y == ty) return wet != 0;
                if (sx == tx || sy == ty) break;
            }
            return false;
        }

        private FastRoutingState GetFastRouting(bool cursor)
        {
            FastRoutingState state = cursor ? fastCursorRouting : fastSimulationRouting;
            if (state != null) return state;
            state = new FastRoutingState();
            FastRoutingState captured = state;
            long oneField = (long)MapWidth * MapWidth * 9;
            // One forward candidate field is accounted for in the simulation budget. The cursor keeps
            // three fields: both ordinary final-target fields and the route graph field of a ladder-capable
            // member (portal class), which formerly was a reserved ladder-entrance field.
            state.Pool = new FastRoutePool(MapWidth, MapWidth,
                cursor ? oneField * 3 : 64L * 1024 * 1024 - oneField,
                key => MakeFastEdge(captured, key),
                cursor ? (_, edge) => new FastRouteField(MapWidth, MapWidth, edge, trackMoat: true) : null,
                oneField);
            state.Pool.PortalEdges = key => ResolveLadderPortals(captured, key);
            if (cursor) fastCursorRouting = state; else fastSimulationRouting = state;
            return state;
        }

        // Route graph edge kind Ladder (Anforderungen WEG-05): every installed slotless ladder is a
        // directed edge foot -> crest and crest -> foot, read from SlotlessLadderRuntime's live records
        // and filtered exactly like its approach: ladder owner allied to the player, both endpoint
        // components positive and different, landing tile allowed for the surface class and not a
        // forbidden route tile. Congestion chooses the approach and admission time, not whether the edge
        // exists. Stable field costs let one reverse field serve the groups waiting for the same crossing.
        private FastPortalEdges ResolveLadderPortals(FastRoutingState state, FastFieldKey key)
        {
            SlotlessLadderRuntime ladders = SlotlessLadderCandidate.Runtime;
            if (key.Portals == 0 || ladders == null) return FastPortalEdges.Empty;
            int[] excluded = runtime.GetLadderPortalExclusions(key.Portals);
            List<SlotlessLadderRuntime.InstalledLadder> installed = state.LadderScratch;
            installed.Clear();
            ladders.CollectInstalled(installed);
            List<FastPortalEdge> edges = state.EdgeScratch;
            edges.Clear();
            var players = GamePlayerManagerAPI.Instance;
            ulong raw = 14695981039346656037UL;
            foreach (SlotlessLadderRuntime.InstalledLadder ladder in installed)
            {
                if ((excluded != null && Array.IndexOf(excluded, ladder.Id) >= 0) ||
                    ladder.FootComponent <= 0 || ladder.CrestComponent <= 0 || ladder.FootComponent == ladder.CrestComponent ||
                    !players.IsPlayerIdValid(key.Player) || !players.IsPlayerIdValid(ladder.Owner) ||
                    !players.IsPlayerAlliedTo(key.Player, ladder.Owner)) continue;
                int cost = UnitCommandPathRuntime.SlotlessLadderEdgeCost(0);
                int foot = ladder.FootY * MapWidth + ladder.FootX, crest = ladder.CrestY * MapWidth + ladder.CrestX;
                if (CanLandOnLadderEnd(key, ladder.Crest, ladder.CrestX, ladder.CrestY))
                    edges.Add(new FastPortalEdge(foot, crest, cost, ladder.Id));
                if (CanLandOnLadderEnd(key, ladder.Foot, ladder.FootX, ladder.FootY))
                    edges.Add(new FastPortalEdge(crest, foot, cost, ladder.Id));
            }
            foreach (FastPortalEdge edge in edges)
                raw = unchecked((((((raw ^ (uint)edge.From) * 1099511628211UL) ^ (uint)edge.To) * 1099511628211UL ^ (uint)edge.Cost) *
                    1099511628211UL ^ (uint)edge.Id) * 1099511628211UL);
            raw = unchecked((raw ^ (uint)edges.Count) * 1099511628211UL);
            var cacheKey = (key.Player, key.Surface, key.Portals);
            if (state.Ladders.TryGetValue(cacheKey, out var cached) && cached.Raw == raw) return cached.Edges;
            var built = edges.Count == 0 ? FastPortalEdges.Empty : new FastPortalEdges(edges);
            state.Ladders[cacheKey] = (raw, built);
            return built;
        }

        private bool CanLandOnLadderEnd(FastFieldKey key, int tile, int x, int y) =>
            IsValidTileId(tile) && runtime.IsMovementSurfaceAllowed(key.Surface, tile) &&
            !(APIShared.Pathfinding.RouteTileRules.HasRules &&
              APIShared.Pathfinding.RouteTileRules.GetEffect(x, y, key.Player, out _) == APIShared.Pathfinding.RouteTileEffect.Forbidden);

        private MoatSearchEdge MakeFastEdge(FastRoutingState state, FastFieldKey key)
        {
            if (!state.Maps.TryGetValue(key.Player, out FastTraversalCache map))
            {
                int player = key.Player;
                EnsureCursorTopology(player, false);
                map = new FastTraversalCache(MapWidth, MapWidth,
                    (int a, int b, int direction, bool ground, out bool wet, out bool structure) =>
                        FastLiveEdge(player, a, b, direction, ground, out wet, out structure), GroundEqualsFriendly);
                state.Maps.Add(player, map);
            }
            return (int a, int b, int direction, out bool wet, out bool structure) =>
                map.Edge(a, b, direction, key.Ground, out wet, out structure) &&
                runtime.IsMovementSurfaceAllowed(key.Surface, GameTileManagerAPI.Instance.GetTileId(b % MapWidth, b / MapWidth));
        }

        private bool FastLiveEdge(int player, int from, int to, int direction, bool ground,
            out bool wet, out bool structure) =>
            LiveEdge(player, from, to, direction, ground,
                runtime.cursorTopologies.TryGetValue(player, out CursorTopology topology) ? topology.BlockedBuildings : null, out wet, out structure);

        // Synchronized placement can run before any fast field or local cursor
        // has read the live gates. Refresh portal access once per placement search.
        internal override void RefreshPlacementGateAccess(int player) => EnsureCursorTopology(player, false);

        internal override bool IsDryRallyEdge(int player, int from, int to, int direction) =>
            GameTileManagerAPI.Instance.IsTileInsideMapBounds(to % MapWidth, to / MapWidth) &&
            FastLiveEdge(player, from, to, direction, true, out bool wet, out _) && !wet;

        internal override bool IsGroupMoatSlotEdge(int player, int from, int to, int direction) =>
            FastLiveEdge(player, from, to, direction, false, out _, out _);

        // WeightedMoatRoutePlanner.TryGetTraversalEdge treats GroundOnly and FriendlyOnly alike unless
        // an endpoint is a completed moat (moat entry/owner/ground-only rules) or, for a diagonal, a
        // corner tile is one (FriendlyOnly corner-owner rule). Same planner moat predicate and tile ids.
        private bool GroundEqualsFriendly(int from, int to, int direction)
        {
            if ((uint)from >= MapWidth * MapWidth || (uint)to >= MapWidth * MapWidth) return false;
            int x = from % MapWidth, y = from / MapWidth, nx = to % MapWidth, ny = to / MapWidth;
            WeightedMoatRoutePlanner planner = runtime.weightedMoatRoutePlanner;
            // Endpoints as FastLiveEdge passes them; corners as the planner derives them.
            int a = GameTileManagerAPI.Instance.GetTileId(x, y), b = GameTileManagerAPI.Instance.GetTileId(nx, ny);
            if (!IsValidTileId(a) || !IsValidTileId(b) || planner.IsCompletedMoat(a) || planner.IsCompletedMoat(b)) return false;
            if ((direction & 1) == 0) return true;
            int first = planner.GetTileId(nx, y), second = planner.GetTileId(x, ny);
            return IsValidTileId(first) && IsValidTileId(second) && !planner.IsCompletedMoat(first) && !planner.IsCompletedMoat(second);
        }

        // Shared live predicate; blocked: gate buildings closed to the player (null: none known).
        private bool LiveEdge(int player, int from, int to, int direction, bool ground, HashSet<int> blocked,
            out bool wet, out bool structure)
        {
            wet = structure = false;
            if ((uint)from >= MapWidth * MapWidth || (uint)to >= MapWidth * MapWidth) return false;
            int x = from % MapWidth, y = from / MapWidth, nx = to % MapWidth, ny = to / MapWidth;
            int a = GameTileManagerAPI.Instance.GetTileId(x, y), b = GameTileManagerAPI.Instance.GetTileId(nx, ny);
            if (!IsValidTileId(a) || !IsValidTileId(b)) return false;
            if (blocked != null && blocked.Count != 0 &&
                (blocked.Contains(runtime.nativeBuildingLayer[a]) || blocked.Contains(runtime.nativeBuildingLayer[b]))) return false;
            WeightedMoatRoutePlanner planner = runtime.weightedMoatRoutePlanner;
            bool allowed = planner.TryGetTraversalEdge(player, x, y, a, nx, ny, b,
                direction, false, false, ground ? MoatTraversalPolicy.GroundOnly : MoatTraversalPolicy.FriendlyOnly,
                out MoatTraversalEdgeKind kind, out structure);
            wet = kind != MoatTraversalEdgeKind.Ground;
            // The publication audit rejects a diagonal past an enemy moat corner; GroundOnly does not
            // check corners (FriendlyOnly does), so ground edges apply the audit's rule themselves.
            // APIShared route tile rules: a Forbidden tile has no incoming edges (leaving stays possible).
            if (allowed && APIShared.Pathfinding.RouteTileRules.HasRules &&
                APIShared.Pathfinding.RouteTileRules.GetEffect(nx, ny, player, out _) == APIShared.Pathfinding.RouteTileEffect.Forbidden)
                return false;
            if (allowed && ground && (direction & 1) != 0 &&
                (runtime.IsCompletedEnemyMoatForPlayer(player, GameTileManagerAPI.Instance.GetTileId(nx, y)) ||
                 runtime.IsCompletedEnemyMoatForPlayer(player, GameTileManagerAPI.Instance.GetTileId(x, ny))))
                allowed = false;
            return allowed;
        }

        private ulong ReadFastAccessFingerprint()
        {
            ulong hash = 14695981039346656037UL;
            for (int a = 1; a <= 8; a++) for (int b = 1; b <= 8; b++)
                hash = unchecked((hash ^ (GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(a, b) ? 1UL : 0)) * 1099511628211UL);
            if (runtime.nativePathManager == IntPtr.Zero) return hash;
            int* context = (int*)runtime.nativePathManager;
            int count = Math.Min(Math.Max(context[0], 1), 200);
            hash = unchecked((hash ^ (uint)count) * 1099511628211UL);
            for (int id = 1; id < count; id++)
            {
                int offset = id * 0x81;
                // Only stable access fields, never E2610's scratch/cache words.
                hash = unchecked((hash ^ (uint)context[offset + 0x809]) * 1099511628211UL);
                hash = unchecked((hash ^ (uint)context[offset + 0x80A]) * 1099511628211UL);
                hash = unchecked((hash ^ (uint)context[offset + 0x80F]) * 1099511628211UL);
                hash = unchecked((hash ^ (uint)context[offset + 0x882]) * 1099511628211UL);
                int building = context[offset + 0x80C];
                hash = unchecked((hash ^ (uint)building) * 1099511628211UL);
                if (runtime.nativePortalGateStates != null && building > 0 && building <= 10000)
                    hash = unchecked((hash ^ (ushort)*(short*)(runtime.nativePortalGateStates + building * 0x32C)) * 1099511628211UL);
            }
            return hash;
        }

        private void RefreshFastRouting(FastRoutingState state)
        {
            ulong access = ReadFastAccessFingerprint();
            bool changed = state.AccessKnown && access != state.Access;
            state.Access = access; state.AccessKnown = true;
            AdvanceFastMarkEpoch();
            foreach (var pair in state.Maps)
            {
                EnsureCursorTopology(pair.Key, false);
                if (changed) pair.Value.MarkAll();
                IReadOnlyCollection<int> nodes = pair.Value.Refresh();
                if (nodes.Count != 0) { state.Pool.Invalidate(pair.Key, nodes); fastNewInvalidations++; }
            }
        }

        // Tile reports repeat (one per native 3x3 update, bursts while AI builds, digs or buildings
        // burn). Marks are idempotent until a cache refresh consumes them, so a tile already marked
        // in the current refresh epoch is skipped; every refresh starts a new epoch.
        private int fastMarkEpoch = 1;
        private int[] fastTileMarkEpochs;
        private void AdvanceFastMarkEpoch() { if (++fastMarkEpoch == int.MaxValue) { fastMarkEpoch = 1; if (fastTileMarkEpochs != null) Array.Clear(fastTileMarkEpochs, 0, fastTileMarkEpochs.Length); } }

        // radius 2: a reported tile update (D90D0 rewrites its 3x3 area, whose words also read
        // their neighbours). radius 1: one changed direction byte (Pathfinding's byte watch); the
        // byte feeds its own node's edges and the diagonal/moat checks of direct neighbours.
        private void MarkFastTopologyTile(int tile, int radius = 2)
        {
            InvalidateEdgeMemo();
            if (!IsValidTileId(tile)) return;
            var position = GameTileManagerAPI.Instance.GetTileVectorFromId(tile);
            if ((uint)position.X < MapWidth && (uint)position.Y < MapWidth)
            {
                if (fastTileMarkEpochs == null || fastTileMarkEpochs.Length != MapWidth * MapWidth) fastTileMarkEpochs = new int[MapWidth * MapWidth];
                int center = position.Y * MapWidth + position.X;
                MarkMovementSurface(center);
                if (fastTileMarkEpochs[center] == fastMarkEpoch) return;
                fastTileMarkEpochs[center] = fastMarkEpoch;
            }
            for (int y = Math.Max(0, position.Y - radius); y <= Math.Min(MapWidth - 1, position.Y + radius); y++)
                for (int x = Math.Max(0, position.X - radius); x <= Math.Min(MapWidth - 1, position.X + radius); x++)
                {
                    int node = y * MapWidth + x;
                    MarkMovementSurface(node);
                    if (fastSimulationRouting != null) foreach (var map in fastSimulationRouting.Maps.Values) map.Mark(node);
                    if (fastCursorRouting != null) foreach (var map in fastCursorRouting.Maps.Values) map.Mark(node);
                    buildingPreviewTerrain?.Mark(node);
                    foreach (var map in anchorMaps) map?.Mark(node);
                    foreach (var map in reachWords) map?.Mark(node);
                }
        }

        // Cached FriendlyOnly words for the managed reachability search (dig and moat work scopes):
        // exactly VisitNeighbour's live predicate (no gate-building exclusion, unlike anchor masks),
        // marked like the other caches and refreshed before each new search. AI diggers otherwise
        // evaluated every edge of whole components live on every selection (236 ms gaps, pf-iter-2).
        private readonly FastTraversalCache[] reachWords = new FastTraversalCache[9];
        // Anchor mode only: AnchorTick keeps access changes (gate footprints, alliances) marked; other
        // modes keep the live predicate.
        private FastTraversalCache ReachabilityWords(int player)
        {
            if (player < 1 || player > 8 || !anchorAvailable) return null;
            return reachWords[player] ?? CreateReachabilityWords(player);
        }
        // Own method: a lambda capturing player inside ReachabilityWords allocates its closure on
        // every call, i.e. once per BFS neighbour (24 % GC time in the 329 ms gap of pf-iter-3).
        private FastTraversalCache CreateReachabilityWords(int player) =>
            reachWords[player] = new FastTraversalCache(MapWidth, MapWidth,
                (int a, int b, int direction, bool ground, out bool wet, out bool structure) =>
                    LiveEdge(player, a, b, direction, ground, null, out wet, out structure), GroundEqualsFriendly)
            { Seed = (int node, out uint word) => SeedReachabilityWord(player, node, out word) };

        // The anchor mask evaluates the same LiveEdge and additionally closes the player's blocked
        // gate buildings; away from those its clean word is the reachability word. A first search
        // over a whole component otherwise read every node live (216 ms gap, pf-iter-8).
        private bool SeedReachabilityWord(int player, int node, out uint word)
        {
            word = 0;
            FastTraversalCache anchor = anchorMaps[player];
            if (anchor == null || !anchor.TryGetClean(node, out word) || !AnchorSweptSinceRequest(node)) return false;
            HashSet<int> blocked = anchorBlocked[player];
            if (blocked == null || blocked.Count == 0) return true;
            int x = node % MapWidth, y = node / MapWidth;
            int[] tileOf = AnchorNodeTiles();
            GameTileManagerAPI tiles = tileOf == null ? GameTileManagerAPI.Instance : null;
            for (int ny = Math.Max(0, y - 1); ny <= Math.Min(MapWidth - 1, y + 1); ny++)
                for (int nx = Math.Max(0, x - 1); nx <= Math.Min(MapWidth - 1, x + 1); nx++)
                {
                    int tile = tileOf != null ? tileOf[ny * MapWidth + nx] : tiles.GetTileId(nx, ny);
                    if (IsValidTileId(tile) && blocked.Contains(runtime.nativeBuildingLayer[tile])) return false;
                }
            return true;
        }
        private void RefreshReachabilityWords(int player)
        {
            FastTraversalCache map = ReachabilityWords(player);
            if (map == null) return;
            InvalidateExhaustedReachability(player, map.Refresh()); AdvanceFastMarkEpoch();
        }

        // anchorMasks == false (a failed live audit): the caller marks the stale area of the anchor
        // masks and reachability words itself; only Fast's own caches are marked completely.
        private void MarkFastTopologyAll(bool anchorMasks = true)
        {
            InvalidateEdgeMemo();
            surfaceNext = 0;
            if (fastSimulationRouting != null) foreach (var map in fastSimulationRouting.Maps.Values) map.MarkAll();
            if (fastCursorRouting != null) foreach (var map in fastCursorRouting.Maps.Values) map.MarkAll();
            buildingPreviewTerrain?.Forget();
            if (anchorMasks) { anchorResweepGlobal++; ResweepAnchorMasks(); }
        }

        private FastRouteStatus AdvanceFastField(FastFieldLease lease, int start, int budget, int maximumEdges = 2000)
        {
            if (lease == null) return FastRouteStatus.Pending;
            int before = lease.Field.Expanded;
            FastRouteStatus status = lease.Field.Advance(start, budget, maximumEdges);
            fastNewExpanded += lease.Field.Expanded - before;
            return status;
        }

        private bool TryFastEncoded(int player, int sx, int sy, int tx, int ty, bool reserved,
            out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route, int unitId = 0, bool groundOnly = false)
        {
            route = default; summary = default;
            FastRoutingState state = GetFastRouting(false);
            RefreshFastRouting(state);
            int requestedTarget = ty * MapWidth + tx;
            RouteSurfaceClass surface = RouteSurfaceClass.Any;
            if (unitId > 0 && APIShared.UnitAccess.TryGetById(unitId, out GameUnit* owner, out _) && owner != null)
                surface = runtime.ResolveMovementSurface(owner);
            int anchor = requestedTarget; byte[] suffix = null;
            // Distribution suffixes belong to moat-capable ordinary troops. Restricted profiles
            // search their exact target instead of adopting an untyped shared suffix.
            if (surface == RouteSurfaceClass.Any) TryFastGroupSuffix(player, requestedTarget, out anchor, out suffix, unitId);
            using (FastFieldLease lease = state.Pool.Acquire(new FastFieldKey(player, anchor, groundOnly, reserved, surface)))
            {
                if (lease == null) { summary = WeightedMoatRouteSummary.Failed("fast-pool-busy", 0); return false; }
                int start = sy * MapWidth + sx;
                FastRouteStatus status = AdvanceFastField(lease, start, int.MaxValue);
                if (status != FastRouteStatus.Found)
                {
                    if (status == FastRouteStatus.TooLong) fastNewTooLong++;
                    summary = WeightedMoatRouteSummary.Failed("fast-" + status, 0, lease.Field.Expanded);
                    return false;
                }
                int prefixCount = lease.Field.Distance(start);
                int count = prefixCount + (suffix?.Length ?? 0);
                if (count > 2000) { fastNewTooLong++; summary = WeightedMoatRouteSummary.Failed("fast-TooLong", 0); return false; }
                var bytes = new byte[(count + 1) / 2];
                if (lease.Field.WritePacked(start, bytes, out int written) != FastRouteStatus.Found) return false;
                if (suffix != null) foreach (byte direction in suffix)
                { bytes[written >> 1] |= (byte)(direction << ((written & 1) * 4)); written++; }
                return TryFinishFastEncoded(player, start, requestedTarget, bytes, written, groundOnly, lease.Field.Expanded, out summary, out route, surface: surface);
            }
        }

        // Live audit of a packed route (low nibble first): every transition, endpoint and summary.
        // anchor: the route comes from an anchor mask, audited with the anchor's gate rule; a
        // failed edge re-reads only the area of the stale node instead of every anchor mask.
        private bool TryFinishFastEncoded(int player, int start, int requestedTarget, byte[] bytes, int written, bool groundOnly,
            int expanded, out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route, bool anchor = false,
            RouteSurfaceClass surface = RouteSurfaceClass.Any, FastTraversalCache staleEdgeCache = null, bool markStale = true)
        {
            route = default;
            if (!AuditRouteSurface(bytes, written, start, surface))
            { summary = WeightedMoatRouteSummary.Failed("movement-surface-rejected", 0); return false; }
            int node = start, moat = 0, structures = 0, diagonal = 0, changes = 0, previous = -1;
            ulong fingerprint = 14695981039346656037UL;
            for (int i = 0; i < written; i++)
            {
                int direction = (bytes[i >> 1] >> ((i & 1) * 4)) & 15;
                int next = node + WeightedMoatRoutePlanner.DirectionY[direction] * MapWidth + WeightedMoatRoutePlanner.DirectionX[direction];
                bool live = anchor ? AnchorLiveEdgeMemo(player, node, next, direction, groundOnly, out bool wet, out bool structure)
                    : FastLiveEdge(player, node, next, direction, groundOnly, out wet, out structure);
                if (!live)
                {
                    // markStale false: a caller-built route (G18 slot suffix from native edge bytes) comes
                    // from no Fast cache, so its rejection proves no cache entry stale.
                    if (markStale)
                    {
                        if (staleEdgeCache == null) MarkFastTopologyAll(anchorMasks: false);
                        else staleEdgeCache.Mark(node);
                        MarkAnchorArea(node);
                    }
                    summary = WeightedMoatRouteSummary.Failed("fast-live-edge-changed", 0); return false;
                }
                if (wet) moat++; if (structure) structures++; if ((direction & 1) != 0) diagonal++;
                if (previous >= 0 && previous != direction) changes++;
                previous = direction; fingerprint = unchecked((fingerprint ^ (byte)direction) * 1099511628211UL);
                node = next;
            }
            if (node != requestedTarget) { summary = WeightedMoatRouteSummary.Failed("fast-endpoint-mismatch", 0); return false; }
            summary = WeightedMoatRouteSummary.Succeeded(written, written - moat, moat, structures,
                diagonal, changes, fingerprint, 0, 0, expanded);
            route = new WeightedMoatEncodedRoute(bytes, written);
            return true;
        }

        internal override bool TryBuildMovementReachabilityEncoded(int player, int sx, int sy, int tx, int ty, bool reserved,
            out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route)
        {
            return TryFastEncoded(player, sx, sy, tx, ty, reserved, out summary, out route);
        }

        internal override bool TryPrepareGroundReconstruction(PlanScope plan, GameUnit* unit)
        {
            GetNativeMovementStart(unit, out int sx, out int sy);
            FastRoutingState state = GetFastRouting(false); RefreshFastRouting(state);
            bool ground = FastGroundReachable(state, plan.PlayerId,
                sy * MapWidth + sx, plan.TargetY * MapWidth + plan.TargetX, plan.UnitId);
            if (ground)
            {
                RouteSurfaceClass surface = runtime.ResolveMovementSurface(unit);
                plan.QualifiedRoute = null; plan.QualifiedTerminalRoute = default;
                if (TryFastEncoded(plan.PlayerId, sx, sy, plan.TargetX, plan.TargetY, false,
                    out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route,
                    plan.UnitId, groundOnly: true))
                    plan.QualifiedRoute = new QualifiedMovementRoute(sx, sy, plan.TargetX, plan.TargetY,
                        plan.PlayerId, runtime.mapEpoch, CaptureCurrentGameTick(), runtime.placementRevision,
                        route, summary, default, false, surface, GetMovementSurfaceRevision(surface));
            }
            return ground;
        }

        private bool FastGroundReachable(FastRoutingState state, int player, int start, int target, int unitId)
        {
            RouteSurfaceClass surface = RouteSurfaceClass.Any;
            if (unitId > 0 && APIShared.UnitAccess.TryGetById(unitId, out GameUnit* owner, out _) && owner != null)
                surface = runtime.ResolveMovementSurface(owner);
            if (surface == RouteSurfaceClass.Any && TryFastGroupSuffix(player, target, out int anchor, out _, unitId)) target = anchor;
            int a = GameTileManagerAPI.Instance.GetTileId(start % MapWidth, start / MapWidth);
            int b = GameTileManagerAPI.Instance.GetTileId(target % MapWidth, target / MapWidth);
            if (!IsValidTileId(a) || !IsValidTileId(b) || runtime.IsCompletedMoatTile(a) || runtime.IsCompletedMoatTile(b)) return false;
            using (FastFieldLease lease = state.Pool.Acquire(new FastFieldKey(player, target, true, surface: surface)))
            {
                if (lease == null) throw new InvalidOperationException("Fast synchronous ground reserve unavailable.");
                // A route longer than the packed buffer still proves a ground alternative.
                return AdvanceFastField(lease, start, int.MaxValue, int.MaxValue) == FastRouteStatus.Found;
            }
        }

        internal override bool TryProbeShortManualMoatRoute(int playerId, GameUnit* unit, int targetX, int targetY)
        {
            GetNativeMovementStart(unit, out int x, out int y);
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || (uint)targetX >= MapWidth || (uint)targetY >= MapWidth)
                return false;
            if (!runtime.cursorTopologies.ContainsKey(playerId)) EnsureCursorTopology(playerId, false);
            Span<byte> packed = stackalloc byte[ShortMoatProbeEdges / 2];
            return TryTraceShortMoatRoute(playerId, y * MapWidth + x, targetY * MapWidth + targetX,
                runtime.ResolveMovementSurface(unit), packed, out _, out _);
        }

        internal override bool TryPrepareShortManualMoatRoute(PlanScope plan, GameUnit* unit)
        {
            GetNativeMovementStart(unit, out int x, out int y);
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || (uint)plan.TargetX >= MapWidth || (uint)plan.TargetY >= MapWidth)
                return false;
            if (!runtime.cursorTopologies.ContainsKey(plan.PlayerId)) EnsureCursorTopology(plan.PlayerId, false);
            return TryPrepareShortManualMoatRoute(plan, y * MapWidth + x, plan.TargetY * MapWidth + plan.TargetX,
                runtime.ResolveMovementSurface(unit), null);
        }

        // Field expansion per cursor/preview call (one member's admission budget).
        private const int CursorMoatFieldSlice = 32768;

        internal override ManualRegionAdmission ClassifyManualMoatRoute(PlanScope plan, GameUnit* unit, ref int remaining, ref bool refreshed,
            bool cursor = false, bool fullField = false)
        {
            // Tile edges only (friendly moat): the former moat-only question, answered by the same search.
            ManualRegionAdmission result = ClassifyManualRoute(plan, unit, true, 0, ref remaining, ref refreshed, cursor, fullField,
                out ManualRouteStage stage);
            return result == ManualRegionAdmission.Reachable && stage.Ladder ? ManualRegionAdmission.Unknown : result;
        }

        // The route graph search of one member (Anforderungen WEG-05). Edge kinds: Dry (native direction
        // byte, gates and stairs through the traversal words), Moat (own/allied completed moat; moat
        // set only when the member may cross), Ladder (portal class != 0). Returns the FIRST stage:
        // the whole route when it has no ladder, otherwise the part up to the first ladder edge. The
        // executor publishes only that stage; the landing replan after the climb asks this search
        // again from the landing tile, so no chain state is stored and the obstacle order of a route
        // never selects code. Reachable: the route needs the mod (a moat edge or a ladder). Unknown: no
        // decision (budget, cursor slice, a purely dry route native decides itself). Excluded: the
        // complete reverse search proved that no route exists in this graph.
        internal override ManualRegionAdmission ClassifyManualRoute(PlanScope plan, GameUnit* unit, bool moat, int portals,
            ref int remaining, ref bool refreshed, bool cursor, bool fullField, out ManualRouteStage stage)
        {
            stage = default;
            GetNativeMovementStart(unit, out int x, out int y);
            if ((uint)x >= MapWidth || (uint)y >= MapWidth) return ManualRegionAdmission.Unknown;
            int start = y * MapWidth + x, target = plan.TargetY * MapWidth + plan.TargetX;
            RouteSurfaceClass surface = runtime.ResolveMovementSurface(unit);
            FastRoutingState state = GetFastRouting(cursor);
            if (remaining <= 0) return ManualRegionAdmission.Unknown;
            if (!refreshed && cursor)
            {
                // Like TryProbeFastCursorRoute: the UI pool follows marks, never the rule journal.
                RefreshFastRouting(state);
                refreshed = true;
            }
            else if (!refreshed)
            {
                // In scheduler mode a field may already be warm before the rule journal starts.
                if (routeTileRuleCursor < 0)
                    foreach (var map in state.Maps.Values) map.MarkAll();
                ReadRouteTileRuleChanges();
                RefreshFastRouting(state);
                refreshed = true;
            }
            using (FastFieldLease lease = state.Pool.Acquire(new FastFieldKey(plan.PlayerId, target, !moat, surface: surface, portals: portals)))
            {
                if (lease == null) return ManualRegionAdmission.Unknown;
                var field = lease.Field;
                FastTraversalCache edgeCache = state.Maps[plan.PlayerId];
                bool shortFallback = moat && portals == 0;
                for (int attempt = 0; attempt < 2 && remaining > 0; attempt++)
                {
                    remaining--; // Count even a lookup of a cached result.
                    // GRP-01: the reverse field belongs to the target, not to a member. Every member of
                    // this command (and later commands and cursor frames of an unchanged topology) shares
                    // it, so its expansion is bounded once per field by the map, never by a member's
                    // budget. A member pays only its own work (lookup, route length). The answer thus
                    // depends neither on the member order nor on how warm the field is, and a member far
                    // from the target (a long move out of a castle) is decided like a near one.
                    // The cursor witness runs per frame on the main thread: it advances the shared UI
                    // field by a bounded slice and answers Unknown (no witness this frame) until it
                    // reaches the start; the warm field continues next frame. The formation preview
                    // (fullField) runs once per drag anchor and terrain revision and is never asked
                    // again for the same anchor, so it expands its UI field completely like the
                    // unbounded simulation click; a slice would exclude far moat members for good.
                    FastRouteStatus status = AdvanceFastField(lease, start,
                        cursor && !fullField ? CursorMoatFieldSlice : int.MaxValue);
                    if (cursor && status == FastRouteStatus.Pending) return ManualRegionAdmission.Unknown;
                    // A complete reverse search without the start proves that no friendly route exists.
                    if (status == FastRouteStatus.NoRoute) return ManualRegionAdmission.Excluded;
                    // The member pays the length of the stage it would walk now (tile steps).
                    bool portal = false; FastPortalEdge ladder = default;
                    int distance = status == FastRouteStatus.Found ? field.StageLength(start, out portal, out ladder) : -1;
                    if (status != FastRouteStatus.Found || distance < 0 || distance > remaining)
                        return shortFallback && TryPrepareShortManualMoatRoute(plan, start, target, surface, edgeCache)
                            ? ManualRegionAdmission.Reachable : ManualRegionAdmission.Unknown;
                    remaining -= distance;
                    int stageEnd = portal ? ladder.From : target;
                    if (portal)
                    {
                        stage.Ladder = true; stage.LadderId = ladder.Id;
                        stage.EntryX = ladder.From % MapWidth; stage.EntryY = ladder.From / MapWidth;
                        stage.ExitX = ladder.To % MapWidth; stage.ExitY = ladder.To / MapWidth;
                        // Walk the already settled successor chain, without reserving later portals.
                        if ((!cursor || fullField) && runtime.IsLadderWallOverflowTarget(
                            GameTileManagerAPI.Instance.GetTileId(plan.TargetX, plan.TargetY)))
                        {
                            List<int> entries = null;
                            int node = ladder.To;
                            while (field.StageLength(node, out bool more, out var next) >= 0 && more)
                            {
                                (entries ??= new List<int>()).Add(GameTileManagerAPI.Instance.GetTileId(
                                    next.From % MapWidth, next.From / MapWidth));
                                node = next.To;
                                stage.LastExitTile = GameTileManagerAPI.Instance.GetTileId(node % MapWidth, node / MapWidth);
                            }
                            stage.SubsequentEntries = entries?.ToArray();
                        }
                        // The start is the ladder's own entry: the climb is the first stage.
                        if (distance == 0) return ManualRegionAdmission.Reachable;
                    }
                    var bytes = new byte[(distance + 1) / 2];
                    if (field.WriteStage(start, bytes, out int count, out _, out _) != FastRouteStatus.Found)
                        return ManualRegionAdmission.Unknown;
                    if (TryFinishFastEncoded(plan.PlayerId, start, stageEnd, bytes, count, !moat, field.Expanded,
                        out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route, surface: surface, staleEdgeCache: edgeCache))
                    {
                        if (portal)
                        {
                            // A dry stage is the normal movement path to the entry; only a wet one is published.
                            if (summary.MoatEdges != 0)
                            {
                                var stagePlan = new PlanScope(plan.UnitId, stage.EntryX, stage.EntryY) {
                                    PlayerId = plan.PlayerId, UnitGlobalId = plan.UnitGlobalId, IdentityBound = plan.IdentityBound,
                                    RouteStartX = x, RouteStartY = y, ExactRouteEndpoints = true };
                                RecordManualMoatRoute(stagePlan, start, surface, route, summary);
                                stage.StagePlan = stagePlan;
                            }
                            return ManualRegionAdmission.Reachable;
                        }
                        if (summary.MoatEdges == 0) return ManualRegionAdmission.Unknown;
                        RecordManualMoatRoute(plan, start, surface, route, summary);
                        return ManualRegionAdmission.Reachable;
                    }
                    stage = default;
                    if (attempt != 0 || remaining == 0 ||
                        (summary.Reason != "fast-live-edge-changed" && summary.Reason != "movement-surface-rejected"))
                        return ManualRegionAdmission.Unknown;
                    // This field can still hold a positive predecessor from an older word or surface.
                    // Reread the rejected word, then rebuild the exact target with the same budget.
                    RefreshFastRouting(state);
                    field.Reset(target);
                }
            }
            return ManualRegionAdmission.Unknown;
        }

        private bool TryPrepareShortManualMoatRoute(PlanScope plan, int start, int target,
            RouteSurfaceClass surface, FastTraversalCache edgeCache)
        {
            Span<byte> packed = stackalloc byte[ShortMoatProbeEdges / 2];
            if (!TryTraceShortMoatRoute(plan.PlayerId, start, target, surface, packed, out int steps, out _) ||
                !TryFinishFastEncoded(plan.PlayerId, start, target, packed.Slice(0, (steps + 1) / 2).ToArray(),
                    steps, false, 0, out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route,
                    surface: surface, staleEdgeCache: edgeCache) || summary.MoatEdges == 0)
                return false;
            RecordManualMoatRoute(plan, start, surface, route, summary);
            return true;
        }

        private void RecordManualMoatRoute(PlanScope plan, int start, RouteSurfaceClass surface,
            WeightedMoatEncodedRoute route, WeightedMoatRouteSummary summary)
        {
            plan.QualifiedRoute = new QualifiedMovementRoute(start % MapWidth, start / MapWidth, plan.TargetX, plan.TargetY,
                plan.PlayerId, runtime.mapEpoch, CaptureCurrentGameTick(), runtime.placementRevision, route, summary, default,
                false, surface, GetMovementSurfaceRevision(surface));
        }

        // G18: a route-bound member's slot costs no new field and no native probe. Its admitted route to
        // the clicked tile (same tick, revision and surface) is extended by the dry suffix of the
        // command's one slot search (TraceGroundSlotSuffixes); the complete route is audited live edge
        // by edge like any published Fast route, so the member gets the slot only on a legal route.
        internal override bool TryExtendManualMoatRoute(PlanScope admitted, GameUnit* unit, int x, int y, byte[] suffix,
            out PlanScope plan)
        {
            plan = null;
            QualifiedMovementRoute prefix = runtime.GetReusableQualifiedRoute(admitted, unit);
            if (prefix == null || suffix == null || (uint)x >= MapWidth || (uint)y >= MapWidth ||
                prefix.TargetX != admitted.TargetX || prefix.TargetY != admitted.TargetY) return false;
            int count = prefix.Route.DirectionCount + suffix.Length;
            if (count > WeightedMoatRoutePlanner.MaximumRouteEdges) return false;
            var bytes = new byte[(count + 1) / 2];
            Array.Copy(prefix.Route.Bytes, bytes, prefix.Route.Bytes.Length);
            int written = prefix.Route.DirectionCount;
            foreach (byte direction in suffix) { bytes[written >> 1] |= (byte)(direction << ((written & 1) * 4)); written++; }
            int start = prefix.StartY * MapWidth + prefix.StartX;
            if (!TryFinishFastEncoded(admitted.PlayerId, start, y * MapWidth + x, bytes, written, false,
                    prefix.Summary.ExpandedNodes, out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route,
                    surface: prefix.SurfaceClass, markStale: false) || summary.MoatEdges == 0)
                return false;
            plan = new PlanScope(admitted.UnitId, x, y) {
                PlayerId = admitted.PlayerId, UnitGlobalId = admitted.UnitGlobalId, IdentityBound = true };
            RecordManualMoatRoute(plan, start, prefix.SurfaceClass, route, summary);
            return true;
        }

        internal override bool TryPrepareGroupMoatSlot(GameUnit* unit, int id, int player,
            int anchorX, int anchorY, int x, int y, PlanScope admitted, byte[] suffix, out PlanScope plan)
        {
            plan = null;
            GetNativeMovementStart(unit, out int sx, out int sy);
            if ((uint)sx >= MapWidth || (uint)sy >= MapWidth) return false;
            int start = sy * MapWidth + sx, target = y * MapWidth + x;
            RouteSurfaceClass surface = runtime.ResolveMovementSurface(unit);
            // An exterior slot in the member's own dry component can use the normal
            // ground mover. Joining the route through the clicked island would send
            // the member over the moat twice to reach its original bank.
            if (surface == RouteSurfaceClass.Any && !APIShared.Pathfinding.RouteTileRules.HasRules)
            {
                var tiles = GameTileManagerAPI.Instance;
                int sourceTile = tiles.GetTileId(sx, sy), targetTile = tiles.GetTileId(x, y);
                if (!runtime.IsCompletedMoatTile(sourceTile) && !runtime.IsCompletedMoatTile(targetTile))
                {
                    Span<ushort> components = tiles.TileManager.PathConnectionGrid;
                    if ((uint)sourceTile < (uint)components.Length && (uint)targetTile < (uint)components.Length &&
                        unchecked((short)components[sourceTile]) > 0 && components[sourceTile] == components[targetTile])
                        return true;
                }
            }
            QualifiedMovementRoute existing = admitted == null ? null : runtime.GetReusableQualifiedRoute(admitted, unit);
            WeightedMoatEncodedRoute prefix = default;
            if (existing != null)
                prefix = existing.Route;
            else if ((sx != anchorX || sy != anchorY) &&
                !TryFastEncoded(player, sx, sy, anchorX, anchorY, false, out _, out prefix, id, groundOnly: true))
                return false;

            // A route approaching the island may already cross the assigned water tile. Cut the
            // route there, or at the first intersection with the shared anchor-to-slot suffix.
            var suffixCells = new Dictionary<int, int>(suffix.Length + 1);
            int cell = anchorY * MapWidth + anchorX;
            suffixCells.Add(cell, 0);
            for (int i = 0; i < suffix.Length; i++)
            {
                cell += WeightedMoatRoutePlanner.DirectionX[suffix[i]] + MapWidth * WeightedMoatRoutePlanner.DirectionY[suffix[i]];
                suffixCells.Add(cell, i + 1);
            }
            int taken = 0;
            cell = start;
            while (!suffixCells.TryGetValue(cell, out _) && taken < prefix.DirectionCount)
            {
                int direction = (prefix.Bytes[taken >> 1] >> ((taken & 1) * 4)) & 15;
                cell += WeightedMoatRoutePlanner.DirectionX[direction] + MapWidth * WeightedMoatRoutePlanner.DirectionY[direction];
                taken++;
            }
            if (!suffixCells.TryGetValue(cell, out int tail)) return false;
            int count = taken + suffix.Length - tail;
            if (count > WeightedMoatRoutePlanner.MaximumRouteEdges) return false;
            var packed = new byte[(count + 1) / 2];
            for (int i = 0; i < taken; i++)
                packed[i >> 1] |= (byte)(prefix.Bytes[i >> 1] & (15 << ((i & 1) * 4)));
            for (int i = tail, write = taken; i < suffix.Length; i++, write++)
                packed[write >> 1] |= (byte)(suffix[i] << ((write & 1) * 4));
            if (!TryFinishFastEncoded(player, start, target, packed, count, false, 0,
                out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route, surface: surface, markStale: false)) return false;
            if (summary.MoatEdges == 0) return true; // Exact dry proof; the common mover can build it natively.
            plan = new PlanScope(id, x, y) {
                PlayerId = player, UnitGlobalId = unit->r_GlobalId, IdentityBound = true, ExactRouteEndpoints = true };
            RecordManualMoatRoute(plan, start, surface, route, summary);
            return true;
        }

        internal override bool TryFindFastRequiredRoute(PlanScope plan, bool reserved, bool evaluateMissing, out RouteProbeSummary summary)
        {
            long started = StartFastMeasurement();
            try { return TryFindFastRequiredRouteCore(plan, reserved, evaluateMissing, out summary); }
            finally { FinishFastMeasurement(started); }
        }

        private bool TryFindFastRequiredRouteCore(PlanScope plan, bool reserved, bool evaluateMissing, out RouteProbeSummary summary)
        {
            summary = default;
            if (plan == null || !APIShared.UnitAccess.TryGetById(plan.UnitId, out GameUnit* unit, out _) ||
                unit == null || !runtime.CanDigMoat(unit) || (uint)plan.TargetX >= MapWidth || (uint)plan.TargetY >= MapWidth ||
                (plan.IdentityBound && (plan.UnitGlobalId != unit->r_GlobalId || plan.PlayerId != unit->r_ControllableForPlayerId))) return false;
            plan.PlayerId = unit->r_ControllableForPlayerId; plan.UnitGlobalId = unit->r_GlobalId; plan.IdentityBound = true;
            QualifiedMovementRoute cached = runtime.GetReusableQualifiedRoute(plan, unit);
            if (cached != null)
            {
                summary = FastSummary(plan.PlayerId, cached.StartX, cached.StartY, plan.TargetX, plan.TargetY, false, cached.Summary);
                return cached.Summary.MoatEdges > 0;
            }
            if (!evaluateMissing) return false;
            GetNativeMovementStart(unit, out int sx, out int sy);
            if (plan.RouteStartX >= 0) { sx = plan.RouteStartX; sy = plan.RouteStartY; }
            if ((uint)sx >= MapWidth || (uint)sy >= MapWidth) return false;
            int start = sy * MapWidth + sx, target = plan.TargetY * MapWidth + plan.TargetX;
            fastNewQueries++;
            // Anchor mode: the cheaper weighted route decides; otherwise Fast's ground-first rule.
            if (TryAnchorGroupRoute(plan, reserved, sx, sy, out summary, out bool anchorMoat, false)) return anchorMoat;
            // Anchor mode without a core answer (outside group moves: combat resume, AI orders
            // before their mask is ready) keeps Vanilla's result instead of a synchronous Fast
            // field (up to 930 ms per query with AI armies, 29.10.2026). Moat work
            // and an exact published building attack approach can need the field.
            bool buildingAttackApproach = plan.AttackMovementQualified && activeAttackCommand != null &&
                IsBuildingAttackCommand(activeAttackCommand.Command);
            if (anchorAvailable && !plan.MoatWorkMovement && !buildingAttackApproach)
            {
                fastAnchorSkips++;
                summary = FastSummary(plan.PlayerId, sx, sy, plan.TargetX, plan.TargetY, false, default);
                return false;
            }
            FastRoutingState state = GetFastRouting(false); RefreshFastRouting(state);
            bool ground = FastGroundReachable(state, plan.PlayerId, start, target, plan.UnitId);
            plan.QualifiedRoute = null;
            plan.QualifiedTerminalRoute = default;
            plan.QualifiedTerminalSummary = default;
            WeightedMoatRouteSummary found = default;
            RouteSurfaceClass surface = runtime.ResolveMovementSurface(unit);
            if (!ground && TryFastEncoded(plan.PlayerId, sx, sy, plan.TargetX, plan.TargetY, reserved, out found, out WeightedMoatEncodedRoute route, plan.UnitId))
                plan.QualifiedRoute = new QualifiedMovementRoute(sx, sy, plan.TargetX, plan.TargetY, plan.PlayerId,
                    runtime.mapEpoch, CaptureCurrentGameTick(), runtime.placementRevision, route, found, default, false, surface, GetMovementSurfaceRevision(surface));
            if (!ground && plan.QualifiedRoute == null && plan.MoatWorkMovement &&
                TryBuildTerminalFillRoute(plan, unit, sx, sy, out found, out WeightedMoatEncodedRoute terminal))
            { plan.QualifiedTerminalRoute = terminal; plan.QualifiedTerminalSummary = found; }
            summary = FastSummary(plan.PlayerId, sx, sy, plan.TargetX, plan.TargetY, ground, found);
            return !ground && (plan.QualifiedRoute != null || plan.QualifiedTerminalRoute.IsValid) && found.MoatEdges > 0;
        }

        private RouteProbeSummary FastSummary(int player, int sx, int sy, int tx, int ty, bool ground, WeightedMoatRouteSummary found)
        {
            int a = GameTileManagerAPI.Instance.GetTileId(sx, sy), b = GameTileManagerAPI.Instance.GetTileId(tx, ty);
            return new RouteProbeSummary(player) { StartRegion = IsValidTileId(a) ? runtime.pathRegionGrid[a] : 0,
                TargetRegion = IsValidTileId(b) ? runtime.pathRegionGrid[b] : 0, RouteFound = !ground && found.Found && found.MoatEdges > 0,
                AttackProbeEvaluated = true, ReachedWithoutMoat = ground, ReachedWithMoat = !ground && found.Found,
                FriendlyMoatTiles = found.MoatEdges, StructuralEdgesObserved = found.StructuralEdges,
                RouteDistance = found.RouteLength };
        }
    }
}
