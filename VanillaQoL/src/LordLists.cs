// Presentation from BugfixesAndQoL/src/Lobby/AiCastleSettingsListEnhancementHook.cs.
// Preserve vanilla ownership, limits, selection buttons and MPMode.
using BugfixesAndQoL;
using CrusaderDE;
using Noesis;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
namespace VanillaQoL
{
    internal static partial class LordChoices
    {
        private static bool BeforeAiButton(FRONT_Multiplayer_AISettings __instance,string __0)
        {
            if(presets==null || presets.ViewInstance!=__instance || !presets.Allowed())return true;
            return presets.BeforeButton(__0);
        }
        private static void AfterAiButton(FRONT_Multiplayer_AISettings __instance,string __0)
        {
            if(presets!=null && presets.ViewInstance==__instance && presets.Allowed())
                presets.AfterButton(__0);
        }

        internal sealed partial class Presets
        {
        internal bool BeforeButton(string action)
        {
            if(action=="Back" && aicDropdownPopup?.IsOpen==true){CloseAicDropdown();return false;}
            if(action=="Back" && open){Close();return false;}
            if(RequiresCanonicalLists(action)) RestoreCanonicalLists(activeView,editing);
            return true;
        }
        internal void AfterButton(string action)
        {
            if(IsListMutation(action))RefreshEnhancedLists();
            else if(action=="NoRot" || action=="North" || action=="East" || action=="South" || action=="West")
                RefreshSelection(editing);
        }
        bool IsActive=>Allowed();
        bool PresentationEnabled=>Allowed();
        public UiCommand ClearAivSearchCommand {get;private set;}
        public UiCommand ClearAicSearchCommand {get;private set;}
        readonly List<FrameworkElement> roots=new List<FrameworkElement>();
        FrameworkElement Find(string id)
        {
            foreach(var root in roots){
                if(root.Name==id)return root;
                if(root.FindName(id) is FrameworkElement element)return element;
            }
            return ViewInstance.FindName(id) as FrameworkElement;
        }
        void Add(Panel parent,string id,int index)
        {
            var root=OriginalUi.Element("AI","BugfixesAndQoL"+id,parent);
            roots.Add(root);
            root.DataContext=this;
            parent.Children.Insert(index,root);
        }
        void BuildLists()
        {
            var self=ViewInstance;
            ClearAivSearchCommand=new UiCommand(()=>AivSearchText=string.Empty);
            ClearAicSearchCommand=new UiCommand(()=>AicSearchText=string.Empty);
            var castles=(ListView)self.FindName("AIVList");
            var lords=(ListView)self.FindName("LordList");
            var rotation=(Grid)((RadioButton)self.FindName("No_Rotation")).Parent;
            var options=(Panel)((Button)self.FindName("MP_Replace")).Parent;
            var footer=(Panel)((FrameworkElement)((FrameworkElement)lords.Parent).Parent).Parent;
            var columns=((GridView)lords.View).Columns;
            if(columns.Count==2)columns.Add((GridViewColumn)GUI.ParseXaml(
                "<GridViewColumn xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='0'><GridViewColumn.CellTemplate><DataTemplate><TextBlock HorizontalAlignment='Center' VerticalAlignment='Center' Foreground='Black' FontSize='16' Text='{Binding Text2}' /></DataTemplate></GridViewColumn.CellTemplate></GridViewColumn>"));
            card.Background=new SolidColorBrush(Colors.Transparent);
            var castleParent=(Panel)castles.Parent;
            var lordParent=(Panel)lords.Parent;
            Add(castleParent,"AivHeaderPanel",castleParent.Children.IndexOf(castles));
            Add(lordParent,"AicHeaderPanel",lordParent.Children.IndexOf(lords));
            Add(options,"AivSearchPanel",options.Children.IndexOf((Button)self.FindName("MP_Replace"))+1);
            Add(footer,"AicSearchPanel",footer.Children.IndexOf((FrameworkElement)lordParent.Parent)+1);
            // Preserve the five original RadioButton instances (Vanilla stores them by name).
            // Four are nested in a StackPanel that the original XAML patch replaces.
            var label=(TextBlock)rotation.Children[0];
            var buttons=new[]{"North_Rotation","East_Rotation","No_Rotation","South_Rotation","West_Rotation"};
            var choices=Array.ConvertAll(buttons,id=>(RadioButton)self.FindName(id));
            foreach(var radio in choices)((Panel)radio.Parent).Children.Remove(radio);
            rotation.Children.Clear();
            rotation.Margin=new Thickness(490,115,0,0);
            Add(rotation,"AicDropdownHost",0);
            label.Width=120;label.FontSize=18;label.Margin=new Thickness(0,40,0,0);
            rotation.Children.Add(label);
            for(int index=0;index<choices.Length;index++)
            {
                var radio=choices[index];
                radio.Width=120;
                radio.Margin=new Thickness(((index+1)%3)*120,index<2?40:70,0,0);
                if(radio.Content is TextBlock caption)caption.FontSize=18;
                rotation.Children.Add(radio);
            }
            activeView = self;
            aivListControl = Find("AIVList") as ListView;
            aicListControl = Find("LordList") as ListView;
            aivSearchBox = Find("BugfixesAndQoLAivSearchBox") as TextBox;
            aicSearchBox = Find("BugfixesAndQoLAicSearchBox") as TextBox;
            aivHeaderPanel = Find("BugfixesAndQoLAivHeaderPanel") as Grid;
            aicHeaderPanel = Find("BugfixesAndQoLAicHeaderPanel") as Grid;
            aicSearchPanel = Find("BugfixesAndQoLAicSearchPanel") as Grid;
            aicDropdownOpenSurface = Find("BugfixesAndQoLAicDropdownOpenSurface") as FrameworkElement;
            aicDropdownPopup = Find("BugfixesAndQoLAicDropdownPopup") as Popup;
            aicDropdownSearchBox = Find("BugfixesAndQoLAicDropdownSearchBox") as TextBox;
            aicDropdownResults = Find("BugfixesAndQoLAicDropdownResults") as ListBox;
            okButton = self.FindName("MP_OKSettings") as Button;
            Shared.AiSettingsHelpHover.RegisterScope(card,aicDropdownPopup);
            aivListControl.SelectionMode = SelectionMode.Extended;
            ApplyAivFooterLayout();
            AttachHeader(self, "BugfixesAndQoLAivOriginHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAivNameHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAicOriginHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAicNameHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAicPowerHeader", HeaderClicked);
            aivSearchBox.IsKeyboardFocusedChanged += AivSearchFocusChanged;
            aicSearchBox.IsKeyboardFocusedChanged += AicSearchFocusChanged;
            aicDropdownOpenSurface.MouseLeftButtonUp += AicDropdownOpenSurfaceMouseLeftButtonUp;
            aicDropdownPopup.Opened += AicDropdownPopupOpened;
            aicDropdownPopup.Closed += AicDropdownPopupClosed;
            aicDropdownSearchBox.TextChanged += AicDropdownSearchTextChanged;
            aicDropdownSearchBox.IsKeyboardFocusedChanged += AicDropdownSearchFocusChanged;
            aicDropdownResults.SelectionChanged += AicDropdownResultSelected;
            aicListControl.SelectionChanged += AicListSelectionChanged;
            AttachSelection();
            self.IsVisibleChanged += DialogVisibilityChanged;
            // Vanilla registered its handler in the control constructor, so this runs after a
            // double-click action and can safely restore the enhanced presentation.
            aivListControl.MouseDoubleClick += AivListDoubleClicked;
        }
        void AttachAndRefresh(FRONT_Multiplayer_AISettings self,string reason)=>RefreshEnhancedLists();
        private enum SortField
        {
            None,
            Name,
            Power,
            Origin
        }
        private static readonly FieldInfo AivInfoField = FindField("AIVInfo");
        private static readonly FieldInfo AivListField = FindField("aivList");
        private static readonly FieldInfo LordListField = FindField("lordList");
        private readonly ObservableCollection<AicDropdownEntry> aicDropdownEntries =
            new ObservableCollection<AicDropdownEntry>();
        private FRONT_Multiplayer_AISettings activeView;
        private ListView aivListControl;
        private ListView aicListControl;
        private TextBox aivSearchBox;
        private TextBox aicSearchBox;
        private Grid aivHeaderPanel;
        private Grid aicHeaderPanel;
        private Grid aicSearchPanel;
        private FrameworkElement aicDropdownOpenSurface;
        private Popup aicDropdownPopup;
        private TextBox aicDropdownSearchBox;
        private ListBox aicDropdownResults;
        private Button okButton;
        private bool aivSearchHasFocus;
        private bool aicSearchHasFocus;
        private bool aicDropdownSessionActive;
        private bool suppressAicDropdownSelection;
        private string aicDropdownSearchText = string.Empty;
        private AicDropdownEntry selectedAicDropdownEntry;
        private string aivSearchText = string.Empty;
        private string aicSearchText = string.Empty;
        private SortField aivSortField;
        private SortField aicSortField;
        private bool aivSortAscending;
        private bool aicSortAscending;
        private GridViewColumnHeader hoveredSortHeader;
        public ObservableCollection<AicDropdownEntry> AicDropdownEntries => aicDropdownEntries;
        public Visibility EnhancementVisibility => PresentationEnabled ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AivSearchPlaceholderVisibility =>
            PresentationEnabled && !aivSearchHasFocus && string.IsNullOrEmpty(aivSearchText)
                ? Visibility.Visible
                : Visibility.Collapsed;
        public Visibility AicSearchPlaceholderVisibility =>
            PresentationEnabled && !aicSearchHasFocus && string.IsNullOrEmpty(aicSearchText)
                ? Visibility.Visible
                : Visibility.Collapsed;
        public string NameHeaderText => SerpLocalization.Get("BugfixesAndQoL.CustomLordNameHeader");
        public string OriginHeaderText => SerpLocalization.Get("BugfixesAndQoL.AiListOriginHeader");
        public string PowerHeaderText => SerpLocalization.Get("BugfixesAndQoL.CustomLordPowerHeader");
        public string SearchHelpText => SerpLocalization.Get("BugfixesAndQoL.AiListSearchHelp");
        public string ClearSearchHelpText => SerpLocalization.Get("BugfixesAndQoL.AiListClearSearchHelp");
        public string AivOriginSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AivOriginSortHelp");
        public string AivNameSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AivNameSortHelp");
        public string AicOriginSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AicOriginSortHelp");
        public string AicNameSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AicNameSortHelp");
        public string AicPowerSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AicPowerSortHelp");
        public string AicDropdownSearchPlaceholder =>
            SerpLocalization.Get("BugfixesAndQoL.AicDropdownSearchPlaceholder");
        public string SelectedAicDropdownText =>
            selectedAicDropdownEntry?.DisplayText ?? AicDropdownDefaultText;
        public ImageSource SelectedAicDropdownIcon =>
            selectedAicDropdownEntry?.Icon;
        public string SelectedAicDropdownOriginHelp =>
            selectedAicDropdownEntry?.OriginHelp ?? AicDropdownDefaultText;

