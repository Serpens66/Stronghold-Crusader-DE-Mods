using System;
using System.Threading;
using APIShared.Modifiers;
using BepInEx.Logging;
using RedBird.Core.Memory;

namespace ExtraFeatures
{
    // APIShared owns the Disease comparison. This provider only supplies the host rule
    // and the synchronized exceptions identified by the existing projectile tracker.
    internal sealed class PlagueDurationPatch
    {
        public const double MinimumMultiplier = 0.5;
        public const double MaximumMultiplier = 40.0;
        private const int VanillaLifetime = 800;
        private readonly AiFlagDiseaseTracker aiFlagDiseaseTracker;
        private int expectedLifetime = VanillaLifetime;
        private volatile bool disposed;

        public PlagueDurationPatch(ManualLogSource log, IntPtr libraryHandle, ScanRegion region,
            ReadOnlySpan<byte> memory, bool referenceHashMatches)
        {
            if (!GameplayEffects.TryRegisterDiseaseDuration(
                () => Volatile.Read(ref expectedLifetime),
                id => !disposed && aiFlagDiseaseTracker != null && aiFlagDiseaseTracker.IsTracked(id),
                out var reason))
                throw new InvalidOperationException(reason);

            aiFlagDiseaseTracker = new AiFlagDiseaseTracker(log, libraryHandle, region, memory, referenceHashMatches);
            aiFlagDiseaseTracker.RegisterProjectileResync();
        }

        public void Apply(double multiplier, bool enabled)
        {
            if (disposed) throw new ObjectDisposedException(nameof(PlagueDurationPatch));
            Volatile.Write(ref expectedLifetime, ResolveLifetime(multiplier, enabled));
        }

        internal static int ResolveLifetime(double multiplier, bool enabled)
        {
            if (!enabled || double.IsNaN(multiplier) || double.IsInfinity(multiplier)) return VanillaLifetime;
            double bounded = Math.Max(MinimumMultiplier, Math.Min(MaximumMultiplier, multiplier));
            return (int)Math.Round(VanillaLifetime * bounded, MidpointRounding.AwayFromZero);
        }

        public void Deactivate()
        {
            Volatile.Write(ref expectedLifetime, VanillaLifetime);
            disposed = true;
        }

        public bool TryRegisterVanillaFlagDisease(int projectileId) =>
            !disposed && aiFlagDiseaseTracker.TryTrackExternalDiseaseFlag(projectileId);
    }
}
