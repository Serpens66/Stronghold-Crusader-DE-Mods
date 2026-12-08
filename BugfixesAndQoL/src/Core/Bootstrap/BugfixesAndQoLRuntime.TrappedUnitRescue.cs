using SHCDESE.API.LowLevel;
using BugfixesAndQoL.TrappedUnitRescue;

namespace BugfixesAndQoL
{
    public sealed partial class BugfixesAndQoLRuntime
    {
        private TrappedUnitRescueFeature trappedUnitRescueFeature;

        private TrappedUnitRescueFeature EnsureTrappedUnitRescueFeature() =>
            trappedUnitRescueFeature ?? (trappedUnitRescueFeature = new TrappedUnitRescueFeature(
                BugfixesAndQoLPlugin.PluginGuid, log,
                () => settings.EnableMod && settings.EnableTrappedUnitRescue,
                () => settings.EnableFixesModCorrections));

        private void InitializeTrappedUnitRescue(CrusaderLibraryLoadContext context)
        {
            var feature = EnsureTrappedUnitRescueFeature();
            feature.Initialize(context);
            // A lifecycle replay may have arrived before native initialization.
            feature.ApplySettings();
        }
    }
}