        private string AicDropdownDefaultText =>
            SerpLocalization.Get("BugfixesAndQoL.AicDropdownDefault");
        public string AivSearchText
        {
            get => aivSearchText;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(aivSearchText, normalized, StringComparison.Ordinal))
                    return;
                aivSearchText = normalized;
                OnPropertyChanged(nameof(AivSearchText));
                OnPropertyChanged(nameof(AivSearchPlaceholderVisibility));
                RefreshEnhancedLists(false);
            }
        }

        public string AicSearchText
        {
            get => aicSearchText;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(aicSearchText, normalized, StringComparison.Ordinal))
                    return;
                aicSearchText = normalized;
                OnPropertyChanged(nameof(AicSearchText));
                OnPropertyChanged(nameof(AicSearchPlaceholderVisibility));
                RefreshEnhancedLists(false);
            }
        }

        private void AttachHeader(
            FRONT_Multiplayer_AISettings self,
            string name,
            RoutedEventHandler handler)
        {
            GridViewColumnHeader header = Find(name) as GridViewColumnHeader;
            if (header == null)
                throw new InvalidOperationException($"The patched header '{name}' was not found.");
            ((ButtonBase)header).Click += handler;
            header.MouseEnter += SortHeaderMouseEnter;
            header.MouseLeave += SortHeaderMouseLeave;
        }

        private void SortHeaderMouseEnter(object sender, MouseEventArgs e)
        {
            if (!PresentationEnabled || activeView?.IsVisible != true)
                return;

            GridViewColumnHeader header = sender as GridViewColumnHeader;
            string tag = header?.Tag as string;
            bool isPreset = tag != null && tag.StartsWith("Preset_", StringComparison.Ordinal);
            if (isPreset != open)
                return;

            string help = GetSortHeaderHelp(tag);
            if (string.IsNullOrEmpty(help))
                return;

            hoveredSortHeader = header;
            Shared.AiSettingsHelpHover.ShowHelp(header, help);
        }

        private void SortHeaderMouseLeave(object sender, MouseEventArgs e)
        {
            if (ReferenceEquals(sender, hoveredSortHeader))
                Shared.AiSettingsHelpHover.ReleaseHover(hoveredSortHeader);
        }

        private string GetSortHeaderHelp(string tag)
        {
            switch (tag)
            {
                case "AIV_Origin": return AivOriginSortHelpText;
                case "AIV_Name": return AivNameSortHelpText;
                case "AIC_Origin": return AicOriginSortHelpText;
                case "AIC_Name": return AicNameSortHelpText;
                case "AIC_Power": return AicPowerSortHelpText;
                case "Preset_Name": return PresetNameSortHelpText;
                case "Preset_Saved": return PresetSavedSortHelpText;
                default: return string.Empty;
            }
        }

        private void ClearSortHeaderHelp()
        {
            if (hoveredSortHeader == null)
                return;

            Shared.AiSettingsHelpHover.ClearIfOwned(hoveredSortHeader);
            hoveredSortHeader = null;
        }

        private void HeaderClicked(object sender, RoutedEventArgs e)
        {
            if (!PresentationEnabled)
                return;

            string tag = (sender as GridViewColumnHeader)?.Tag as string;
            bool isAic = !string.IsNullOrEmpty(tag) && tag.StartsWith("AIC_", StringComparison.Ordinal);
            SortField requested = tag != null && tag.EndsWith("Power", StringComparison.Ordinal)
                ? SortField.Power
                : tag != null && tag.EndsWith("Origin", StringComparison.Ordinal)
                    ? SortField.Origin
                    : SortField.Name;

            if (isAic)
                ChangeSort(ref aicSortField, ref aicSortAscending, requested);
            else
                ChangeSort(ref aivSortField, ref aivSortAscending, requested);
            RefreshEnhancedLists(false);
        }

        private void AivListDoubleClicked(object sender, MouseButtonEventArgs e)
        {
            if (IsActive && activeView != null)
                AttachAndRefresh(activeView, "AIV double-click");
        }

        private static void ChangeSort(ref SortField current, ref bool ascending, SortField requested)
        {
            if (current == requested)
                ascending = !ascending;
            else
            {
                current = requested;
                ascending = requested == SortField.Name;
            }
        }

        private void RefreshEnhancedLists(bool refreshSelection=true)
        {
            if (!IsActive || activeView == null ||
                aivListControl == null || aicListControl == null)
                return;

            // Vanilla may reapply template dimensions after the XAML patch has run.
            ApplyAivFooterLayout();

            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            if(refreshSelection)RefreshSelection(info);
            List<CustomisationFileManager.CustomAIV> canonicalAivs = GetCanonicalAivs(info);
            List<CustomisationFileManager.CustomLordConfig> canonicalAics = GetCanonicalAics(info);
            if (canonicalAivs == null || canonicalAics == null)
                return;

            List<CustomisationFileManager.CustomAIV> selectedAivs = GetSelectedAivs(aivListControl);
            List<CustomisationFileManager.CustomAIV> visibleAivs =
                new List<CustomisationFileManager.CustomAIV>(canonicalAivs);
            visibleAivs.RemoveAll(aiv => !ContainsIgnoreCase(aiv?.AIVName, aivSearchText));
            if (aivSortField != SortField.None)
                visibleAivs.Sort((left, right) => CompareAivs(left, right, canonicalAivs, info));

            ObservableCollection<FileRow> aivRows = BuildAivRows(visibleAivs);
            // Vanilla and optional dialog extensions translate selected row indexes through this field.
            AivListField.SetValue(activeView, visibleAivs);
            aivListControl.ItemsSource = aivRows;
            SelectAivs(aivRows, selectedAivs);

            CustomisationFileManager.CustomLordConfig selectedAic =
                info?.lordConfig ?? (aicListControl.SelectedItem as FileRow)?.lordConfig;
            List<CustomisationFileManager.CustomLordConfig> visibleAics =
                new List<CustomisationFileManager.CustomLordConfig>(canonicalAics);
            if (info != null && !info.builtInLord)
            {
                visibleAics.RemoveAll(aic => !ContainsIgnoreCase(aic?.name, aicSearchText));
                if (aicSortField != SortField.None)
                    visibleAics.Sort(CompareAics);
            }

            // Vanilla's SelectionChanged handler indexes this private list directly.
            LordListField.SetValue(activeView, visibleAics);
            ObservableCollection<FileRow> aicRows = BuildAicRows(visibleAics);
            aicListControl.ItemsSource = aicRows;
            if (info != null && !info.builtInLord)
                SelectAic(aicRows, selectedAic);
            RefreshAicDropdownEntries(canonicalAics, info);

            aivListControl.Margin = new Thickness(0f, 24f, 0f, 0f);
            aicListControl.Margin = new Thickness(0f, 24f, 0f, 0f);
            SetColumnWidths(aivListControl, 70f, 290f);
            SetColumnWidths(aicListControl, 70f, 200f, 90f);
            bool aicEnabled = aicListControl.IsEnabled;
            aicHeaderPanel.IsEnabled = aicEnabled;
            aicSearchPanel.IsEnabled = aicEnabled;
        }

        private int CompareAivs(
            CustomisationFileManager.CustomAIV left,
            CustomisationFileManager.CustomAIV right,
            List<CustomisationFileManager.CustomAIV> canonical,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            int comparison = 0;
            if (aivSortField == SortField.Origin)
            {
                comparison = GetAivOrigin(left, canonical.IndexOf(left), info)
                    .CompareTo(GetAivOrigin(right, canonical.IndexOf(right), info));
                if (!aivSortAscending)
                    comparison = -comparison;
            }
            if (comparison == 0)
                comparison = StringComparer.CurrentCultureIgnoreCase.Compare(left?.AIVName, right?.AIVName);
            return aivSortField == SortField.Name && !aivSortAscending ? -comparison : comparison;
        }

        private int CompareAics(
            CustomisationFileManager.CustomLordConfig left,
            CustomisationFileManager.CustomLordConfig right)
        {
            int comparison = 0;
            if (aicSortField == SortField.Origin)
                comparison = (left?.workshop ?? false).CompareTo(right?.workshop ?? false);
            else if (aicSortField == SortField.Power)
                comparison = GetPower(left).CompareTo(GetPower(right));

            if (comparison != 0 && !aicSortAscending)
                comparison = -comparison;
            if (comparison == 0)
                comparison = StringComparer.CurrentCultureIgnoreCase.Compare(left?.name, right?.name);
            return aicSortField == SortField.Name && !aicSortAscending ? -comparison : comparison;
        }

        private static int GetAivOrigin(
            CustomisationFileManager.CustomAIV aiv,
            int canonicalIndex,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            if (aiv == null)
                return int.MaxValue;
            if (aiv.builtIn)
            {
                if (info != null && info.lordType < 16 && canonicalIndex >= 16)
                    return 2;
                if (info != null && info.lordType < 16 && canonicalIndex >= 8)
                    return 1;
                return 0;
            }
            return aiv.workshop ? 4 : 3;
        }

        private static int GetPower(CustomisationFileManager.CustomLordConfig config) =>
            config == null ? 0 : config.lordData.lord_power_display_level;

        private static ObservableCollection<FileRow> BuildAivRows(
            IEnumerable<CustomisationFileManager.CustomAIV> aivs)
        {
            ObservableCollection<FileRow> rows = new ObservableCollection<FileRow>();
            foreach (CustomisationFileManager.CustomAIV aiv in aivs)
            {
                rows.Add(new FileRow
                {
                    Text1 = aiv.AIVName,
                    aiv = aiv,
                    TypeImage = aiv.builtIn
                        ? MainViewModel.Instance.GameSprites[88]
                        : aiv.workshop
                            ? MainViewModel.Instance.GameSprites[89]
                            : MainViewModel.Instance.GameSprites[90]
                });
            }
            return rows;
        }

        private static ObservableCollection<FileRow> BuildAicRows(
            IEnumerable<CustomisationFileManager.CustomLordConfig> configs)
        {
            ObservableCollection<FileRow> rows = new ObservableCollection<FileRow>();
            foreach (CustomisationFileManager.CustomLordConfig config in configs)
            {
                rows.Add(new FileRow
                {
                    Text1 = config.name,
                    Text2 = GetPower(config).ToString(),
                    lordConfig = config,
                    TypeImage = config.workshop
                        ? MainViewModel.Instance.GameSprites[89]
                        : MainViewModel.Instance.GameSprites[90]
                });
            }
            return rows;
        }

        private void SelectAivs(
            ObservableCollection<FileRow> rows,
            List<CustomisationFileManager.CustomAIV> selected)
        {
            if (selected == null || selected.Count == 0)
                return;
            foreach (FileRow row in rows)
            {
                if (selected.Contains(row.aiv))
                    aivListControl.SelectedItems.Add(row);
            }
        }

        private static List<CustomisationFileManager.CustomAIV> GetSelectedAivs(ListView list)
        {
            List<CustomisationFileManager.CustomAIV> selected =
                new List<CustomisationFileManager.CustomAIV>();
            if (list?.SelectedItems == null)
                return selected;
            foreach (object item in list.SelectedItems)
            {
                CustomisationFileManager.CustomAIV aiv = (item as FileRow)?.aiv;
                if (aiv != null)
                    selected.Add(aiv);
            }
            return selected;
        }

        private void SelectAic(
            ObservableCollection<FileRow> rows,
            CustomisationFileManager.CustomLordConfig selected)
        {
            if (selected == null)
                return;
            foreach (FileRow row in rows)
            {
                if (ReferenceEquals(row.lordConfig, selected) || row.lordConfig.checksum == selected.checksum)
                {
                    aicListControl.SelectedItem = row;
                    return;
                }
            }
        }

        private void RefreshAicDropdownEntries(
            List<CustomisationFileManager.CustomLordConfig> canonicalAics,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            var ordered = new List<CustomisationFileManager.CustomLordConfig>(canonicalAics);
            ordered.Sort((left, right) => AicDropdownPolicy.Compare(
                false,
                left?.name,
                left?.workshop ?? false,
                GetPower(left),
                false,
                right?.name,
                right?.workshop ?? false,
                GetPower(right)));

            suppressAicDropdownSelection = true;
            try
            {
                aicDropdownEntries.Clear();
                if (!AiSelectionRepair.IsCustom(info)) AddAicDropdownEntry(null, true);
                foreach (CustomisationFileManager.CustomLordConfig config in ordered)
                    AddAicDropdownEntry(config, false);
                if (aicDropdownResults != null)
                    aicDropdownResults.SelectedIndex = -1;
            }
            finally
            {
                suppressAicDropdownSelection = false;
            }

            SelectCurrentAicDropdownEntry(info);
        }

        private void AddAicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault)
        {
            int power = GetPower(config);
            if (!AicDropdownPolicy.Matches(
                    config?.name,
                    power,
                    isDefault,
                    AicDropdownDefaultText,
                    aicDropdownSearchText))
            {
                return;
            }

            AicDropdownOrigin origin = AicDropdownPolicy.GetOrigin(
                isDefault,
                config?.workshop ?? false);
            aicDropdownEntries.Add(new AicDropdownEntry(
                config,
                isDefault,
                AicDropdownPolicy.FormatDisplayName(
                    config?.name,
                    power,
                    isDefault,
                    AicDropdownDefaultText),
                GetAicDropdownIcon(origin),
                GetAicDropdownOriginHelp(origin)));
        }

        private void SelectCurrentAicDropdownEntry(FRONT_Multiplayer.MPAIVInfo info)
        {
            AicDropdownEntry selected = null;
            if (info == null || info.builtInLord || info.lordConfig == null)
            {
                selected = FindAicDropdownEntry(null, true);
                if (selected == null)
                    selected = CreateAicDropdownEntry(null, true);
            }
            else
            {
                selected = FindAicDropdownEntry(info.lordConfig, false) ??
                    CreateAicDropdownEntry(info.lordConfig, false);
            }

            selectedAicDropdownEntry = selected;
            OnPropertyChanged(nameof(SelectedAicDropdownText));
            OnPropertyChanged(nameof(SelectedAicDropdownIcon));
            OnPropertyChanged(nameof(SelectedAicDropdownOriginHelp));
        }

        private AicDropdownEntry FindAicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault)
        {
            foreach (AicDropdownEntry entry in aicDropdownEntries)
            {
                if (entry.IsDefault == isDefault &&
                    (isDefault || ReferenceEquals(entry.Config, config) ||
                     entry.Config?.checksum == config?.checksum))
                {
                    return entry;
                }
            }
            return null;
        }

        private AicDropdownEntry CreateAicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault)
        {
            int power = GetPower(config);
            AicDropdownOrigin origin = AicDropdownPolicy.GetOrigin(
                isDefault,
                config?.workshop ?? false);
            return new AicDropdownEntry(
                config,
                isDefault,
                AicDropdownPolicy.FormatDisplayName(
                    config?.name,
                    power,
                    isDefault,
                    AicDropdownDefaultText),
                GetAicDropdownIcon(origin),
                GetAicDropdownOriginHelp(origin));
        }

        private static ImageSource GetAicDropdownIcon(AicDropdownOrigin origin)
        {
            switch (origin)
            {
                case AicDropdownOrigin.Workshop:
                    return MainViewModel.Instance.GameSprites[89];
                case AicDropdownOrigin.Local:
                    return MainViewModel.Instance.GameSprites[90];
                default:
                    return MainViewModel.Instance.GameSprites[88];
            }
        }

        private string GetAicDropdownOriginHelp(AicDropdownOrigin origin)
        {
            switch (origin)
            {
                case AicDropdownOrigin.Workshop:
                    return SerpLocalization.Get("BugfixesAndQoL.AicDropdownWorkshop");
                case AicDropdownOrigin.Local:
                    return SerpLocalization.Get("BugfixesAndQoL.AicDropdownLocal");
                default:
                    return AicDropdownDefaultText;
            }
        }

        private void AicDropdownOpenSurfaceMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!PresentationEnabled || aicDropdownPopup == null || aicDropdownPopup.IsOpen)
                return;

            aicDropdownSearchText = string.Empty;
            List<CustomisationFileManager.CustomLordConfig> canonicalAics =
                GetCanonicalAics(GetAivInfo(activeView));
            if (canonicalAics == null)
                return;
            RefreshAicDropdownEntries(canonicalAics, GetAivInfo(activeView));
            aicDropdownPopup.IsOpen = true;
            if (e != null)
                e.Handled = true;
        }

        private void AicDropdownPopupOpened(object sender, Noesis.EventArgs e)
        {
            aicDropdownSessionActive = true;
            suppressAicDropdownSelection = true;
            aicDropdownSearchBox.Text = SelectedAicDropdownText;
            aicDropdownResults.SelectedIndex = -1;
            suppressAicDropdownSelection = false;
            aicDropdownSearchBox.Focus();
            aicDropdownSearchBox.SelectAll();
            UpdateDialogKeyboardState();
        }

        private void AicDropdownPopupClosed(object sender, Noesis.EventArgs e) =>
            EndAicDropdownSession();

        private void AicDropdownSearchTextChanged(object sender, Noesis.RoutedEventArgs e)
        {
            if (!aicDropdownSessionActive || suppressAicDropdownSelection)
                return;

            string query = aicDropdownSearchBox?.Text ?? string.Empty;
            if (string.Equals(aicDropdownSearchText, query, StringComparison.Ordinal))
                return;
            aicDropdownSearchText = query;
            List<CustomisationFileManager.CustomLordConfig> canonicalAics =
                GetCanonicalAics(GetAivInfo(activeView));
            if (canonicalAics != null)
                RefreshAicDropdownEntries(canonicalAics, GetAivInfo(activeView));
        }

        private void AicDropdownResultSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!aicDropdownSessionActive || suppressAicDropdownSelection ||
                !(aicDropdownResults?.SelectedItem is AicDropdownEntry selected))
            {
                return;
            }

            ApplyAicDropdownSelection(selected);
            CloseAicDropdown();
        }

        private void ApplyAicDropdownSelection(AicDropdownEntry selected)
        {
            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            if (!Allowed() || info == null || selected == null)
                return;

            if (selected.IsDefault)
            {
                if(AiSelectionRepair.IsCustom(info))return;
                else
                {
                    info.builtInLord = true;
                    info.lordConfig = null;
                }
                MainViewModel.Instance.CustomLordName = info.lordConfig?.name ?? string.Empty;
            }
            else if (selected.Config != null)
            {
                info.builtInLord = false;
                info.lordConfig = selected.Config;
                MainViewModel.Instance.CustomLordName = selected.Config.name ?? string.Empty;
            }
            else
            {
                return;
            }

            activeView.populateList(null, false);
            AttachAndRefresh(activeView, $"AIC dropdown selection '{selected.DisplayText}'");
        }

        private void AicListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsActive)
                SelectCurrentAicDropdownEntry(GetAivInfo(activeView));
        }

        private void AicDropdownSearchFocusChanged(
            object sender,
            DependencyPropertyChangedEventArgs e) => UpdateDialogKeyboardState();

        private void CloseAicDropdown()
        {
            if (aicDropdownPopup?.IsOpen == true)
                aicDropdownPopup.IsOpen = false;
            if (aicDropdownSessionActive)
                EndAicDropdownSession();
        }

        private void EndAicDropdownSession()
        {
            if (!aicDropdownSessionActive)
                return;

            aicDropdownSessionActive = false;
            aicDropdownSearchText = string.Empty;
            suppressAicDropdownSelection = true;
            if (aicDropdownSearchBox != null)
            {
                bool wasFocused = aicDropdownSearchBox.IsKeyboardFocused;
                aicDropdownSearchBox.Text = SelectedAicDropdownText;
                if (wasFocused)
                    aicDropdownSearchBox.Keyboard.ClearFocus();
            }
            if (aicDropdownResults != null)
                aicDropdownResults.SelectedIndex = -1;
            suppressAicDropdownSelection = false;
            UpdateDialogKeyboardState();
        }

        private void AivSearchFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            aivSearchHasFocus = e.NewValue is bool focused && focused;
            UpdateDialogKeyboardState();
            OnPropertyChanged(nameof(AivSearchPlaceholderVisibility));
        }

        private void AicSearchFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            aicSearchHasFocus = e.NewValue is bool focused && focused;
            UpdateDialogKeyboardState();
            OnPropertyChanged(nameof(AicSearchPlaceholderVisibility));
        }

        private void PresetNameFocusChanged(object sender, DependencyPropertyChangedEventArgs e) =>
            UpdateDialogKeyboardState();

        private void DialogVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is bool visible && !visible)
            {
                CloseSelection();
                ClearSortHeaderHelp();
                Shared.AiSettingsHelpHover.ClearCurrentHelp();
                CloseAicDropdown();
            }
            UpdateDialogKeyboardState();
        }

        private void UpdateDialogKeyboardState()
        {
            bool dialogVisible = IsActive && activeView?.IsVisible == true;
            MainViewModel.Instance.SetNoesisKeyboardState(dialogVisible);
        }

        private void RestoreCanonicalLists(
            FRONT_Multiplayer_AISettings self,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            List<CustomisationFileManager.CustomAIV> aivs = GetCanonicalAivs(info);
            List<CustomisationFileManager.CustomLordConfig> aics = GetCanonicalAics(info);
            if (aivs != null)
                AivListField.SetValue(self, aivs);
            if (aics != null)
                LordListField.SetValue(self, aics);
        }

        private void ApplyAivFooterLayout()
        {
            if (okButton == null)
                return;

            okButton.Width = 100f;
            okButton.HorizontalAlignment = HorizontalAlignment.Right;
            okButton.Margin = new Thickness(0f, 0f, 20f, 20f);
        }

        private static void SetColumnWidths(ListView list, params float[] widths)
        {
            GridView grid = list?.View as GridView;
            if (grid == null || grid.Columns.Count != widths.Length)
                return;
            for (int i = 0; i < widths.Length; i++)
                grid.Columns[i].Width = widths[i];
        }

        private static List<CustomisationFileManager.CustomAIV> GetCanonicalAivs(
            FRONT_Multiplayer.MPAIVInfo info)
        {
            if (info == null)
                return null;
            return !string.IsNullOrEmpty(info.lordName)
                ? CustomisationFileManager.Instance.getLordAIVList(-1, info.lordName)
                : CustomisationFileManager.Instance.getLordAIVList(info.lordType);
        }

        private static List<CustomisationFileManager.CustomLordConfig> GetCanonicalAics(
            FRONT_Multiplayer.MPAIVInfo info)
        {
            if (info == null)
                return null;
            return !string.IsNullOrEmpty(info.lordName)
                ? CustomisationFileManager.Instance.getLordLordList(-1, info.lordName)
                : CustomisationFileManager.Instance.getLordLordList(info.lordType);
        }

        private static FRONT_Multiplayer.MPAIVInfo GetAivInfo(FRONT_Multiplayer_AISettings self) =>
            AivInfoField.GetValue(self) as FRONT_Multiplayer.MPAIVInfo;

        private static bool ContainsIgnoreCase(string value, string query) =>
            string.IsNullOrWhiteSpace(query) ||
            (!string.IsNullOrEmpty(value) && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);

        private static FieldInfo FindField(string name) =>
            typeof(FRONT_Multiplayer_AISettings).GetField(
                name,
                BindingFlags.Instance | BindingFlags.NonPublic) ??
            throw new MissingFieldException(typeof(FRONT_Multiplayer_AISettings).FullName, name);

        private static bool RequiresCanonicalLists(string param)
        {
            switch (param)
            {
                case "Default":
                case "Community":
                case "Historical":
                case "User":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsListMutation(string param)
        {
            if (!string.IsNullOrEmpty(param) && param.StartsWith("Kick_", StringComparison.Ordinal))
                return true;

            switch (param)
            {
                case "Default":
                case "Community":
                case "Historical":
                case "User":
                case "Add_Selected":
                case "Replace_Selected":
                case "Clear_Selected":
                case "LordDefault":
                case "LordUser":
                    return true;
                default:
                    return false;
            }
        }

        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
    }
    internal sealed class AicDropdownEntry
    {
        public AicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault,
            string displayText,
            ImageSource icon,
            string originHelp)
        {
            Config = config;
            IsDefault = isDefault;
            DisplayText = displayText ?? string.Empty;
            Icon = icon;
            OriginHelp = originHelp ?? string.Empty;
        }

        public CustomisationFileManager.CustomLordConfig Config { get; }
        public bool IsDefault { get; }
        public string DisplayText { get; }
        public ImageSource Icon { get; }
        public string OriginHelp { get; }
    }
}

