using System;
using System.Collections.Generic;

namespace Pathfinding.UnitCommands
{
    internal enum FormationKind : byte
    {
        Vanilla = 0,
        Block = 1,
        Line = 2,
        Column = 3,
        Wedge = 4,
        Circle = 5
    }

    internal enum FormationRole : byte
    {
        Front = 0,
        Protected = 1,
        Neutral = 2,
        Rear = 3
    }

    internal enum RangedPlacementMode : byte
    {
        Off = 0,
        Rear = 1,
        Center = 2
    }

    internal readonly struct FormationPoint
    {
        internal FormationPoint(int x, int y, int rank, int file)
        {
            X = x;
            Y = y;
            Rank = rank;
            File = file;
        }

        internal int X { get; }
        internal int Y { get; }
        internal int Rank { get; }
        internal int File { get; }
    }

    internal readonly struct FormationUnit
    {
        internal FormationUnit(int unitId, int unitType, FormationRole role)
            : this(unitId, 0, unitType, role)
        {
        }

        internal FormationUnit(
            int unitId, uint globalId, int unitType, FormationRole role)
        {
            UnitId = unitId;
            GlobalId = globalId;
            UnitType = unitType;
            Role = role;
        }

        internal int UnitId { get; }
        internal uint GlobalId { get; }
        internal int UnitType { get; }
        internal FormationRole Role { get; }
    }

