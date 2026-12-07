using System;

namespace WindowsMemoryDiagnostics
{
    internal sealed class HeapTrend
    {
        internal const long Threshold = 256L * 1024 * 1024;
        private readonly long windowTicks;
        private readonly long maxAge;
        private readonly long[] ticks = new long[7];
        private readonly long[] sizes = new long[7];
        private int next, count, collectionCount = -1;

        internal HeapTrend(long ticksPerSecond)
        {
            windowTicks = 20 * ticksPerSecond;
            maxAge = 30 * ticksPerSecond;
        }

        internal long Observe(long time, long used, int collections)
        {
            if (collectionCount != collections)
            {
                collectionCount = collections;
                next = count = 0;
            }

            long growth = 0;
            for (int i = 0; i < count; i++)
            {
                long age = time - ticks[i];
                if (age >= windowTicks && age <= maxAge)
                    growth = Math.Max(growth, used - sizes[i]);
            }

            ticks[next] = time;
            sizes[next] = used;
            next = (next + 1) % ticks.Length;
            count = Math.Min(count + 1, ticks.Length);
            return growth >= Threshold ? growth : 0;
        }
    }
}
