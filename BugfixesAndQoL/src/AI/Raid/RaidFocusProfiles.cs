using System;
using System.Collections.Generic;
using System.Globalization;
using SHCDESE.Interop;

namespace BugfixesAndQoL
{
    internal enum RaidFocus { Native, Food, Industry, HighValue }

    // Parse only when host settings change. No local lord files or random draws on a simulation peer.
    internal sealed class RaidFocusProfiles
    {
        internal static readonly RaidFocusProfiles Empty = new RaidFocusProfiles();
        private readonly Dictionary<uint, RaidFocus> byLord = new Dictionary<uint, RaidFocus>();
        private RaidFocusProfiles() { }

        internal static bool TryParse(string text, out RaidFocusProfiles profiles)
        {
            profiles = Empty;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (text.Length > 512) return false;
            var parsed = new RaidFocusProfiles();
            foreach (string entry in text.Split(','))
            {
                string[] parts = entry.Split('=');
                if (parts.Length != 2) return false;
                string key = parts[0].Trim();
                uint id = 0;
                if (key != "*" && (!uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id == 0))
                    return false;
                string value = parts[1].Trim();
                if (parsed.byLord.ContainsKey(id) ||
                    !Enum.TryParse(value, true, out RaidFocus focus) ||
                    !string.Equals(value, focus.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    !Enum.IsDefined(typeof(RaidFocus), focus)) return false;
                parsed.byLord.Add(id, focus);
            }
            profiles = parsed;
            return true;
        }

        internal RaidFocus ForLord(uint id)
        {
            if (id == 0) return RaidFocus.Native;
            return byLord.TryGetValue(id, out RaidFocus focus) || byLord.TryGetValue(0, out focus)
                ? focus : RaidFocus.Native;
        }

        internal static RaidFocus Category(eStructs type)
        {
            switch (type)
            {
                case eStructs.STRUCT_HUNTERS_HUT:
                case eStructs.STRUCT_BAKERS_WORKSHOP:
                case eStructs.STRUCT_BREWERS_WORKSHOP:
                case eStructs.STRUCT_GRANARY:
                case eStructs.STRUCT_INN:
                case eStructs.STRUCT_WHEATFARM:
                case eStructs.STRUCT_HOPSFARM:
                case eStructs.STRUCT_APPLEFARM:
                case eStructs.STRUCT_CATTLEFARM:
                case eStructs.STRUCT_MILL: return RaidFocus.Food;
                case eStructs.STRUCT_WOODCUTTERS_HUT:
                case eStructs.STRUCT_OXEN_BASE:
                case eStructs.STRUCT_IRON_MINE:
                case eStructs.STRUCT_PITCH_DIGGER:
                case eStructs.STRUCT_QUARRY:
                case eStructs.STRUCT_QUARRYPILE:
                case eStructs.STRUCT_OIL_SMELTER:
                case eStructs.STRUCT_FLETCHERS_WORKSHOP:
                case eStructs.STRUCT_BLACKSMITHS_WORKSHOP:
                case eStructs.STRUCT_POLETURNERS_WORKSHOP:
                case eStructs.STRUCT_ARMOURERS_WORKSHOP:
                case eStructs.STRUCT_TANNERS_WORKSHOP: return RaidFocus.Industry;
                case eStructs.STRUCT_BARRACKS_WOOD:
                case eStructs.STRUCT_BARRACKS_STONE:
                case eStructs.STRUCT_GOODS_YARD:
                case eStructs.STRUCT_ARMOURY:
                case eStructs.STRUCT_ENGINEERS_GUILD:
                case eStructs.STRUCT_TUNNELLERS_GUILD:
                case eStructs.STRUCT_TRADEPOST:
                case eStructs.STRUCT_STABLES:
                case eStructs.STRUCT_CHURCH1:
                case eStructs.STRUCT_CHURCH2:
                case eStructs.STRUCT_CHURCH3: return RaidFocus.HighValue;
                default: return RaidFocus.Native;
            }
        }
    }
}
