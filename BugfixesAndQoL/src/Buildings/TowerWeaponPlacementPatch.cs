// Feature: Place a Mangonel or Ballista on a tower whose roof is full of units.
//
// Native baseline FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2
// (TOWER_DEVICE_PLACEMENT.md): FUN_180090CD0 rejects the tile under the cursor when its unit occupancy
// head is not zero, separately for hover and click. Only this local input rule reads the occupancy;
// Chore 42, which every player executes, does not, and Vanilla already accepts the same tower through a
// free roof tile. The weapon always goes to the building begin tile plus 2, so units keep their places.
//
// When enabled, only the JNE behind each occupancy compare is skipped. The replayed compare is harmless:
// the following Vanilla compare overwrites its flags. Owner, tower type, roof tile, existing weapon and
// costs stay Vanilla rules. The Brazier has no unit check and needs no hook.
using RedBird.Core.Memory;
using System;

namespace BugfixesAndQoL
{
    internal sealed class TowerWeaponPlacementPatch : IDisposable
    {
        private const string OccupancyCompare = "66 41 39 B4 54 00 6C BF 00 ";
        private const string HoverBytes = OccupancyCompare + "75 0F B8 05 00 00 00";
        private const int MinimumHookSize = 14;
        private const int HoverDisplacedBytes = 16;
        private const int ClickDisplacedBytes = 15;
        private const int OccupancyJumpIndex = 1;

        private readonly PermanentInstructionSkipPatch patch;

        internal TowerWeaponPlacementPatch(ScanRegion region, ReadOnlySpan<byte> memory, ulong libraryBase, bool referenceHashMatches)
        {
            if (!referenceHashMatches)
                throw new InvalidOperationException("Tower weapon placement requires the audited CrusaderDE.dll hash.");
            patch = new PermanentInstructionSkipPatch(region,
                Site(memory, libraryBase, 0x90DF0, HoverBytes, HoverDisplacedBytes, "Mangonel tower hover occupancy"),
                Site(memory, libraryBase, 0x90E8D, OccupancyCompare + "0F 85 4F 11 00 00", ClickDisplacedBytes, "Mangonel tower click occupancy"),
                Site(memory, libraryBase, 0x90FFB, HoverBytes, HoverDisplacedBytes, "Ballista tower hover occupancy"),
                Site(memory, libraryBase, 0x91098, OccupancyCompare + "0F 85 44 0F 00 00", ClickDisplacedBytes, "Ballista tower click occupancy"));
        }

        internal void SetEnabled(bool enabled) => patch.SetEnabled(enabled);

        // A published hook stays installed for the process lifetime and is only switched off.
        public void Dispose() => patch.Dispose();

        private static PermanentInstructionSkipPatch.Site Site(ReadOnlySpan<byte> memory, ulong libraryBase, int rva,
            string bytes, int displacedBytes, string label)
        {
            // The audited hash is required above, so the reference bytes are compared without a scan.
            if (Shared.NativePatternResolver.ResolveUnique(memory, bytes, rva, true, label).Rva != rva)
                throw new InvalidOperationException(label + " does not match the audited Vanilla bytes.");
            return new PermanentInstructionSkipPatch.Site(libraryBase + (ulong)rva, MinimumHookSize, displacedBytes,
                OccupancyJumpIndex, 1, label);
        }
    }
}
