using APIShared.ModSettings;
using SHCDESE.API;
using SHCDESE.API.Components.Network;
using SHCDESE.Interop;
using SHCDESE.NoesisUtil;
using SHCDESE.ViewModels;
using Noesis;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;

namespace UnitCosts
{
    public sealed class UnitCostsLobbyViewModel : APIShared.ModSettings.PresetLobbyModSettingsViewModel, IModSettingsStoredSnapshotMigration
    {
        public event Action<string> SettingChanged;

        private bool enableMod = true;
        private string unitCosts = CreateDefaultUnitCosts();
        private string humanExtraUnitCosts = Shared.CostProfiles.Prefix;
        private bool updatingEntries;
        private const string HorseSerializedKey = "HORSE";

        internal static readonly eGoods[] HumanExtraCostGoods =
        {
            eGoods.STORED_GOLD,
            eGoods.STORED_BOWS,
            eGoods.STORED_CROSSBOWS,
            eGoods.STORED_SPEARS,
            eGoods.STORED_PIKES,
            eGoods.STORED_MACES,
            eGoods.STORED_SWORDS,
            eGoods.STORED_LEATHER_ARMOUR,
            eGoods.STORED_METAL_ARMOUR,
            eGoods.STORED_WOOD_PLANKS,
            eGoods.STORED_RAW_HOPS,
            eGoods.STORED_STONE_BLOCKS,
            eGoods.STORED_IRON_INGOTS,
            eGoods.STORED_PITCH_RAW,
            eGoods.STORED_RAW_WHEAT,
            eGoods.STORED_FLOUR,
            eGoods.STORED_FOOD_BREAD,
            eGoods.STORED_FOOD_CHEESE,
            eGoods.STORED_FOOD_MEAT,
            eGoods.STORED_FOOD_FRUIT,
            eGoods.STORED_FOOD_ALE
        };

        private static readonly string[] DefaultUnitKeys =
        {
            "CHIMP_TYPE_ARCHER",
            "CHIMP_TYPE_SPEARMAN",
            "CHIMP_TYPE_MACEMAN",
            "CHIMP_TYPE_XBOWMAN",
            "CHIMP_TYPE_PIKEMAN",
            "CHIMP_TYPE_SWORDSMAN",
            "CHIMP_TYPE_KNIGHT",
            "CHIMP_TYPE_ENGINEER",
            "CHIMP_TYPE_CATAPULT",
            "CHIMP_TYPE_TREBUCHET",
            "CHIMP_TYPE_BATTERING_RAM",
            "CHIMP_TYPE_SIEGE_TOWER",
            "CHIMP_TYPE_PORTABLE_SHIELD",
            "CHIMP_TYPE_MONK",
            "CHIMP_TYPE_LADDERMAN",
            "CHIMP_TYPE_TUNNELER",
            "CHIMP_TYPE_ARAB_BOW",
            "CHIMP_TYPE_ARAB_SLAVE",
            "CHIMP_TYPE_ARAB_SLINGER",
            "CHIMP_TYPE_ARAB_ASSASIN",
            "CHIMP_TYPE_ARAB_HORSEMAN",
            "CHIMP_TYPE_ARAB_SWORDSMAN",
            "CHIMP_TYPE_ARAB_GRENADIER",
            "CHIMP_TYPE_ARAB_BALLISTA",
            "CHIMP_TYPE_BEDOUIN_CAMEL_LANCER",
            "CHIMP_TYPE_BEDOUIN_HEALER",
            "CHIMP_TYPE_BEDOUIN_EUNUCH",
            "CHIMP_TYPE_BEDOUIN_AMBUSHER",
            "CHIMP_TYPE_BEDOUIN_SKIRMISHER",
            "CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL",
            "CHIMP_TYPE_BEDOUIN_SAPPER",
            "CHIMP_TYPE_BEDOUIN_DEMOLISHER"
        };

        protected override string ResolveSettingsUiText(string key, string fallback) =>
            SerpLocalization.Get(key);

        public UnitCostsLobbyViewModel()
        {
            CostEntries = CreateCostEntriesWithCallback(unitCosts);
            ExtraCostHeaders = CreateExtraCostHeaders();
            extraCostEntries = CreateExtraCostEntriesWithCallback(humanExtraUnitCosts);
            RefreshCostEntryToolTips();
            ResetToDefaultCommand = new RelayCommand(ResetToDefault);
        }

        public IReadOnlyList<CostEntryViewModel> CostEntries { get; }
        private readonly IReadOnlyList<ExtraCostEntryViewModel> extraCostEntries;
        private int variantRows;

        public IReadOnlyList<ExtraCostEntryViewModel> ExtraCostEntries
        {
            get
            {
                var catalog = APIShared.Units.UnitCatalog.Entries;
                if (variantRows == catalog.Count) return extraCostEntries;
                var rows = (List<ExtraCostEntryViewModel>)extraCostEntries;
                var saved = ParseSerializedExtraCosts(humanExtraUnitCosts);
                foreach (var variant in catalog)
                {
                    var order = variant.Order;
                    if (!rows.Exists(row => row.Key == order.Key))
                        rows.Add(new ExtraCostEntryViewModel(order.Key, order.ToString(), eChimps.CHIMP_TYPE_NULL,
                            null, saved.TryGetValue(order.Key, out var value) ? value : CreateEmptyExtraCosts(),
                            () => CanMutateSetting(nameof(HumanExtraUnitCosts)), publish: OnExtraEntryChanged));
                }
                variantRows = catalog.Count;
                return extraCostEntries;
            }
        }
        public IReadOnlyList<ExtraCostHeaderViewModel> ExtraCostHeaders { get; }
        public RelayCommand ResetToDefaultCommand { get; }
        public string EnableModText => SerpLocalization.Get(SerpLocalization.EnableMod);
        public string ResetToDefaultText => SerpLocalization.Get(SerpLocalization.ResetToDefault);

