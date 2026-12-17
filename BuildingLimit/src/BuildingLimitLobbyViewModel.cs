using APIShared.ModSettings;
using SHCDESE.API.Components.Network;
using SHCDESE.Interop;
using SHCDESE.NoesisUtil;
using SHCDESE.ViewModels;
using BepInEx.Bootstrap;
using Noesis;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;

namespace BuildingLimit
{
    public sealed class BuildingLimitLobbyViewModel : APIShared.ModSettings.PresetLobbyModSettingsViewModel
    {
        public event Action<string> SettingChanged;

        private bool enableMod = true;
        private string buildingLimits = DefaultBuildingLimits;
        private bool updatingEntries;

        public const string DefaultBuildingLimits = @"# -1 = unlimited
MAPPER_WOODSMAN=-1
MAPPER_HUNTER=-1
MAPPER_OXENBASE=-1
MAPPER_QUARRY=-1
MAPPER_IRON_MINE=-1
MAPPER_PITCH_WORKINGS=-1
MAPPER_WHEATFARM=-1
MAPPER_HOPSFARM=-1
MAPPER_APPLEFARM=-1
MAPPER_CATTLEFARM=-1
MAPPER_MILL=-1
MAPPER_BAKER=-1
MAPPER_BREWER=-1
MAPPER_HOVEL=-1
MAPPER_GRANARY=-1
MAPPER_STORES=-1
MAPPER_ARMOURY=-1
MAPPER_INN=-1
MAPPER_HEALER=-1
MAPPER_FLETCHER=-1
MAPPER_POLETURNER=-1
MAPPER_BLACKSMITH=-1
MAPPER_ARMOURER=-1
MAPPER_TANNER=-1
MAPPER_STABLES=-1
MAPPER_OIL_SMELTER=-1
MAPPER_WELL=-1
MAPPER_WATERPOT=-1
MAPPER_CHURCH1=-1
MAPPER_CHURCH2=-1
MAPPER_CHURCH3=-1
MAPPER_TOWER1=-1
MAPPER_TOWER2=-1
MAPPER_TOWER3=-1
MAPPER_TOWER4=-1
MAPPER_TOWER5=-1
MAPPER_GATE_MAIN=-1
MAPPER_GATE_INNER=-1
MAPPER_GATE_WOOD=-1
MAPPER_DRAWBRIDGE=-1
MAPPER_KILLING_PIT=-1
MAPPER_BRAZIER=-1
MAPPER_MANGONEL=-1
MAPPER_BALLISTA=-1
MAPPER_MAYPOLE=-1
MAPPER_GALLOWS=-1
MAPPER_STOCKS=-1
MAPPER_GARDEN1=-1
MAPPER_CESS_PIT1=-1
MAPPER_BURNING_STAKE=-1
MAPPER_GIBBET=-1
MAPPER_DUNGEON=-1
MAPPER_RACK_STRETCHING=-1
MAPPER_CHOPPING_BLOCK=-1
MAPPER_DUNKING_STOOL=-1
MAPPER_DOG_CAGE=-1
MAPPER_STATUE1=-1
MAPPER_SHRINE1=-1
MAPPER_DANCING_BEAR=-1
MAPPER_POND1=-1";

        protected override string ResolveSettingsUiText(string key, string fallback) =>
            SerpLocalization.Get(key);

        public BuildingLimitLobbyViewModel()
        {
            limitEntries = CreateLimitEntriesWithCallback(DefaultBuildingLimits);
            ResetToDefaultCommand = new RelayCommand(ResetToDefault);
        }

        private readonly IReadOnlyList<LimitEntryViewModel> limitEntries;
        private int variantRows;

        public IReadOnlyList<LimitEntryViewModel> LimitEntries
        {
            get
            {
                var catalog = APIShared.Buildings.Variants.BuildingVariants.Entries;
                if (variantRows == catalog.Count) return limitEntries;
                var rows = (List<LimitEntryViewModel>)limitEntries;
                var saved = ParseSerializedLimits(buildingLimits);
                foreach (var variant in catalog)
                {
                    var order = variant.Order;
                    if (!rows.Exists(row => row.Key == order.Key))
                        rows.Add(new LimitEntryViewModel(order.Key, order.ToString(), null,
                            saved.TryGetValue(order.Key, out int limit) ? limit : -1,
                            () => CanMutateSetting(nameof(BuildingLimits)), OnEntryChanged));
                }
                variantRows = catalog.Count;
                return limitEntries;
            }
        }