    internal readonly struct FormationPreviewKey : IEquatable<FormationPreviewKey>
    {
        private FormationPreviewKey(
            FormationKind kind,
            int density,
            RangedPlacementMode placementMode,
            int directionSector,
            int width,
            int targetX,
            int targetY,
            int unitCount,
            bool explicitDirection, int rows)
        {
            Kind = kind;
            Density = density;
            PlacementMode = placementMode;
            DirectionSector = directionSector;
            Width = width;
            Rows = rows;
            TargetX = targetX;
            TargetY = targetY;
            UnitCount = unitCount;
            ExplicitDirection = explicitDirection;
        }

        internal FormationKind Kind { get; }
        internal int Density { get; }
        internal RangedPlacementMode PlacementMode { get; }
        internal int DirectionSector { get; }
        internal int Width { get; }
        internal int Rows { get; }
        internal int TargetX { get; }
        internal int TargetY { get; }
        internal int UnitCount { get; }
        internal bool ExplicitDirection { get; }

        internal static FormationPreviewKey Create(
            FormationKind kind,
            int density,
            RangedPlacementMode placementMode,
            int directionSector,
            int width,
            int targetX,
            int targetY,
            int unitCount,
            bool explicitDirection = false, int rows = 0)
        {
            FormationKind normalizedKind = FormationModel.NormalizeKind((int)kind);
            bool fixedShape = normalizedKind == FormationKind.Vanilla ||
                normalizedKind == FormationKind.Circle;
            return new FormationPreviewKey(
                normalizedKind,
                FormationModel.NormalizeDensity(density),
                FormationModel.NormalizePlacementMode((int)placementMode),
                directionSector & 7,
                fixedShape ? 1 : Math.Max(1, width),
                targetX,
                targetY,
                Math.Max(0, unitCount),
                explicitDirection, fixedShape ? FormationModel.ResolveAutomaticRows(normalizedKind, unitCount) :
                    FormationModel.NormalizeRows(rows == 0 ? FormationModel.ResolveAutomaticRows(normalizedKind, unitCount) : rows, unitCount));
        }

        public bool Equals(FormationPreviewKey other) =>
            Kind == other.Kind && Density == other.Density &&
            PlacementMode == other.PlacementMode &&
            DirectionSector == other.DirectionSector && Width == other.Width && Rows == other.Rows &&
            TargetX == other.TargetX && TargetY == other.TargetY &&
            UnitCount == other.UnitCount &&
            ExplicitDirection == other.ExplicitDirection;

        public override bool Equals(object obj) =>
            obj is FormationPreviewKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind;
                hash = hash * 397 ^ Density;
                hash = hash * 397 ^ PlacementMode.GetHashCode();
                hash = hash * 397 ^ DirectionSector;
                hash = hash * 397 ^ Width;
                hash = hash * 397 ^ Rows;
                hash = hash * 397 ^ TargetX;
                hash = hash * 397 ^ TargetY;
                hash = hash * 397 ^ UnitCount;
                return hash * 397 ^ ExplicitDirection.GetHashCode();
            }
        }
    }

    internal static class FormationPlacementModel
    {
        internal static IEnumerable<FormationPoint> EnumerateReachabilityProbes(
            IReadOnlyList<FormationPoint> slots)
        {
            // Adjacent alternatives must be searched even when an outer desired tile is blocked.
            var seen = new HashSet<long>();
            foreach (FormationPoint slot in slots)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = slot.X + dx, y = slot.Y + dy;
                        long key = ((long)x << 32) | (uint)y;
                        if (seen.Add(key)) yield return new FormationPoint(x, y, 0, 0);
                    }
        }

        internal static int[] SelectCandidates(int anchorX, int anchorY,
            IReadOnlyList<FormationPoint> slots, IReadOnlyList<FormationPoint> candidates,
            IReadOnlyList<int> tileIds, bool preserveOriginals = false)
        {
            if (candidates.Count == 0) throw new InvalidOperationException("No reachable destination.");
            var result = new int[slots.Count];
            var used = new bool[candidates.Count];
            var exact = new Dictionary<long, int>();
            for (int index = 0; index < candidates.Count; index++)
                exact[((long)candidates[index].X << 32) | (uint)candidates[index].Y] = index;
            var assigned = new bool[slots.Count];
            for (int index = 0; index < slots.Count; index++)
            {
                long key = ((long)(anchorX + slots[index].X) << 32) | (uint)(anchorY + slots[index].Y);
                if (exact.TryGetValue(key, out int candidate) && (preserveOriginals || !used[candidate]))
                {
                    used[candidate] = true;
                    assigned[index] = true;
                    result[index] = candidate;
                }
            }
            // Remaining slots take the nearest unused candidate. A bucket grid replaces the former scan
            // over all candidates per slot (up to slots x 8192 distance checks per preview). The order
            // is unchanged: squared distance, then tile ID, then candidate index (the former loop kept
            // the first of equal candidates). Rings of buckets are visited until no bucket can hold a
            // candidate at a distance <= the best one, so the same candidate is found.
            var grid = new CandidateGrid(candidates, used);
            for (int slotIndex = 0; slotIndex < slots.Count; slotIndex++)
            {
                if (assigned[slotIndex]) continue;
                FormationPoint slot = slots[slotIndex];
                int best = grid.TakeNearest(anchorX + slot.X, anchorY + slot.Y, tileIds);
                if (best < 0)
                {
                    if (preserveOriginals) return Array.Empty<int>();
                    best = slotIndex % candidates.Count;
                    grid.Remove(best);
                }
                used[best] = true;
                result[slotIndex] = best;
            }
            return result;
        }

        private sealed class CandidateGrid
        {
            private const int BucketSize = 8;
            private readonly IReadOnlyList<FormationPoint> candidates;
            private readonly int minBucketX, minBucketY, width, height;
            private readonly int[][] buckets;
            private readonly int[] counts;
            private readonly int[] bucketOf, positionInBucket;

            internal CandidateGrid(IReadOnlyList<FormationPoint> candidates, bool[] used)
            {
                this.candidates = candidates;
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                foreach (FormationPoint point in candidates)
                {
                    int bx = BucketOf(point.X), by = BucketOf(point.Y);
                    if (bx < minX) minX = bx; if (bx > maxX) maxX = bx;
                    if (by < minY) minY = by; if (by > maxY) maxY = by;
                }
                minBucketX = minX; minBucketY = minY;
                width = maxX - minX + 1; height = maxY - minY + 1;
                counts = new int[width * height];
                bucketOf = new int[candidates.Count];
                positionInBucket = new int[candidates.Count];
                for (int index = 0; index < candidates.Count; index++)
                {
                    int bucket = (BucketOf(candidates[index].Y) - minBucketY) * width + BucketOf(candidates[index].X) - minBucketX;
                    bucketOf[index] = bucket;
                    if (!used[index]) counts[bucket]++;
                }
                buckets = new int[counts.Length][];
                for (int bucket = 0; bucket < counts.Length; bucket++)
                {
                    buckets[bucket] = counts[bucket] == 0 ? Array.Empty<int>() : new int[counts[bucket]];
                    counts[bucket] = 0;
                }
                for (int index = 0; index < candidates.Count; index++)
                {
                    positionInBucket[index] = -1;
                    if (used[index]) continue;
                    int bucket = bucketOf[index];
                    positionInBucket[index] = counts[bucket];
                    buckets[bucket][counts[bucket]++] = index;
                }
            }

            // Floor division, also for coordinates left of or above the map (candidates and slots may be negative).
            private static int BucketOf(int coordinate) => coordinate >= 0 ? coordinate / BucketSize : -((-coordinate + BucketSize - 1) / BucketSize);

            internal void Remove(int index)
            {
                int position = positionInBucket[index];
                if (position < 0) return;
                int bucket = bucketOf[index];
                int last = buckets[bucket][--counts[bucket]];
                buckets[bucket][position] = last;
                positionInBucket[last] = position;
                positionInBucket[index] = -1;
            }

            internal int TakeNearest(int x, int y, IReadOnlyList<int> tileIds)
            {
                int centerX = BucketOf(x) - minBucketX, centerY = BucketOf(y) - minBucketY;
                // Ring r holds buckets whose Chebyshev bucket distance to the center bucket is r.
                int maxRing = Math.Max(Math.Max(Math.Abs(centerX), Math.Abs(width - 1 - centerX)),
                    Math.Max(Math.Abs(centerY), Math.Abs(height - 1 - centerY)));
                long bestDistance = long.MaxValue;
                int best = -1;
                int firstRing = Math.Max(Math.Max(0, Math.Max(-centerX, centerX - width + 1)),
                    Math.Max(0, Math.Max(-centerY, centerY - height + 1)));
                for (int ring = firstRing; ring <= maxRing; ring++)
                {
                    // Every tile of a ring-r bucket lies at least (r - 1) * BucketSize + 1 tiles away along
                    // one axis. Equal distances still matter for the tile-ID tie break, so only a strictly
                    // larger bound ends the search.
                    if (ring > 0 && best >= 0)
                    {
                        long bound = (long)(ring - 1) * BucketSize + 1;
                        if (bound * bound > bestDistance) break;
                    }
                    for (int by = Math.Max(0, centerY - ring); by <= Math.Min(height - 1, centerY + ring); by++)
                    {
                        bool edgeRow = by == centerY - ring || by == centerY + ring;
                        int step = edgeRow || ring == 0 ? 1 : 2 * ring;
                        int left = edgeRow ? Math.Max(0, centerX - ring) : centerX - ring;
                        int right = edgeRow ? Math.Min(width - 1, centerX + ring) : centerX + ring;
                        for (int bx = left; bx <= right; bx += step)
                        {
                            if (bx < 0 || bx >= width) continue;
                            int bucket = by * width + bx;
                            int[] items = buckets[bucket];
                            for (int i = 0, count = counts[bucket]; i < count; i++)
                            {
                                int candidateIndex = items[i];
                                FormationPoint candidate = candidates[candidateIndex];
                                long dx = candidate.X - x;
                                long dy = candidate.Y - y;
                                long distance = dx * dx + dy * dy;
                                if (best < 0 || distance < bestDistance ||
                                    (distance == bestDistance &&
                                     (tileIds[candidateIndex] < tileIds[best] ||
                                      (tileIds[candidateIndex] == tileIds[best] && candidateIndex < best))))
                                {
                                    bestDistance = distance;
                                    best = candidateIndex;
                                }
                            }
                        }
                    }
                }
                if (best >= 0) Remove(best);
                return best;
            }
        }
    }

    internal readonly struct FormationAspectRatio : IEquatable<FormationAspectRatio>
    {
        internal const int MaximumDimension = 10000;
        internal int Width { get; }
        internal int Depth { get; }
        internal bool IsAutomatic => Width == 0 && Depth == 0;
        private FormationAspectRatio(int width, int depth) { Width = width; Depth = depth; }
        internal static bool IsValidPair(int width, int depth) =>
            (width == 0 && depth == 0) ||
            (width >= 1 && width <= MaximumDimension && depth >= 1 && depth <= MaximumDimension);
        internal static FormationAspectRatio Create(int width, int depth)
        {
            if (!IsValidPair(width, depth) || width == 0) return default;
            int a = width, b = depth;
            while (b != 0) { int remainder = a % b; a = b; b = remainder; }
            return new FormationAspectRatio(width / a, depth / a);
        }
        internal static bool TryParse(string value, out FormationAspectRatio aspect)
        {
            aspect = default;
            value = value?.Trim();
            if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(value)) return false;
            int separator = value.IndexOf(':');
            if (separator <= 0 || separator != value.LastIndexOf(':')) return false;
            if (!int.TryParse(value.Substring(0, separator).Trim(), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int width) ||
                !int.TryParse(value.Substring(separator + 1).Trim(), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int depth) ||
                !IsValidPair(width, depth) || width == 0) return false;
            aspect = Create(width, depth);
            return true;
        }
        public override string ToString() => IsAutomatic ? "auto" :
            Width.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            Depth.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public bool Equals(FormationAspectRatio other) => Width == other.Width && Depth == other.Depth;
        public override bool Equals(object value) => value is FormationAspectRatio other && Equals(other);
        public override int GetHashCode() => unchecked(Width * 397 ^ Depth);
        public static bool operator ==(FormationAspectRatio left, FormationAspectRatio right) => left.Equals(right);
        public static bool operator !=(FormationAspectRatio left, FormationAspectRatio right) => !left.Equals(right);
    }

    internal sealed class FormationGestureState
    {
        private readonly FormationKind kind;
        private readonly int count;
        private double wheelRemainder;
        private int lastWheelFrame = -1;
        internal FormationGestureState(FormationKind kind, int count, int direction, FormationAspectRatio aspect = default)
        {
            this.kind = kind;
            this.count = Math.Max(1, Math.Min(FormationAspectRatio.MaximumDimension, count));
            Aspect = kind == FormationKind.Circle || kind == FormationKind.Vanilla ? default : aspect;
            Rows = FormationModel.ResolveGeometryRows(kind, this.count, Aspect);
            Direction = direction & 7;
        }
        internal FormationAspectRatio Aspect { get; private set; }
        internal int Rows { get; private set; }
        internal int Direction { get; private set; }
        internal bool ExplicitDirection { get; private set; }
        internal FormationGestureState WithCount(int admittedCount)
        {
            return new FormationGestureState(kind, Math.Max(1, admittedCount), Direction, Aspect) {
                wheelRemainder = this.wheelRemainder, lastWheelFrame = this.lastWheelFrame,
                ExplicitDirection = this.ExplicitDirection
            };
        }
        internal void ApplyWheel(float delta, int frame)
        {
            if (frame == lastWheelFrame || float.IsNaN(delta) || float.IsInfinity(delta)) return;
            lastWheelFrame = frame;
            if (kind == FormationKind.Circle || kind == FormationKind.Vanilla) return;
            wheelRemainder += delta;
            double steps = Math.Truncate(wheelRemainder);
            wheelRemainder -= steps;
            if (steps == 0) return;
            int rows = (int)Math.Max(1, Math.Min(count, Rows - steps));
            if (rows == Rows) return;
            Rows = rows;
            Aspect = FormationAspectRatio.Create(FormationModel.ResolveWidthForRows(kind, count, rows), rows);
        }
        internal void UpdateDirection(int deltaX, int deltaY, int threshold)
        {
            if (Math.Max(Math.Abs(deltaX), Math.Abs(deltaY)) < threshold) return;
            Direction = FormationModel.QuantizeDirection(deltaX, deltaY, Direction);
            ExplicitDirection = true;
        }
    }

    internal static class FormationModel
    {
        // Re-resolve immutable proportion intent only when count/intent changes, never
        // from the footprint after terrain snapping or an earlier rounded selection.
        internal static int ResolveGeometryRows(FormationKind kind, int count, FormationAspectRatio aspect)
        {
            count = Math.Max(1, Math.Min(FormationAspectRatio.MaximumDimension, count));
            if (kind == FormationKind.Circle || kind == FormationKind.Vanilla || aspect.IsAutomatic)
                return ResolveAutomaticRows(kind, count);
            int low = 1, high = count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if ((long)ResolveWidthForRows(kind, count, middle) * aspect.Depth <= (long)aspect.Width * middle)
                    high = middle;
                else low = middle + 1;
            }
            if (low == 1) return low;
            int previous = low - 1;
            long a = (long)ResolveWidthForRows(kind, count, previous) * aspect.Depth;
            long b = (long)aspect.Width * previous;
            long c = (long)ResolveWidthForRows(kind, count, low) * aspect.Depth;
            long d = (long)aspect.Width * low;
            // Multiplicative error is symmetric for wide/deep shapes. Values are at
            // most 10^8; cross products fit Int64. Equal error prefers fewer rows.
            return Math.Max(a, b) * Math.Min(c, d) <= Math.Max(c, d) * Math.Min(a, b) ? previous : low;
        }

        private static readonly int[] ForwardX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] ForwardY = { -1, -1, 0, 1, 1, 1, 0, -1 };

        internal static FormationKind NormalizeKind(int value) =>
            value >= (int)FormationKind.Vanilla && value <= (int)FormationKind.Circle
                ? (FormationKind)value
                : FormationKind.Vanilla;

        internal static int NormalizeDensity(int value) =>
            value < 1 || value > 4 ? 2 : value;

        internal static RangedPlacementMode NormalizePlacementMode(int value) =>
            value >= (int)RangedPlacementMode.Off && value <= (int)RangedPlacementMode.Center
                ? (RangedPlacementMode)value
                : RangedPlacementMode.Off;

        internal static FormationKind Next(FormationKind kind) =>
            kind == FormationKind.Circle
                ? FormationKind.Vanilla
                : (FormationKind)((byte)kind + 1);

        internal static bool IsNativeVanillaSlotCandidate(
            int relativeX,
            int relativeY,
            int pathDistance,
            int logicFlags,
            int density,
            bool assassinOnly) =>
            pathDistance > 0 && pathDistance < 4000 &&
            (Math.Abs(relativeX) + Math.Abs(relativeY)) % NormalizeDensity(density) == 0 &&
            (!assassinOnly || (logicFlags & 0x10000100) == 0);

        // Spacing of Vanilla's slot selector E1D30 in 11B520's first member loop (FBCB9319, 0x11BEC6..0x11BF1B,
        // bytes pinned by ManualGroupAdmission install; target bit from 0x11B865..0x11B87E): tribe raw +0x5F8
        // nonzero -> 3; target logic flags bit 8 or 28 (wall/structure) or the moat branch -> 1; member type
        // 0x27 + bit of 0x4000380001 -> 4; otherwise 2. Native type numbers: machine contract of that hash.
        internal static int VanillaSlotSpacing(bool tribeWide, uint targetFlags, bool moatBranch, int memberType)
        {
            if (tribeWide) return 3;
            if ((targetFlags & 0x10000100u) != 0 || moatBranch) return 1;
            int bit = memberType - 0x27;
            return (uint)bit <= 0x26 && ((0x4000380001UL >> bit) & 1) != 0 ? 4 : 2;
        }

        internal static bool PassesVanillaSlotSpacing(int relativeX, int relativeY, int spacing) =>
            (Math.Abs(relativeX) + Math.Abs(relativeY)) % spacing == 0;

        internal static int QuantizeDirection(int deltaX, int deltaY, int fallbackSector = 0)
        {
            if (deltaX == 0 && deltaY == 0)
                return fallbackSector & 7;
            double angle = Math.Atan2(deltaY, deltaX);
            int eastClockwise = (int)Math.Round(angle / (Math.PI / 4.0));
            int sector = (eastClockwise + 2) & 7;
            return sector;
        }

        internal static void GetForwardVector(
            int directionSector,
            out int forwardX,
            out int forwardY)
        {
            int sector = directionSector & 7;
            forwardX = ForwardX[sector];
            forwardY = ForwardY[sector];
        }

        internal static List<FormationPoint> OrientNativeSlots(
            IReadOnlyList<FormationPoint> nativeSlots,
            int directionSector)
        {
            int count = nativeSlots?.Count ?? 0;
            var result = new List<FormationPoint>(count);
            if (count == 0)
                return result;
            GetForwardVector(directionSector, out int forwardX, out int forwardY);
            int rightX = -forwardY;
            int rightY = forwardX;
            int maximumProjection = int.MinValue;
            var projections = new int[count];
            for (int index = 0; index < count; index++)
            {
                FormationPoint point = nativeSlots[index];
                projections[index] = point.X * forwardX + point.Y * forwardY;
                maximumProjection = Math.Max(maximumProjection, projections[index]);
            }
            for (int index = 0; index < count; index++)
            {
                FormationPoint point = nativeSlots[index];
                int file = point.X * rightX + point.Y * rightY;
                result.Add(new FormationPoint(
                    point.X,
                    point.Y,
                    maximumProjection - projections[index],
                    file));
            }
            return result;
        }

        internal static int ResolveAutomaticWidth(FormationKind kind, int count)
        {
            if (count <= 1)
                return Math.Max(1, count);
            if (kind == FormationKind.Wedge)
            {
                double wedgeRoot = Math.Sqrt(count);
                return Math.Min(count, Math.Max(3,
                    MakeOdd((int)Math.Ceiling(wedgeRoot * 1.5))));
            }
            if (kind == FormationKind.Circle)
                return ResolveCircleDiameter(count);
            int rows = ResolveAutomaticRows(kind, count);
            return Math.Max(1, Math.Min(count, (count + rows - 1) / rows));
        }

        internal static int ResolveAutomaticRows(FormationKind kind, int count)
        {
            if (count <= 1)
                return Math.Max(1, count);
            double root = Math.Sqrt(count);
            switch (kind)
            {
                case FormationKind.Line:
                    return Math.Min(count, Math.Max(2, (int)Math.Ceiling(root / 2.0)));
                case FormationKind.Column:
                    return Math.Min(count, Math.Max(2, (int)Math.Ceiling(root * 2.0)));
                case FormationKind.Wedge:
                    return CountWedgeRows(count, ResolveAutomaticWidth(kind, count));
                case FormationKind.Circle:
                    return Math.Min(count, ResolveCircleDiameter(count));
                default:
                    return Math.Min(count, Math.Max(1, (int)Math.Ceiling(root)));
            }
        }

        internal static int NormalizeRows(int rows, int count) =>
            Math.Max(1, Math.Min(Math.Max(1, count), rows));

        internal static int ResolveWidthForRows(FormationKind kind, int count, int rows)
        {
            if (kind == FormationKind.Circle || kind == FormationKind.Vanilla)
                return ResolveAutomaticWidth(kind, count);
            rows = NormalizeRows(rows, count);
            if (kind != FormationKind.Wedge || rows == 1)
                return Math.Max(1, (count + rows - 1) / rows);
            long denominator = (long)(rows - 1) * (rows - 1);
            long numerator = (long)(count - rows) * (2 * rows - 3);
            // Exact maximum of BuildRowCounts, including its remainder distribution.
            return 1 + (int)((numerator + denominator - 1) / denominator);
        }

        private static int[] BuildRowCounts(FormationKind kind, int count, int rows)
        {
            rows = NormalizeRows(rows, count);
            var counts = new int[rows];
            if (kind != FormationKind.Wedge || rows == 1)
            {
                for (int rank = 0; rank < rows; rank++)
                    counts[rank] = count / rows + (rank < count % rows ? 1 : 0);
                return counts;
            }
            // Reserve a single apex and at least one unit in every remaining rank.
            for (int rank = 0; rank < rows; rank++) counts[rank] = 1;
            int remaining = count - rows;
            long weight = (long)(rows - 1) * (rows - 1);
            int allocated = 0;
            for (int rank = 1; rank < rows; rank++)
            {
                int extra = (int)((long)remaining * (2 * rank - 1) / weight);
                counts[rank] += extra;
                allocated += extra;
            }
            for (int rank = rows - 1; allocated < remaining; rank--, allocated++)
                counts[rank]++;
            Array.Sort(counts, 1, rows - 1);
            return counts;
        }

        internal static List<FormationPoint> BuildRelativeSlots(
            FormationKind kind,
            int count,
            int rows,
            int density,
            int directionSector)
        {
            var result = new List<FormationPoint>(Math.Max(0, count));
            if (count <= 0)
                return result;

            int normalizedDensity = NormalizeDensity(density);
            int normalizedRows = NormalizeRows(rows, count);
            int sector = directionSector & 7;
            int forwardX = ForwardX[sector];
            int forwardY = ForwardY[sector];
            int rightX = -forwardY;
            int rightY = forwardX;

            if (kind == FormationKind.Vanilla)
                throw new InvalidOperationException(
                    "Vanilla slots require the native pathfinding candidate order.");
            if (kind == FormationKind.Circle)
                BuildCircle(count, normalizedDensity,
                    forwardX, forwardY, rightX, rightY, result);
            else
                BuildRanks(BuildRowCounts(kind, count, normalizedRows), normalizedDensity,
                    forwardX, forwardY, rightX, rightY, result);
            Center(result);
            return result;
        }

        internal static int[] AssignSlotsByRole(
            IReadOnlyList<FormationUnit> units,
            IReadOnlyList<FormationPoint> slots,
            RangedPlacementMode placementMode,
            FormationKind kind = FormationKind.Block)
        {
            int count = Math.Min(units?.Count ?? 0, slots?.Count ?? 0);
            var assignment = new int[count];
            for (int index = 0; index < count; index++)
                assignment[index] = index;
            RangedPlacementMode normalizedMode = NormalizePlacementMode((int)placementMode);
            if (normalizedMode == RangedPlacementMode.Off || count < 2)
                return assignment;

            if (normalizedMode == RangedPlacementMode.Center)
                return AssignSlotsToProtectedCenter(units, slots, count, kind);

            var unitIndices = new List<int>(count);
            for (int index = 0; index < count; index++)
                unitIndices.Add(index);
            unitIndices.Sort((left, right) =>
            {
                int role = RoleOrder(units[left].Role).CompareTo(RoleOrder(units[right].Role));
                return role != 0 ? role : units[left].UnitId.CompareTo(units[right].UnitId);
            });

            var slotIndices = new List<int>(count);
            for (int index = 0; index < count; index++)
                slotIndices.Add(index);
            slotIndices.Sort((left, right) =>
            {
                int rank = slots[left].Rank.CompareTo(slots[right].Rank);
                if (rank != 0)
                    return rank;
                int abs = Math.Abs(slots[left].File).CompareTo(Math.Abs(slots[right].File));
                return abs != 0 ? abs : slots[left].File.CompareTo(slots[right].File);
            });

            for (int order = 0; order < count; order++)
                assignment[unitIndices[order]] = slotIndices[order];
            return assignment;
        }

        private static int[] AssignSlotsToProtectedCenter(
            IReadOnlyList<FormationUnit> units,
            IReadOnlyList<FormationPoint> slots,
            int count,
            FormationKind kind)
        {
            var assignment = new int[count];
            var unitIndices = new List<int>(count);
            var slotIndices = new List<int>(count);
            int maximumRank = 0;
            for (int index = 0; index < count; index++)
            {
                assignment[index] = index;
                unitIndices.Add(index);
                slotIndices.Add(index);
                maximumRank = Math.Max(maximumRank, slots[index].Rank);
            }

            unitIndices.Sort((left, right) =>
            {
                int group = CenterRoleOrder(units[left].Role).CompareTo(
                    CenterRoleOrder(units[right].Role));
                return group != 0 ? group : units[left].UnitId.CompareTo(units[right].UnitId);
            });

            var rowPositions = new int[count];
            var rowCounts = new int[maximumRank + 1];
            // Build the same ascending-index input for each row in one pass. Scanning
            // every slot for every rank makes a deep 10,000-unit column quadratic.
            var rows = new List<int>[maximumRank + 1];
            for (int index = 0; index < count; index++)
            {
                int rank = slots[index].Rank;
                if (rows[rank] == null)
                    rows[rank] = new List<int>();
                rows[rank].Add(index);
            }
            for (int rank = 0; rank <= maximumRank; rank++)
            {
                List<int> row = rows[rank];
                if (row == null)
                    continue;
                row.Sort((left, right) => slots[left].File.CompareTo(slots[right].File));
                rowCounts[rank] = row.Count;
                for (int position = 0; position < row.Count; position++)
                    rowPositions[row[position]] = position;
            }

            slotIndices.Sort((left, right) =>
            {
                if (kind == FormationKind.Circle || kind == FormationKind.Vanilla)
                {
                    long leftCircleRadius = (long)slots[left].X * slots[left].X +
                        (long)slots[left].Y * slots[left].Y;
                    long rightCircleRadius = (long)slots[right].X * slots[right].X +
                        (long)slots[right].Y * slots[right].Y;
                    int radiusOrder = rightCircleRadius.CompareTo(leftCircleRadius);
                    return radiusOrder != 0 ? radiusOrder : left.CompareTo(right);
                }
                int leftDepth = BoundaryDepth(slots[left], rowPositions[left],
                    rowCounts[slots[left].Rank], maximumRank);
                int rightDepth = BoundaryDepth(slots[right], rowPositions[right],
                    rowCounts[slots[right].Rank], maximumRank);
                int depth = leftDepth.CompareTo(rightDepth);
                if (depth != 0)
                    return depth;
                long leftRadius = (long)slots[left].X * slots[left].X +
                    (long)slots[left].Y * slots[left].Y;
                long rightRadius = (long)slots[right].X * slots[right].X +
                    (long)slots[right].Y * slots[right].Y;
                int radius = rightRadius.CompareTo(leftRadius);
                return radius != 0 ? radius : left.CompareTo(right);
            });

            for (int order = 0; order < count; order++)
                assignment[unitIndices[order]] = slotIndices[order];
            return assignment;
        }

        private static int CenterRoleOrder(FormationRole role)
        {
            switch (role)
            {
                case FormationRole.Front: return 0;
                case FormationRole.Neutral: return 1;
                default: return 2;
            }
        }

        private static int BoundaryDepth(
            FormationPoint point,
            int rowPosition,
            int rowCount,
            int maximumRank) => Math.Min(
                Math.Min(point.Rank, maximumRank - point.Rank),
                Math.Min(rowPosition, rowCount - 1 - rowPosition));

        private static int CountWedgeRows(int count, int maximumWidth)
        {
            int produced = 0;
            int rank = 0;
            while (produced < count)
            {
                produced += Math.Min(maximumWidth, 1 + rank * 2);
                rank++;
            }
            return rank;
        }

        private static int ResolveCircleDiameter(int count)
        {
            if (count <= 1)
                return Math.Max(1, count);
            int radius = 0;
            while (CountCirclePoints(radius) < count)
                radius++;
            return radius * 2 + 1;
        }

        private static int CountCirclePoints(int radius)
        {
            int count = 0;
            int squaredRadius = radius * radius;
            for (int y = -radius; y <= radius; y++)
                for (int x = -radius; x <= radius; x++)
                    if (x * x + y * y <= squaredRadius)
                        count++;
            return count;
        }

        private static void BuildCircle(
            int count,
            int spacing,
            int forwardX,
            int forwardY,
            int rightX,
            int rightY,
            List<FormationPoint> destination)
        {
            int radius = (ResolveCircleDiameter(count) - 1) / 2;
            var candidates = new List<CirclePoint>();
            int squaredRadius = radius * radius;
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    int squared = x * x + y * y;
                    if (squared <= squaredRadius)
                        candidates.Add(new CirclePoint(x, y, squared));
                }
            }
            candidates.Sort((left, right) =>
            {
                int distance = left.SquaredRadius.CompareTo(right.SquaredRadius);
                if (distance != 0)
                    return distance;
                int axis = Math.Abs(left.Y).CompareTo(Math.Abs(right.Y));
                if (axis != 0)
                    return axis;
                int y = left.Y.CompareTo(right.Y);
                return y != 0 ? y : left.X.CompareTo(right.X);
            });

            var used = new HashSet<long>();
            if ((count & 1) == 0)
                used.Add(CircleKey(0, 0));
            for (int index = 0; index < candidates.Count && destination.Count < count; index++)
            {
                CirclePoint point = candidates[index];
                long key = CircleKey(point.X, point.Y);
                if (!used.Add(key))
                    continue;
                AddCirclePoint(point.X, point.Y, spacing,
                    forwardX, forwardY, rightX, rightY, radius, destination);
                if (destination.Count >= count || (point.X == 0 && point.Y == 0))
                    continue;
                long oppositeKey = CircleKey(-point.X, -point.Y);
                if (used.Add(oppositeKey))
                    AddCirclePoint(-point.X, -point.Y, spacing,
                        forwardX, forwardY, rightX, rightY, radius, destination);
            }
        }

        private static void AddCirclePoint(
            int localX,
            int localY,
            int spacing,
            int forwardX,
            int forwardY,
            int rightX,
            int rightY,
            int maximumProjection,
            List<FormationPoint> destination)
        {
            // Keep the filled circle on the north-facing integer raster. Facing
            // changes role metadata only, never its footprint or lattice spacing.
            int baseX = localX;
            int baseY = -localY;
            int x = baseX * spacing;
            int y = baseY * spacing;
            int projection = baseX * forwardX + baseY * forwardY;
            int rank = maximumProjection * (Math.Abs(forwardX) + Math.Abs(forwardY)) - projection;
            int file = baseX * rightX + baseY * rightY;
            destination.Add(new FormationPoint(x, y, rank, file));
        }

        private static long CircleKey(int x, int y) =>
            ((long)(uint)x << 32) | (uint)y;

        private readonly struct CirclePoint
        {
            internal CirclePoint(int x, int y, int squaredRadius)
            {
                X = x;
                Y = y;
                SquaredRadius = squaredRadius;
            }
            internal int X { get; }
            internal int Y { get; }
            internal int SquaredRadius { get; }
        }

        private static void BuildRanks(
            int[] rowCounts, int spacing, int forwardX, int forwardY,
            int rightX, int rightY, List<FormationPoint> destination)
        {
            for (int rank = 0; rank < rowCounts.Length; rank++)
            {
                int inRank = rowCounts[rank];
                for (int file = 0; file < inRank; file++)
                {
                    // Quantize the local lattice before rotation, never individual world axes.
                    int lateral = file - (inRank - 1) / 2;
                    int x = (rightX * lateral - forwardX * rank) * spacing;
                    int y = (rightY * lateral - forwardY * rank) * spacing;
                    destination.Add(new FormationPoint(x, y, rank, lateral));
                }
            }
        }

        private static void Center(List<FormationPoint> points)
        {
            if (points.Count == 0)
                return;
            long sumX = 0;
            long sumY = 0;
            for (int index = 0; index < points.Count; index++)
            {
                sumX += points[index].X;
                sumY += points[index].Y;
            }
            int centerX = (int)Math.Round((double)sumX / points.Count);
            int centerY = (int)Math.Round((double)sumY / points.Count);
            for (int index = 0; index < points.Count; index++)
            {
                FormationPoint point = points[index];
                points[index] = new FormationPoint(
                    point.X - centerX,
                    point.Y - centerY,
                    point.Rank,
                    point.File);
            }
        }

        private static int RoleOrder(FormationRole role)
        {
            switch (role)
            {
                case FormationRole.Front: return 0;
                case FormationRole.Protected: return 1;
                case FormationRole.Neutral: return 2;
                default: return 3;
            }
        }

        private static int MakeOdd(int value) => (value & 1) == 0 ? value + 1 : value;

    }

    internal static class FormationPlanHash
    {
        private const ulong OffsetBasis = 14695981039346656037UL;
        private const ulong Prime = 1099511628211UL;

        internal static ulong Begin(int unitCount, RangedPlacementMode placementMode, int rows)
        {
            ulong hash = OffsetBasis;
            AddInt32(ref hash, unitCount);
            AddInt32(ref hash, rows);
            AddByte(ref hash, (byte)FormationModel.NormalizePlacementMode((int)placementMode));
            return hash;
        }

        internal static void AddEntry(
            ref ulong hash,
            int unitId,
            uint globalId,
            int x,
            int y,
            FormationRole role)
        {
            AddInt32(ref hash, unitId);
            AddUInt32(ref hash, globalId);
            AddInt32(ref hash, x);
            AddInt32(ref hash, y);
            AddByte(ref hash, (byte)role);
        }

        private static void AddInt32(ref ulong hash, int value) =>
            AddUInt32(ref hash, unchecked((uint)value));

        private static void AddUInt32(ref ulong hash, uint value)
        {
            AddByte(ref hash, (byte)value);
            AddByte(ref hash, (byte)(value >> 8));
            AddByte(ref hash, (byte)(value >> 16));
            AddByte(ref hash, (byte)(value >> 24));
        }

        private static void AddByte(ref ulong hash, byte value)
        {
            hash ^= value;
            hash *= Prime;
        }
    }

    internal static class FormationOrderMatchModel
    {
        internal static bool Matches(
            int expectedTribeId,
            int expectedX,
            int expectedY,
            int expectedNewOrder,
            int expectedMoveType,
            int actualTribeId,
            int actualX,
            int actualY,
            short actualPatrol,
            bool actualNewOrder,
            int actualMoveType) =>
            actualPatrol == 0 &&
            expectedTribeId == actualTribeId &&
            expectedX == actualX && expectedY == actualY &&
            expectedNewOrder == (actualNewOrder ? 1 : 0) &&
            expectedMoveType == actualMoveType;
    }
}
