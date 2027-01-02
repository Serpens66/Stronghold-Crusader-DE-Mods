using System;
using System.Runtime.CompilerServices;
namespace Pathfinding.UnitCommands
{
    /// <summary>Host-synchronized command policy supplied by the main mod.</summary>
    internal interface IUnitCommandSettings
    {
        /// <summary>Master activation.</summary>
        bool EnableMod { get; }
        /// <summary>Improve human commands using existing native paths.</summary>
        bool EnableImprovedManualUnitCommands { get; }
        bool EnableAllMeleeAttack { get; }
        /// <summary>Independent moat work policy.</summary>
        bool EnableImprovedMoatFilling { get; }
        /// <summary>Independent formation policy.</summary>
        bool EnableMoveFormationEnhancements { get; }
        /// <summary>Siege towers may also dock at diagonal walls (host, default off).</summary>
        bool EnableDiagonalSiegeTowerDocking { get; }
        /// <summary>Local switch for result-identical replacements of Vanilla code (not synchronized).</summary>
        bool VanillaPerformanceOptimizationsActive { get; }
    }
    internal interface IMoatSearchKernel
    {
        long Expanded { get; }
        long Searches { get; }
        long FieldHits { get; }
        int CachedFields { get; }
        bool LastSearchBudgetExceeded { get; }
        void Invalidate();
        int Direction(int from, int to);
        bool Search(int start, int destination, long ground, long moat, int maximumEdges,
            bool requireMoat, bool excludeStructures, MoatSearchLimit[] limits,
            bool shareField, out int[] path, int maximumExpanded = int.MaxValue);
    }
}
