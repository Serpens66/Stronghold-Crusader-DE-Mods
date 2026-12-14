namespace BugfixesAndQoL.VanillaPerformance
{
    internal static class SpriteSheetMemoryBudget
    {
        private const ulong MiB = 1024 * 1024;
        // Leave room for the rest of startup and for changes in usage between snapshots.
        internal const ulong SystemReserve = 512 * MiB;
        internal const ulong GraphicsReserve = 256 * MiB;
        // Conservative allowance for Sprite objects, mesh data and the temporary lookup tables.
        internal const ulong BytesPerSprite = 4096;

        internal static ulong Available(ulong limit, ulong used) => used < limit ? limit - used : 0;

        internal static string Refusal(ulong commit, ulong physical, ulong graphics, ulong textures, ulong spriteStorage)
        {
            // GPU backing can also contribute to system commit; count it against both budgets.
            if (commit < checked(textures + spriteStorage + SystemReserve)) return "insufficient Windows commit";
            if (physical < checked(spriteStorage + SystemReserve)) return "insufficient available RAM";
            if (graphics < checked(textures + GraphicsReserve)) return "insufficient graphics budget";
            return null;
        }
    }
}