        public string TitleText => SerpLocalization.Get(SerpLocalization.UnitCostsTitle);
        public string HelpText => SerpLocalization.Get(SerpLocalization.UnitCostsHelp);
        public string ExtraTitleText => SerpLocalization.Get(SerpLocalization.UnitCostsExtraTitle);
        public string ExtraHelpText => SerpLocalization.Get(SerpLocalization.UnitCostsExtraHelp);
        public string UnitHeaderText => SerpLocalization.Get(SerpLocalization.UnitHeader);
        public string NoWeaponsHeaderText => SerpLocalization.Get(SerpLocalization.UnitCostsNoWeapons);
        public string GoldHeaderText => UnitCostsRuntime.GetLocalizedGoodName(eGoods.STORED_GOLD, "Gold");
        public ImageSource GoldHeaderIcon => GetGoodIconImage(eGoods.STORED_GOLD);
        public string HorseHeaderText => SerpLocalization.Get(SerpLocalization.Horse);
        public ImageSource HorseHeaderIcon => GetResourceImage("UI-Buttons M025");

        [SyncHostOnly]
        public bool EnableMod
        {
            get => enableMod;
            set => Set(ref enableMod, value, nameof(EnableMod));
        }

        [SyncHostOnly]
        public string UnitCosts
        {
            get => unitCosts;
            set
            {
                if (!CanMutateSetting(nameof(UnitCosts)))
                    return;

                if (Equals(unitCosts, value))
                    return;

                unitCosts = value;
                ApplySerializedCostsToEntries(value);
                SettingChanged?.Invoke(nameof(UnitCosts));
                OnPropertyChanged(nameof(UnitCosts));
                OnPropertyChanged(nameof(ProfileCells));
                RefreshExtraCostsAfterNativeGoldChange();
            }
        }

        [SyncHostOnly]
        public string HumanExtraUnitCosts
        {
            get => humanExtraUnitCosts;
            set
            {
                if (!CanMutateSetting(nameof(HumanExtraUnitCosts)))
                    return;

                var next = ConvertChanges(value);
                value = next.ToString();
                if (Equals(humanExtraUnitCosts, value))
                    return;

                adjustments = next;
                humanExtraUnitCosts = value;
                OnPropertyChanged(nameof(ProfileOption));
                OnPropertyChanged(nameof(ProfileCells));
                ApplySerializedExtraCostsToEntries(value);
                SettingChanged?.Invoke(nameof(HumanExtraUnitCosts));
                OnPropertyChanged(nameof(HumanExtraUnitCosts));
            }
        }

        private static Shared.CostProfiles ConvertChanges(string value)
        {
            if (value?.StartsWith(Shared.CostProfiles.Prefix, StringComparison.Ordinal) == true)
                return new Shared.CostProfiles(value, true);
            var next = new Shared.CostProfiles(changes: true);
            foreach (var row in ParseSerializedExtraCosts(value))
            {
                string key = Enum.TryParse(row.Key, true, out eChimps unit) ? unit.ToString() : row.Key;
                foreach (var item in row.Value.Costs) next.Import(key, item.Key.ToString(), item.Value);
                if (row.Value.RequiresHorse) next.Import(key, Shared.CostProfiles.Horse, 1);
            }
            return next;
        }

        public Dictionary<string, byte[]> System_MigrateStoredSnapshot(Dictionary<string, byte[]> snapshot)
        {
            var result = new Dictionary<string, byte[]>(snapshot, snapshot.Comparer);
            if (snapshot.TryGetValue(nameof(HumanExtraUnitCosts), out byte[] bytes))
            {
                string raw = bytes == null ? null : MessagePack.MessagePackSerializer.Deserialize<string>(bytes);
                result[nameof(HumanExtraUnitCosts)] = MessagePack.MessagePackSerializer.Serialize(ConvertChanges(raw).ToString());
            }
            return result;
        }

        private string SelectedTarget => ExtraCostEntries[priceTarget].Key;
        public Visibility ProfileOptionVisible => Enum.TryParse(SelectedTarget, out eChimps unit) && IsHorseCostSupported(unit)
            ? Visibility.Visible : Visibility.Collapsed;
        public bool ProfileOption
        {
            get => adjustments.Read(SelectedTarget, false, Shared.CostProfiles.Horse) == "1";
            set
            {
                if (ProfileOptionVisible == Visibility.Visible)
                    HumanExtraUnitCosts = adjustments.Edit(SelectedTarget, false, Shared.CostProfiles.Horse, value ? "1" : "");
            }
        }

        private volatile Shared.CostProfiles profiles = new Shared.CostProfiles();
        private int priceTarget;
        internal Shared.CostProfiles Profiles => profiles;
        private volatile Shared.CostProfiles adjustments = new Shared.CostProfiles(changes: true);
        internal Shared.CostProfiles Adjustments => adjustments;

        [SyncHostOnly]
        public string PlayerCosts
        {
            get => profiles.ToString();
            set
            {
                if (!CanMutateSetting(nameof(PlayerCosts)) || value == PlayerCosts) return;
                profiles = new Shared.CostProfiles(value);
                SettingChanged?.Invoke(nameof(PlayerCosts));
                OnPropertyChanged(nameof(PlayerCosts));
                OnPropertyChanged(nameof(ProfileCells));
            }
        }

        public string ProfileHumanChange => "±";
        public string ProfileAIChange => "±";
        public string ProfileTitle => SerpLocalization.Get("Costs.Profiles");
        public string ProfileWarning => SerpLocalization.Get("Costs.AIWarning");
        public string ProfileHelp => SerpLocalization.Get("Costs.ProfileHelp");
        public string ProfileHuman => SerpLocalization.Get("Costs.Human");
        public string ProfileAI => SerpLocalization.Get("Costs.AI");
        public IReadOnlyList<string> ProfileTargets
        {
            get
            {
                var names = new List<string>();
                foreach (var row in ExtraCostEntries) names.Add(row.DisplayName ?? row.Key);
                return names;
            }
        }

