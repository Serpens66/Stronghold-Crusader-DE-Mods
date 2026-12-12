namespace ProtonGcRecovery
{
    internal readonly struct CollectorState
    {
        private const ulong WrappedStackMinimum = 1UL << 63;
        private const ulong ImpossibleThreshold = 1UL << 50;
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
            StackBytes >= WrappedStackMinimum && Threshold >= ImpossibleThreshold;

        internal bool HasSaneThreshold => !Disabled && !AutomaticDisabled &&
            StackBytes < WrappedStackMinimum && Threshold < ImpossibleThreshold;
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

    internal sealed class RecoveryEpisode
    {
        private readonly long ticksPerSecond;
        private long nextAttempt, confirmationDeadline;
        private int episodeAttempts, postCollectionCount;
        private bool warningSent;

        internal RecoveryEpisode(long ticksPerSecond) => this.ticksPerSecond = ticksPerSecond;

        internal bool InProgress => episodeAttempts > 0;

        internal bool RetryLimitReached => episodeAttempts >= 2;

        internal bool CanAttempt(long now) => !RetryLimitReached && now >= nextAttempt;

        internal void CompleteAttempt(long now, int count)
        {
            episodeAttempts++;
            postCollectionCount = count;
            confirmationDeadline = now + 30 * ticksPerSecond;
            nextAttempt = now + 60 * ticksPerSecond;
        }

        internal bool HasLaterCollection(int count) => InProgress && count != postCollectionCount;

        internal bool ConfirmProgress(int count, CollectorState state)
        {
            if (!HasLaterCollection(count) || !state.HasSaneThreshold) return false;
            episodeAttempts = 0;
            warningSent = false;
            return true;
        }

        internal bool TakeWarning(long now)
        {
            if (!InProgress || warningSent || now < confirmationDeadline) return false;
            warningSent = true;
            return true;
        }
    }
}
