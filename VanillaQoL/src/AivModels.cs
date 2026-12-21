using System;
using System.Collections.Generic;
using System.Linq;

namespace VanillaQoL
{
    public enum AivItemCategory
    {
        Unknown,
        Building,
        Keep,
        HighWallPath,
        LowWallPath,
        CrenelPath,
        Stair,
        PitchDitchPath,
        MoatPath,
        Trap
    }

    public enum AivVisualGroup
    {
        Unknown,
        GeneralBuilding,
        Housing,
        Food,
        Industry,
        Storage,
        Military,
        Defense,
        Civic,
        PositiveFear,
        NegativeFear,
        Water
    }

    public sealed class AivMapperInfo
    {
        public AivMapperInfo(
            int value,
            string name,
            AivItemCategory category,
            bool isKnown,
            int? footprintSize = null,
            AivVisualGroup visualGroup = AivVisualGroup.Unknown,
            string displayName = null)
        {
            Value = value;
            Name = name ?? $"UNKNOWN_MAPPER_{value}";
            Category = category;
            IsKnown = isKnown;
            FootprintSize = footprintSize;
            VisualGroup = visualGroup;
            DisplayName = displayName ?? Name;
        }

        public int Value { get; }
        public string Name { get; }
        public AivItemCategory Category { get; }
        public bool IsKnown { get; }
        public int? FootprintSize { get; }
        public AivVisualGroup VisualGroup { get; }
        public string DisplayName { get; }
    }

}
