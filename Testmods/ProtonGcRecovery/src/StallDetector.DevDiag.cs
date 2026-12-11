namespace ProtonGcRecovery
{
    internal readonly struct CollectorState
    {
        internal readonly ulong StackBytes, Threshold;
        internal readonly bool Disabled, AutomaticDisabled;

        internal CollectorState(ulong stackBytes, ulong threshold, bool disabled, bool automaticDisabled)
        {
            StackBytes = stackBytes;
            Threshold = threshold;
            Disabled = disabled;
            AutomaticDisabled = automaticDisabled;
        }

        // Bug #59333 produced a wrapped 64-bit total and an exabyte-range threshold.
        // Check both so a legitimate pause in automatic collection cannot trigger a full GC.
        internal bool HasWrappedThreshold => !Disabled && !AutomaticDisabled &&
            StackBytes >= (1UL << 63) && Threshold >= (1UL << 50);
    }

    internal sealed class StallDetector
    {
        private readonly long ticksPerSecond;
        private long previousSample, since, firstUsed;
        private int baselineCount;
        private bool hasBaseline;

        internal StallDetector(long ticksPerSecond) => this.ticksPerSecond = ticksPerSecond;

        internal bool Observe(long now, long used, int count, bool enabled)
        {
            if (!enabled || used <= 0 || count < 0)
            {
                hasBaseline = false;
                return false;
            }

            if (!hasBaseline || count != baselineCount || used < firstUsed || now - previousSample > 10 * ticksPerSecond)
            {
                hasBaseline = true;
                baselineCount = count;
                since = now;
                firstUsed = used;
            }
            previousSample = now;
            return now - since >= 20 * ticksPerSecond && used - firstUsed >= 64 * 1024 * 1024;
        }
    }
}