        public int ProfileIndex
        {
            get => priceTarget;
            set
            {
                if (value < 0 || value >= ExtraCostEntries.Count || value == priceTarget) return;
                priceTarget = value;
                OnPropertyChanged(nameof(ProfileOptionVisible));
                OnPropertyChanged(nameof(ProfileOption));
                OnPropertyChanged(nameof(ProfileIndex));
                OnPropertyChanged(nameof(ProfileCells));
            }
        }

        public IReadOnlyList<Shared.CostProfileCell> ProfileCells
        {
            get
            {
                var cells = new List<Shared.CostProfileCell>();
                var rows = ExtraCostEntries;
                if (priceTarget >= rows.Count) return cells;
                string key = rows[priceTarget].Key;
                CostEntryViewModel row = null;
                foreach (var entry in CostEntries)
                    if (entry.Key == key) { row = entry; break; }
                bool known = Enum.TryParse(key, out eChimps unit);
                int? gold = row != null && row.Gold >= 0 ? row.Gold : known ? UnitCostsRuntime.PreviewGold(unit) : null;
                bool recruit = known && !UnitCostsRuntime.IsTentPurchase(unit);
                string Total(bool ai, string good) => good == nameof(eGoods.STORED_GOLD)
                    ? profiles.Preview(adjustments, key, ai, good, gold, recruit)
                    : profiles.Preview(adjustments, key, ai, good, 0);
                string Read(bool ai, string good) => profiles.Read(key, ai, good);
                string Change(bool ai, string good) => adjustments.Read(key, ai, good);
                void EditChange(bool ai, string good, string amount)
                {
                    if (!CanMutateSetting(nameof(HumanExtraUnitCosts))) return;
                    string result = adjustments.Edit(key, ai, good, amount);
                    if (result != null) HumanExtraUnitCosts = result;
                }
                void Write(bool ai, string good, string amount)
                {
                    if (!CanMutateSetting(nameof(PlayerCosts))) return;
                    string result = profiles.Edit(key, ai, good, amount);
                    if (result != null) PlayerCosts = result;
                }
                foreach (var good in HumanExtraCostGoods)
                    cells.Add(new Shared.CostProfileCell(GetGoodOptionDisplayName(good), good.ToString(), ProfileHelp, Read, Write, Change, EditChange, Total));
                foreach (var good in APIShared.Costs.PurchaseCosts.Goods)
                    cells.Add(new Shared.CostProfileCell(good.DisplayName, good.Key, good.Key + " · " + ProfileHelp, Read, Write, Change, EditChange, Total));
                return cells;
            }
        }

        private void ResetToDefault()
        {
            if (!CanEditHostSettings)
                return;

            EnableMod = true;
            PlayerCosts = string.Empty;
            UnitCosts = CreateDefaultUnitCosts();
            HumanExtraUnitCosts = CreateDefaultHumanExtraUnitCosts();
        }

        private void Set<T>(ref T field, T value, string propertyName)
        {
            if (!CanMutateSetting(propertyName))
                return;

            if (Equals(field, value))
                return;

            field = value;
            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
        }

        public void RefreshLocalizedNames()
        {
            RefreshLocalizedHeaderTexts();
            foreach (ExtraCostHeaderViewModel header in ExtraCostHeaders)
                header.DisplayName = GetGoodOptionDisplayName(header.Good);

            foreach (CostEntryViewModel entry in CostEntries)
            {
                if (!Enum.TryParse(entry.Key, out eChimps unitType))
                    continue;

                entry.DisplayName = UnitCostsRuntime.GetLocalizedUnitName(unitType);
                entry.ToolTip = UnitCostsRuntime.GetUnitSettingsTooltip(unitType);
                entry.RefreshNoWeaponsText();
            }

            foreach (ExtraCostEntryViewModel entry in ExtraCostEntries)
            {
                if (!Enum.TryParse(entry.Key, out eChimps unitType))
                    continue;

                entry.DisplayName = UnitCostsRuntime.GetLocalizedUnitName(unitType);
                entry.ToolTip = UnitCostsRuntime.GetUnitSettingsTooltip(unitType);
                entry.RefreshHorseToolTip();
            }

            RefreshCostEntryToolTips();
            RefreshExtraCostCellToolTips();
        }

        public Dictionary<eChimps, UnitCostValues> ParseUnitCosts()
        {
            Dictionary<eChimps, UnitCostValues> result = new Dictionary<eChimps, UnitCostValues>();
            Dictionary<string, UnitCostValues> parsed = ParseSerializedCosts(unitCosts);
            foreach (KeyValuePair<string, UnitCostValues> entry in parsed)
            {
                if (Enum.TryParse(entry.Key, true, out eChimps unitType))
                    result[unitType] = entry.Value;
            }

            return result;
        }

        public Dictionary<eChimps, UnitExtraCostValues> ParseHumanExtraUnitCosts()
        {
            Dictionary<eChimps, UnitExtraCostValues> result = new Dictionary<eChimps, UnitExtraCostValues>();
            Dictionary<string, UnitExtraCostValues> parsed = ParseSerializedExtraCosts(humanExtraUnitCosts);
            foreach (KeyValuePair<string, UnitExtraCostValues> entry in parsed)
            {
                if (Enum.TryParse(entry.Key, true, out eChimps unitType))
                    result[unitType] = entry.Value;
            }

            return result;
        }

        private void RefreshLocalizedHeaderTexts()
        {
            OnPropertyChanged(nameof(TitleText));
            OnPropertyChanged(nameof(HelpText));
            OnPropertyChanged(nameof(ExtraTitleText));
            OnPropertyChanged(nameof(ExtraHelpText));
            OnPropertyChanged(nameof(UnitHeaderText));
            OnPropertyChanged(nameof(NoWeaponsHeaderText));
            OnPropertyChanged(nameof(GoldHeaderText));
            OnPropertyChanged(nameof(GoldHeaderIcon));
            OnPropertyChanged(nameof(HorseHeaderText));
            OnPropertyChanged(nameof(HorseHeaderIcon));
            RefreshCostEntryToolTips();
        }