        public RelayCommand ResetToDefaultCommand { get; }
        public string EnableModText => SerpLocalization.Get(SerpLocalization.EnableMod);
        public string ResetToDefaultText => SerpLocalization.Get(SerpLocalization.ResetToDefault);
        public string TitleText => SerpLocalization.Get(SerpLocalization.BuildingLimitsTitle);
        public string HelpText => SerpLocalization.Get(SerpLocalization.BuildingLimitsHelp);
        public string CrusaderDeTweakerWarningText => SerpLocalization.Get(SerpLocalization.BuildingLimitCrusaderDeTweakerWarning);
        public Visibility CrusaderDeTweakerWarningVisibility =>
            Chainloader.PluginInfos.ContainsKey(BuildingLimitPlugin.CrusaderDeTweakerGuid)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public void RefreshLocalizedNames()
        {
            Dictionary<eMappers, BuildingLimitDefinition> definitions = BuildingLimitRuntime.CreateBuildingLimitDefinitions();
            foreach (LimitEntryViewModel entry in LimitEntries)
            {
                if (Enum.TryParse(entry.Key, out eMappers mapper) &&
                    definitions.TryGetValue(mapper, out BuildingLimitDefinition definition))
                {
                    entry.DisplayName = BuildingLimitRuntime.GetLocalizedBuildingName(definition);
                }
            }
        }

        [SyncHostOnly]
        public bool EnableMod
        {
            get => enableMod;
            set => Set(ref enableMod, value, nameof(EnableMod));
        }

        [SyncHostOnly]
        public string BuildingLimits
        {
            get => buildingLimits;
            set
            {
                if (!CanMutateSetting(nameof(BuildingLimits)))
                    return;

                if (Equals(buildingLimits, value))
                    return;

                buildingLimits = value;
                ApplySerializedLimitsToEntries(value);
                SettingChanged?.Invoke(nameof(BuildingLimits));
                OnPropertyChanged(nameof(BuildingLimits));
            }
        }

        private void ResetToDefault()
        {
            if (!CanEditHostSettings)
                return;

            EnableMod = true;
            BuildingLimits = DefaultBuildingLimits;
        }

        private static IReadOnlyList<LimitEntryViewModel> CreateLimitEntries(string serializedLimits)
        {
            Dictionary<string, int> values = ParseSerializedLimits(serializedLimits);
            List<LimitEntryViewModel> entries = new List<LimitEntryViewModel>();
            string[] lines = DefaultBuildingLimits.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                string[] parts = line.Split(new[] { '=' }, 2);
                if (parts.Length != 2)
                    continue;

                string key = parts[0].Trim();
                values.TryGetValue(key, out int value);
                entries.Add(new LimitEntryViewModel(key, FormatDisplayName(key), null, value));
            }

            return entries;
        }