        private void RefreshCostEntryToolTips()
        {
            foreach (CostEntryViewModel entry in CostEntries)
                entry.GoldToolTip = FormatCellToolTip(entry.DisplayName, GoldHeaderText);
        }

        private void RefreshExtraCostCellToolTips()
        {
            foreach (ExtraCostEntryViewModel entry in ExtraCostEntries)
            {
                foreach (ExtraCostCellViewModel cell in entry.CostCells)
                    cell.ToolTip = FormatCellToolTip(entry.DisplayName, GetGoodOptionDisplayName(cell.Good));
            }
        }

        private static string FormatCellToolTip(string rowName, string columnName)
        {
            if (string.IsNullOrWhiteSpace(rowName))
                return columnName ?? "";

            if (string.IsNullOrWhiteSpace(columnName))
                return rowName;

            return rowName + " / " + columnName;
        }

        private static string CreateDefaultUnitCosts()
        {
            StringBuilder builder = new StringBuilder("# -1 keeps vanilla gold cost; order is gold,noWeapons (0 or 1)");
            foreach (string key in DefaultUnitKeys)
            {
                builder.AppendLine();
                builder.Append(key);
                builder.Append("=-1,0");
            }

            return builder.ToString();
        }

        private static string CreateDefaultHumanExtraUnitCosts()
        {
            StringBuilder builder = new StringBuilder("# 0 = no extra cost; order is ");
            AppendExtraCostHeaderComment(builder);
            foreach (string key in DefaultUnitKeys)
            {
                builder.AppendLine();
                builder.Append(key);
                builder.Append('=');
                for (int i = 0; i < HumanExtraCostGoods.Length; i++)
                {
                    if (i > 0)
                        builder.Append(',');
                    builder.Append('0');
                }
                builder.Append(",0");
            }

            return builder.ToString();
        }

        private IReadOnlyList<CostEntryViewModel> CreateCostEntriesWithCallback(string serializedCosts)
        {
            Dictionary<string, UnitCostValues> values = ParseSerializedCosts(serializedCosts);
            List<CostEntryViewModel> entries = new List<CostEntryViewModel>(DefaultUnitKeys.Length);
            foreach (string key in DefaultUnitKeys)
            {
                if (!values.TryGetValue(key, out UnitCostValues value))
                    value = new UnitCostValues(-1);

                entries.Add(new CostEntryViewModel(
                    key,
                    FormatDisplayName(key),
                    value,
                    () => CanMutateSetting(nameof(UnitCosts)),
                    OnEntryChanged));
            }

            return entries;
        }

        private IReadOnlyList<ExtraCostHeaderViewModel> CreateExtraCostHeaders()
        {
            List<ExtraCostHeaderViewModel> headers = new List<ExtraCostHeaderViewModel>(HumanExtraCostGoods.Length);
            foreach (eGoods good in HumanExtraCostGoods)
                headers.Add(new ExtraCostHeaderViewModel(good, GetGoodOptionDisplayName(good), null));

            return headers;
        }

        private IReadOnlyList<ExtraCostEntryViewModel> CreateExtraCostEntriesWithCallback(string serializedCosts)
        {
            Dictionary<string, UnitExtraCostValues> values = ParseSerializedExtraCosts(serializedCosts);
            List<ExtraCostEntryViewModel> entries = new List<ExtraCostEntryViewModel>(DefaultUnitKeys.Length);
            foreach (string key in DefaultUnitKeys)
            {
                if (!values.TryGetValue(key, out UnitExtraCostValues value))
                    value = CreateEmptyExtraCosts();

                eChimps unitType = Enum.TryParse(key, out eChimps parsedUnitType) ? parsedUnitType : eChimps.CHIMP_TYPE_NULL;
                entries.Add(new ExtraCostEntryViewModel(
                    key,
                    FormatDisplayName(key),
                    unitType,
                    null,
                    value,
                    () => CanMutateSetting(nameof(HumanExtraUnitCosts)),
                    publish: OnExtraEntryChanged));
            }

            return entries;
        }

        private static Dictionary<string, UnitCostValues> ParseSerializedCosts(string text)
        {
            Dictionary<string, UnitCostValues> result = new Dictionary<string, UnitCostValues>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text))
                return result;

            string[] lines = text.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                string[] keyValue = line.Split(new[] { '=' }, 2);
                if (keyValue.Length != 2)
                    continue;

                string[] costParts = keyValue[1].Split(',');
                if (costParts.Length != 1 && costParts.Length != 2 && costParts.Length != 5)
                    continue;

                string goldText = costParts[costParts.Length == 2 ? 0 : costParts.Length - 1].Trim();
                if (!int.TryParse(goldText, out int gold))
                    continue;

                bool noWeapons = false;
                if (costParts.Length == 2)
                {
                    string flag = costParts[1].Trim();
                    if (flag != "0" && flag != "1")
                        continue;
                    noWeapons = flag == "1";
                }

                result[keyValue[0].Trim()] = new UnitCostValues(gold, noWeapons);
            }

            return result;
        }

        internal static Dictionary<string, UnitExtraCostValues> ParseSerializedExtraCosts(string text)
        {
            Dictionary<string, UnitExtraCostValues> result = new Dictionary<string, UnitExtraCostValues>(StringComparer.OrdinalIgnoreCase);
            if (text?.StartsWith(Shared.CostProfiles.Prefix, StringComparison.Ordinal) == true)
            {
                var changes = new Shared.CostProfiles(text, true);
                foreach (string key in changes.HumanTargets)
                {
                    var amounts = new Dictionary<eGoods, int>();
                    foreach (var item in changes.HumanValues(key))
                        if (Enum.TryParse(item.Key, out eGoods good) && item.Value > 0) amounts[good] = item.Value;
                    result[key] = new UnitExtraCostValues(amounts, changes.Read(key, false, Shared.CostProfiles.Horse) == "1");
                }
                return result;
            }
            if (string.IsNullOrWhiteSpace(text))
                return result;

            string[] lines = text.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                string[] keyValue = line.Split(new[] { '=' }, 2);
                if (keyValue.Length != 2)
                    continue;

                string[] costParts = keyValue[1].Split(',');
                if (costParts.Length != HumanExtraCostGoods.Length &&
                    costParts.Length != HumanExtraCostGoods.Length + 1)
                    continue;

                Dictionary<eGoods, int> costs = new Dictionary<eGoods, int>();
                bool valid = true;
                for (int i = 0; i < HumanExtraCostGoods.Length; i++)
                {
                    if (!int.TryParse(costParts[i].Trim(), out int amount))
                    {
                        valid = false;
                        break;
                    }

                    eGoods good = HumanExtraCostGoods[i];
                    costs[good] = UnitExtraCostValues.ClampCost(good, keyValue[0].Trim().StartsWith("uv.", StringComparison.OrdinalIgnoreCase) ? Math.Max(0, amount) : amount);
                }

                string unitKey = keyValue[0].Trim();
                bool requiresHorse = false;
                if (valid && costParts.Length == HumanExtraCostGoods.Length + 1)
                {
                    if (!int.TryParse(costParts[HumanExtraCostGoods.Length].Trim(), out int horseValue))
                        valid = false;
                    else if (Enum.TryParse(unitKey, true, out eChimps unitType))
                        requiresHorse = UnitExtraHorseCostPolicy.NormalizeHorseRequirement(
                            horseValue,
                            IsHorseCostSupported(unitType));
                }

                if (valid)
                    result[unitKey] = new UnitExtraCostValues(costs, requiresHorse);
            }

            return result;
        }

        private void ApplySerializedCostsToEntries(string text)
        {
            if (updatingEntries)
                return;

            Dictionary<string, UnitCostValues> values = ParseSerializedCosts(text);
            updatingEntries = true;
            try
            {
                foreach (CostEntryViewModel entry in CostEntries)
                {
                    entry.SetCostsFromOwner(values.TryGetValue(entry.Key, out UnitCostValues value)
                        ? value : new UnitCostValues(-1));
                }
            }
            finally
            {
                updatingEntries = false;
            }
        }

        private void ApplySerializedExtraCostsToEntries(string text)
        {
            if (updatingEntries)
                return;

            Dictionary<string, UnitExtraCostValues> values = ParseSerializedExtraCosts(text);
            updatingEntries = true;
            try
            {
                foreach (ExtraCostEntryViewModel entry in ExtraCostEntries)
                {
                    if (values.TryGetValue(entry.Key, out UnitExtraCostValues value))
                        entry.SetCostsFromOwner(value);
                    else
                        entry.SetCostsFromOwner(CreateEmptyExtraCosts());
                }
            }
            finally
            {
                updatingEntries = false;
            }
        }

        private void OnEntryChanged()
        {
            if (updatingEntries)
                return;

            unitCosts = BuildSerializedCosts();
            SettingChanged?.Invoke(nameof(UnitCosts));
            OnPropertyChanged(nameof(UnitCosts));
            OnPropertyChanged(nameof(ProfileCells));
            RefreshExtraCostsAfterNativeGoldChange();
        }

        private void OnExtraEntryChanged(string target, string good, int amount)
        {
            if (!updatingEntries)
                HumanExtraUnitCosts = adjustments.Edit(target, false, good, amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private string BuildSerializedCosts()
        {
            StringBuilder builder = new StringBuilder("# -1 keeps vanilla gold cost; order is gold,noWeapons (0 or 1)");
            foreach (CostEntryViewModel entry in CostEntries)
            {
                builder.AppendLine();
                builder.Append(entry.Key);
                builder.Append('=');
                builder.Append(entry.Gold);
                builder.Append(',');
                builder.Append(entry.NoWeapons ? '1' : '0');
            }

            return builder.ToString();
        }

        // A synchronized snapshot must stay byte-stable throughout lobby admission.
        // Gold changes may clamp the editor view, but only a user edit publishes
        // a new serialized extras row. Runtime prices clamp the final gold to zero.
        internal void RefreshExtraCostsAfterNativeGoldChange()
        {
            ApplySerializedExtraCostsToEntries(humanExtraUnitCosts);
            OnPropertyChanged(nameof(ProfileCells));
        }

        private static void AppendExtraCostHeaderComment(StringBuilder builder)
        {
            for (int i = 0; i < HumanExtraCostGoods.Length; i++)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(HumanExtraCostGoods[i]);
            }
            builder.Append(',');
            builder.Append(HorseSerializedKey);
        }

        private static UnitExtraCostValues CreateEmptyExtraCosts()
        {
            Dictionary<eGoods, int> costs = new Dictionary<eGoods, int>();
            foreach (eGoods good in HumanExtraCostGoods)
                costs[good] = 0;

            return new UnitExtraCostValues(costs, false);
        }

        internal static bool IsHorseCostSupported(eChimps unitType)
        {
            switch (unitType)
            {
                case eChimps.CHIMP_TYPE_KNIGHT:
                case eChimps.CHIMP_TYPE_CATAPULT:
                case eChimps.CHIMP_TYPE_TREBUCHET:
                case eChimps.CHIMP_TYPE_BATTERING_RAM:
                case eChimps.CHIMP_TYPE_SIEGE_TOWER:
                case eChimps.CHIMP_TYPE_PORTABLE_SHIELD:
                case eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                    return false;
                default:
                    return unitType != eChimps.CHIMP_TYPE_NULL;
            }
        }

        private static string GetGoodOptionDisplayName(eGoods good)
        {
            switch (good)
            {
                case eGoods.STORED_BOWS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Bows");
                case eGoods.STORED_CROSSBOWS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Crossbows");
                case eGoods.STORED_SPEARS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Spears");
                case eGoods.STORED_PIKES: return UnitCostsRuntime.GetLocalizedGoodName(good, "Pikes");
                case eGoods.STORED_MACES: return UnitCostsRuntime.GetLocalizedGoodName(good, "Maces");
                case eGoods.STORED_SWORDS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Swords");
                case eGoods.STORED_LEATHER_ARMOUR: return UnitCostsRuntime.GetLocalizedGoodName(good, "Leather Armour");
                case eGoods.STORED_METAL_ARMOUR: return UnitCostsRuntime.GetLocalizedGoodName(good, "Metal Armour");
                case eGoods.STORED_WOOD_PLANKS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Wood");
                case eGoods.STORED_RAW_HOPS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Hops");
                case eGoods.STORED_STONE_BLOCKS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Stone");
                case eGoods.STORED_IRON_INGOTS: return UnitCostsRuntime.GetLocalizedGoodName(good, "Iron");
                case eGoods.STORED_PITCH_RAW: return UnitCostsRuntime.GetLocalizedGoodName(good, "Pitch");
                case eGoods.STORED_RAW_WHEAT: return UnitCostsRuntime.GetLocalizedGoodName(good, "Wheat");
                case eGoods.STORED_GOLD: return UnitCostsRuntime.GetLocalizedGoodName(good, "Gold");
                case eGoods.STORED_FLOUR: return UnitCostsRuntime.GetLocalizedGoodName(good, "Flour");
                case eGoods.STORED_FOOD_BREAD: return UnitCostsRuntime.GetLocalizedGoodName(good, "Bread");
                case eGoods.STORED_FOOD_CHEESE: return UnitCostsRuntime.GetLocalizedGoodName(good, "Cheese");
                case eGoods.STORED_FOOD_MEAT: return UnitCostsRuntime.GetLocalizedGoodName(good, "Meat");
                case eGoods.STORED_FOOD_FRUIT: return UnitCostsRuntime.GetLocalizedGoodName(good, "Fruit");
                case eGoods.STORED_FOOD_ALE: return UnitCostsRuntime.GetLocalizedGoodName(good, "Ale");
                default: return good.ToString();
            }
        }

        private static ImageSource GetGoodIconImage(eGoods good)
        {
            try
            {
                if (!CrusaderDE.MainViewModel.viewModelLoaded)
                    return null;

                return CrusaderDE.MainViewModel.Instance?.getSmallGoodsIcon((int)good);
            }
            catch
            {
                return null;
            }
        }

        private static ImageSource GetUnitIconImage(eChimps unitType)
        {
            switch (unitType)
            {
                case eChimps.CHIMP_TYPE_ARCHER: return GetResourceImage("UI-Buildings O001");
                case eChimps.CHIMP_TYPE_SPEARMAN: return GetResourceImage("UI-Buildings O003");
                case eChimps.CHIMP_TYPE_MACEMAN: return GetResourceImage("UI-Buildings O007");
                case eChimps.CHIMP_TYPE_XBOWMAN: return GetResourceImage("UI-Buildings O009");
                case eChimps.CHIMP_TYPE_PIKEMAN: return GetResourceImage("UI-Buildings O005");
                case eChimps.CHIMP_TYPE_SWORDSMAN: return GetResourceImage("UI-Buildings O011");
                case eChimps.CHIMP_TYPE_KNIGHT: return GetResourceImage("UI-Buildings O013");
                case eChimps.CHIMP_TYPE_ENGINEER: return GetResourceImage("UI-Buildings O017");
                case eChimps.CHIMP_TYPE_CATAPULT: return GetResourceImage("UI-Buildings O023");
                case eChimps.CHIMP_TYPE_TREBUCHET: return GetResourceImage("UI-Buildings O025");
                case eChimps.CHIMP_TYPE_BATTERING_RAM: return GetResourceImage("UI-Buildings O027");
                case eChimps.CHIMP_TYPE_SIEGE_TOWER: return GetResourceImage("UI-Buildings O029");
                case eChimps.CHIMP_TYPE_PORTABLE_SHIELD: return GetResourceImage("UI-Buildings O031");
                case eChimps.CHIMP_TYPE_MONK: return GetResourceImage("UI-Buildings O021");
                case eChimps.CHIMP_TYPE_LADDERMAN: return GetResourceImage("UI-Buildings O015");
                case eChimps.CHIMP_TYPE_TUNNELER: return GetResourceImage("UI-Buildings O033");
                case eChimps.CHIMP_TYPE_ARAB_BOW: return GetResourceImage("UI-Buildings O035");
                case eChimps.CHIMP_TYPE_ARAB_SLAVE: return GetResourceImage("UI-Buildings O037");
                case eChimps.CHIMP_TYPE_ARAB_SLINGER: return GetResourceImage("UI-Buildings O039");
                case eChimps.CHIMP_TYPE_ARAB_ASSASIN: return GetResourceImage("UI-Buildings O041");
                case eChimps.CHIMP_TYPE_ARAB_HORSEMAN: return GetResourceImage("UI-Buildings O043");
                case eChimps.CHIMP_TYPE_ARAB_SWORDSMAN: return GetResourceImage("UI-Buildings O045");
                case eChimps.CHIMP_TYPE_ARAB_GRENADIER: return GetResourceImage("UI-Buildings O047");
                case eChimps.CHIMP_TYPE_ARAB_BALLISTA: return GetResourceImage("UI-Buildings O049");
                case eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER: return GetResourceImage("UI-Buildings O051");
                case eChimps.CHIMP_TYPE_BEDOUIN_HEALER: return GetResourceImage("UI-Buildings O053");
                case eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH: return GetResourceImage("UI-Buildings O055");
                case eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER: return GetResourceImage("UI-Buildings O057");
                case eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER: return GetResourceImage("UI-Buildings O059");
                case eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL: return GetResourceImage("UI-Buildings O061");
                case eChimps.CHIMP_TYPE_BEDOUIN_SAPPER: return GetResourceImage("UI-Buildings O063");
                case eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER: return GetResourceImage("UI-Buildings O065");
                default: return null;
            }
        }

        private static ImageSource GetResourceImage(string key)
        {
            try
            {
                return GUI.GetApplicationResources()?[key] as ImageSource;
            }
            catch
            {
                return null;
            }
        }

        private static string FormatDisplayName(string key)
        {
            const string prefix = "CHIMP_TYPE_";
            string name = key.StartsWith(prefix, StringComparison.Ordinal) ? key.Substring(prefix.Length) : key;
            return name.Replace('_', ' ').ToLowerInvariant();
        }

        public sealed class CostEntryViewModel : INotifyPropertyChanged
        {
            private readonly Func<bool> canEdit;
            private readonly Action changed;
            private string displayName;
            private string toolTip;
            private string goldToolTip;
            private int gold;
            private bool noWeapons;

            public event PropertyChangedEventHandler PropertyChanged;

            public CostEntryViewModel(
                string key,
                string displayName,
                UnitCostValues values,
                Func<bool> canEdit = null,
                Action changed = null)
            {
                Key = key;
                this.displayName = displayName;
                toolTip = key;
                this.canEdit = canEdit;
                this.changed = changed;

                gold = values.Gold;
                IsEuropeanUnit = Enum.TryParse(key, out eChimps unitType) && UnitCostsRuntime.IsEuropeanRecruit(unitType);
                noWeapons = IsEuropeanUnit && values.NoWeapons;
            }

            public string Key { get; }
            public bool IsEuropeanUnit { get; }
            public Visibility NoWeaponsVisibility => IsEuropeanUnit ? Visibility.Visible : Visibility.Collapsed;
            public string NoWeaponsText => SerpLocalization.Get(SerpLocalization.UnitCostsNoWeapons);
            public string NoWeaponsSearchKey => IsEuropeanUnit ? Key + ".NoWeapons" : string.Empty;
            public string NoWeaponsSearchTitle => IsEuropeanUnit ? DisplayName + " / " + NoWeaponsText : string.Empty;
            public string NoWeaponsToolTip => IsEuropeanUnit
                ? string.Format(SerpLocalization.Get(SerpLocalization.UnitCostsNoWeaponsHelp), DisplayName)
                : string.Empty;
            public ImageSource IconImage
            {
                get
                {
                    return Enum.TryParse(Key, out eChimps unitType)
                        ? GetUnitIconImage(unitType)
                        : null;
                }
            }

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(NoWeaponsSearchTitle));
                    OnPropertyChanged(nameof(NoWeaponsToolTip));
                }
            }

            public string ToolTip
            {
                get => toolTip;
                set
                {
                    if (toolTip == value)
                        return;

                    toolTip = value;
                    OnPropertyChanged();
                }
            }

            public string GoldToolTip
            {
                get => goldToolTip;
                set => SetToolTip(ref goldToolTip, value);
            }

            public int Gold { get => gold; set => SetCost(ref gold, value, nameof(Gold), nameof(GoldText)); }
            public bool NoWeapons
            {
                get => noWeapons;
                set
                {
                    if ((canEdit != null && !canEdit()) || !IsEuropeanUnit || noWeapons == value)
                    {
                        OnPropertyChanged();
                        return;
                    }

                    noWeapons = value;
                    OnPropertyChanged();
                    changed?.Invoke();
                }
            }
            public int GoldSlider { get => gold > 1000 ? 1000 : gold; set => Gold = value; }
            public string GoldText { get => gold.ToString(); set => SetTextCost(value, v => Gold = v); }

            public void SetCostsFromOwner(UnitCostValues values)
            {
                Gold = values.Gold;
                bool normalized = IsEuropeanUnit && values.NoWeapons;
                if (noWeapons != normalized)
                {
                    noWeapons = normalized;
                    OnPropertyChanged(nameof(NoWeapons));
                }
            }

            public void RefreshNoWeaponsText()
            {
                OnPropertyChanged(nameof(NoWeaponsText));
                OnPropertyChanged(nameof(NoWeaponsSearchTitle));
                OnPropertyChanged(nameof(NoWeaponsToolTip));
            }

            private void SetTextCost(string value, Action<int> setCost)
            {
                if (!int.TryParse(value, out int parsed))
                {
                    OnPropertyChanged();
                    return;
                }

                setCost(parsed);
            }

            private void SetCost(ref int field, int value, string propertyName, string textPropertyName)
            {
                if (canEdit != null && !canEdit())
                {
                    OnPropertyChanged(textPropertyName);
                    return;
                }

                int clamped = UnitCostValues.ClampCost(value);
                if (field == clamped)
                {
                    if (value != clamped)
                        OnPropertyChanged(textPropertyName);
                    return;
                }

                field = clamped;
                OnPropertyChanged(propertyName);
                OnPropertyChanged(textPropertyName);
                OnPropertyChanged(nameof(GoldSlider));
                changed?.Invoke();
            }

            private void SetToolTip(ref string field, string value, [CallerMemberName] string propertyName = null)
            {
                if (field == value)
                    return;

                field = value;
                OnPropertyChanged(propertyName);
            }

            private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        public sealed class ExtraCostHeaderViewModel : INotifyPropertyChanged
        {
            private string displayName;

            public event PropertyChangedEventHandler PropertyChanged;

            public ExtraCostHeaderViewModel(eGoods good, string displayName, ImageSource iconImage)
            {
                Good = good;
                this.displayName = displayName;
            }

            public eGoods Good { get; }
            public ImageSource IconImage => GetGoodIconImage(Good);

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                }
            }
        }

        public sealed class ExtraCostEntryViewModel : INotifyPropertyChanged
        {
            private readonly Func<bool> canEdit;
            private readonly Action changed;
            private readonly eChimps unitType;
            private string displayName;
            private string toolTip;
            private bool requiresHorse;

            public event PropertyChangedEventHandler PropertyChanged;

            public ExtraCostEntryViewModel(
                string key,
                string displayName,
                eChimps unitType,
                ImageSource iconImage,
                UnitExtraCostValues values,
                Func<bool> canEdit = null,
                Action changed = null, Action<string, string, int> publish = null)
            {
                Key = key;
                this.unitType = unitType;
                this.displayName = displayName;
                toolTip = key;
                this.canEdit = canEdit;
                this.changed = () =>
                {
                    publish?.Invoke(key, Shared.CostProfiles.Horse, requiresHorse ? 1 : 0);
                    changed?.Invoke();
                };
                HorseCostSupported = IsHorseCostSupported(unitType);
                requiresHorse = HorseCostSupported && values.RequiresHorse;
                CostCells = new ObservableCollection<ExtraCostCellViewModel>();
                foreach (eGoods good in HumanExtraCostGoods)
                {
                    ExtraCostCellViewModel cell = null;
                    cell = new ExtraCostCellViewModel(
                        good,
                        values.GetCost(good),
                        canEdit,
                        () =>
                        {
                            publish?.Invoke(key, good.ToString(), cell.Amount);
                            changed?.Invoke();
                        }, key.StartsWith("uv.", StringComparison.Ordinal));
                    CostCells.Add(cell);
                }
            }

            public string Key { get; }
            public ImageSource IconImage => GetUnitIconImage(unitType);
            public ImageSource HorseIcon => GetResourceImage("UI-Buttons M025");
            public ObservableCollection<ExtraCostCellViewModel> CostCells { get; }
            public bool HorseCostSupported { get; }
            public string HorseToolTip => FormatCellToolTip(DisplayName, SerpLocalization.Get(SerpLocalization.Horse));
            public bool RequiresHorse
            {
                get => requiresHorse;
                set
                {
                    if ((canEdit != null && !canEdit()) || !HorseCostSupported || requiresHorse == value)
                    {
                        OnPropertyChanged();
                        return;
                    }

                    requiresHorse = value;
                    OnPropertyChanged();
                    changed?.Invoke();
                }
            }

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HorseToolTip));
                }
            }

            public void RefreshHorseToolTip()
            {
                OnPropertyChanged(nameof(HorseToolTip));
            }

            public string ToolTip
            {
                get => toolTip;
                set
                {
                    if (toolTip == value)
                        return;

                    toolTip = value;
                    OnPropertyChanged();
                }
            }

            public void SetCostsFromOwner(UnitExtraCostValues values)
            {
                foreach (ExtraCostCellViewModel cell in CostCells)
                    cell.SetAmountFromOwner(values.GetCost(cell.Good));

                bool normalizedHorse = HorseCostSupported && values.RequiresHorse;
                if (requiresHorse != normalizedHorse)
                {
                    requiresHorse = normalizedHorse;
                    OnPropertyChanged(nameof(RequiresHorse));
                }
            }

            private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        public sealed class ExtraCostCellViewModel : INotifyPropertyChanged
        {
            private readonly Func<bool> canEdit;
            private readonly Action changed;
            private string toolTip;
            private int amount;

            public event PropertyChangedEventHandler PropertyChanged;

            private readonly bool variant;

            public ExtraCostCellViewModel(
                eGoods good,
                int amount,
                Func<bool> canEdit = null,
                Action changed = null, bool variant = false)
            {
                Good = good;
                this.canEdit = canEdit;
                this.variant = variant;
                this.amount = ClampAmount(amount);
                toolTip = GetGoodOptionDisplayName(good);
                this.changed = changed;
            }

            public eGoods Good { get; }
            public string ToolTip
            {
                get => toolTip;
                set
                {
                    if (toolTip == value)
                        return;

                    toolTip = value;
                    OnPropertyChanged();
                }
            }

            public int Amount { get => amount; set => SetAmount(value, true); }
            public int SliderAmount
            {
                get
                {
                    if (amount < 0)
                        return 0;
                    return amount > 100 ? 100 : amount;
                }
                set => Amount = value;
            }
            public string AmountText { get => amount.ToString(); set => SetTextAmount(value); }

            public void SetAmountFromOwner(int value)
            {
                SetAmount(value, false);
            }

            private void SetTextAmount(string value)
            {
                if (!int.TryParse(value, out int parsed))
                {
                    OnPropertyChanged(nameof(AmountText));
                    return;
                }

                Amount = parsed;
            }

            private void SetAmount(int value, bool notifyOwner)
            {
                if (notifyOwner && canEdit != null && !canEdit())
                {
                    OnPropertyChanged(nameof(AmountText));
                    return;
                }

                int clamped = ClampAmount(value);
                if (amount == clamped)
                {
                    if (value != clamped)
                        OnPropertyChanged(nameof(AmountText));
                    return;
                }

                amount = clamped;
                OnPropertyChanged(nameof(Amount));
                OnPropertyChanged(nameof(SliderAmount));
                OnPropertyChanged(nameof(AmountText));
                if (notifyOwner)
                    changed?.Invoke();
            }

            private int ClampAmount(int value)
            {
                if (variant && value < 0) return 0;
                if (Good == eGoods.STORED_GOLD)
                {
                    if (value < -10000)
                        return -10000;
                }
                else if (value < 0)
                {
                    return 0;
                }

                int maximum = Good == eGoods.STORED_GOLD ? 10000 : 100;
                if (value > maximum)
                    return maximum;

                return value;
            }

            private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

    }
}