        internal static Dictionary<string, int> ParseSerializedLimits(string text)
        {
            Dictionary<string, int> result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text))
                return result;

            string[] lines = text.Split(new[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                string[] parts = line.Split(new[] { '=' }, 2);
                if (parts.Length != 2 || !int.TryParse(parts[1].Trim(), out int value))
                    continue;

                result[parts[0].Trim()] = ClampLimit(value);
            }

            return result;
        }

        private void ApplySerializedLimitsToEntries(string text)
        {
            if (updatingEntries)
                return;

            Dictionary<string, int> values = ParseSerializedLimits(text);
            updatingEntries = true;
            try
            {
                foreach (LimitEntryViewModel entry in LimitEntries)
                {
                    if (values.TryGetValue(entry.Key, out int value))
                        entry.SetLimitFromOwner(value);
                    else if (entry.Key.StartsWith("bv.", StringComparison.Ordinal))
                        entry.SetLimitFromOwner(-1);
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

            buildingLimits = BuildSerializedLimits();
            SettingChanged?.Invoke(nameof(BuildingLimits));
            OnPropertyChanged(nameof(BuildingLimits));
        }

        private string BuildSerializedLimits()
        {
            var retained = ParseSerializedLimits(buildingLimits);
            StringBuilder builder = new StringBuilder("# -1 = unlimited");
            foreach (LimitEntryViewModel entry in LimitEntries)
            {
                builder.AppendLine();
                builder.Append(entry.Key);
                builder.Append('=');
                builder.Append(entry.Limit);
                retained.Remove(entry.Key);
            }
            foreach (var pair in retained)
                if (pair.Key.StartsWith("bv.", StringComparison.Ordinal))
                    builder.AppendLine().Append(pair.Key).Append('=').Append(pair.Value);

            return builder.ToString();
        }

        private static string FormatDisplayName(string key)
        {
            const string prefix = "MAPPER_";
            string name = key.StartsWith(prefix, StringComparison.Ordinal) ? key.Substring(prefix.Length) : key;
            return name.Replace('_', ' ').ToLowerInvariant();
        }

        private static int ClampLimit(int value)
        {
            if (value < -1)
                return -1;
            if (value > 5000)
                return 5000;
            return value;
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

        private static ImageSource GetBuildingIconImage(string key)
        {
            switch (key)
            {
                case "MAPPER_WOODSMAN": return GetResourceImage("UI-Buildings D003");
                case "MAPPER_HUNTER": return GetResourceImage("UI-Buildings E001");
                case "MAPPER_OXENBASE": return GetResourceImage("UI-Buildings D007");
                case "MAPPER_QUARRY": return GetResourceImage("UI-Buildings D005");
                case "MAPPER_IRON_MINE": return GetResourceImage("UI-Buildings D009");
                case "MAPPER_PITCH_WORKINGS": return GetResourceImage("UI-Buildings D011");
                case "MAPPER_WHEATFARM": return GetResourceImage("UI-Buildings E007");
                case "MAPPER_HOPSFARM": return GetResourceImage("UI-Buildings E009");
                case "MAPPER_APPLEFARM": return GetResourceImage("UI-Buildings E005");
                case "MAPPER_CATTLEFARM": return GetResourceImage("UI-Buildings E003");
                case "MAPPER_MILL": return GetResourceImage("UI-Buildings J005");
                case "MAPPER_BAKER": return GetResourceImage("UI-Buildings J003");
                case "MAPPER_BREWER": return GetResourceImage("UI-Buildings J007");
                case "MAPPER_HOVEL": return GetResourceImage("UI-Buildings F001");
                case "MAPPER_GRANARY": return GetResourceImage("UI-Buildings J001");
                case "MAPPER_STORES": return GetResourceImage("UI-Buildings D001");
                case "MAPPER_ARMOURY": return GetResourceImage("UI-Buildings C013");
                case "MAPPER_INN": return GetResourceImage("UI-Buildings J009");
                case "MAPPER_HEALER": return GetResourceImage("UI-Buildings F009");
                case "MAPPER_FLETCHER": return GetResourceImage("UI-Buildings I001");
                case "MAPPER_POLETURNER": return GetResourceImage("UI-Buildings I003");
                case "MAPPER_BLACKSMITH": return GetResourceImage("UI-Buildings I005");
                case "MAPPER_ARMOURER": return GetResourceImage("UI-Buildings I009");
                case "MAPPER_TANNER": return GetResourceImage("UI-Buildings I007");
                case "MAPPER_STABLES": return GetResourceImage("UI-Buildings M007");
                case "MAPPER_OIL_SMELTER": return GetResourceImage("UI-Buildings M011");
                case "MAPPER_WELL": return GetResourceImage("UI-Buildings F011");
                case "MAPPER_WATERPOT": return GetResourceImage("UI-Buildings F013");
                case "MAPPER_CHURCH1": return GetResourceImage("UI-Buildings F003");
                case "MAPPER_CHURCH2": return GetResourceImage("UI-Buildings F005");
                case "MAPPER_CHURCH3": return GetResourceImage("UI-Buildings F007");
                case "MAPPER_TOWER1": return GetResourceImage("UI-Buildings K001");
                case "MAPPER_TOWER2": return GetResourceImage("UI-Buildings K003");
                case "MAPPER_TOWER3": return GetResourceImage("UI-Buildings K005");
                case "MAPPER_TOWER4": return GetResourceImage("UI-Buildings K007");
                case "MAPPER_TOWER5": return GetResourceImage("UI-Buildings K009");
                case "MAPPER_GATE_MAIN": return GetResourceImage("UI-Buildings L005");
                case "MAPPER_GATE_INNER": return GetResourceImage("UI-Buildings L003");
                case "MAPPER_GATE_WOOD": return GetResourceImage("UI-Buildings L001");
                case "MAPPER_DRAWBRIDGE": return GetResourceImage("UI-Buildings L007");
                case "MAPPER_KILLING_PIT": return GetResourceImage("UI-Buildings L013");
                case "MAPPER_BRAZIER": return GetResourceImage("UI-Buildings L015");
                case "MAPPER_MANGONEL": return GetResourceImage("UI-Buildings M003");
                case "MAPPER_BALLISTA": return GetResourceImage("UI-Buildings M005");
                case "MAPPER_MAYPOLE": return GetResourceImage("UI-Buildings H001");
                case "MAPPER_GALLOWS": return GetResourceImage("UI-Buildings G001");
                case "MAPPER_STOCKS": return GetResourceImage("UI-Buildings G005");
                case "MAPPER_GARDEN1": return GetResourceImage("UI-Buildings H005");
                case "MAPPER_CESS_PIT1": return GetResourceImage("UI-Buildings G003");
                case "MAPPER_BURNING_STAKE": return GetResourceImage("UI-Buildings G009");
                case "MAPPER_GIBBET": return GetResourceImage("UI-Buildings G015");
                case "MAPPER_DUNGEON": return GetResourceImage("UI-Buildings G011");
                case "MAPPER_RACK_STRETCHING": return GetResourceImage("UI-Buildings G013");
                case "MAPPER_CHOPPING_BLOCK": return GetResourceImage("UI-Buildings G017");
                case "MAPPER_DUNKING_STOOL": return GetResourceImage("UI-Buildings G019");
                case "MAPPER_DOG_CAGE": return GetResourceImage("UI-Buildings L009");
                case "MAPPER_STATUE1": return GetResourceImage("UI-Buildings H007");
                case "MAPPER_SHRINE1": return GetResourceImage("UI-Buildings H009");
                case "MAPPER_DANCING_BEAR": return GetResourceImage("UI-Buildings H003");
                case "MAPPER_POND1": return GetResourceImage("UI-Buildings H011");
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

        public sealed class LimitEntryViewModel : INotifyPropertyChanged
        {
            private readonly Func<bool> canEdit;
            private readonly Action changed;
            private string displayName;
            private int limit;

            public event PropertyChangedEventHandler PropertyChanged;

            public LimitEntryViewModel(
                string key,
                string displayName,
                ImageSource iconImage,
                int limit,
                Func<bool> canEdit = null,
                Action changed = null)
            {
                Key = key;
                DisplayName = displayName;
                this.canEdit = canEdit;
                this.changed = changed;
                this.limit = ClampLimit(limit);
            }

            public string Key { get; }
            public ImageSource IconImage => GetBuildingIconImage(Key);

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LimitToolTip));
                }
            }

            public string LimitToolTip => string.IsNullOrWhiteSpace(DisplayName) ? SerpLocalization.Get(SerpLocalization.Limit) : DisplayName + " / " + SerpLocalization.Get(SerpLocalization.Limit);

            public int Limit
            {
                get => limit;
                set
                {
                    if (canEdit != null && !canEdit())
                    {
                        OnPropertyChanged(nameof(LimitText));
                        return;
                    }

                    int clamped = ClampLimit(value);
                    if (limit == clamped)
                    {
                        if (value != clamped)
                            OnPropertyChanged(nameof(LimitText));
                        return;
                    }

                    limit = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LimitText));
                    OnPropertyChanged(nameof(SliderLimit));
                    changed?.Invoke();
                }
            }

            public int SliderLimit
            {
                get => limit > 100 ? 100 : limit;
                set => Limit = value;
            }

            public string LimitText
            {
                get => limit.ToString();
                set
                {
                    if (!int.TryParse(value, out int parsed))
                    {
                        OnPropertyChanged();
                        return;
                    }

                    Limit = parsed;
                }
            }

            public void SetLimitFromOwner(int value)
            {
                // A synchronized host update is not a local edit. Read-only clients
                // must still display the host value without sending it back.
                int next = ClampLimit(value);
                if (next == limit) return;
                limit = next;
                OnPropertyChanged(nameof(Limit));
                OnPropertyChanged(nameof(LimitText));
                OnPropertyChanged(nameof(SliderLimit));
            }

            private void OnPropertyChanged([CallerMemberName] string propertyName = null)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        private IReadOnlyList<LimitEntryViewModel> CreateLimitEntriesWithCallback(string serializedLimits)
        {
            List<LimitEntryViewModel> entries = new List<LimitEntryViewModel>();
            foreach (LimitEntryViewModel entry in CreateLimitEntries(serializedLimits))
                entries.Add(new LimitEntryViewModel(
                    entry.Key,
                    entry.DisplayName,
                    entry.IconImage,
                    entry.Limit,
                    () => CanMutateSetting(nameof(BuildingLimits)),
                    OnEntryChanged));
            return entries;
        }
    }
}
