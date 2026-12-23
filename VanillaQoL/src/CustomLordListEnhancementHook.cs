// Feature: Sort and filter the custom-lord picker in singleplayer and multiplayer skirmish lobbies.
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using SHCDESE.API;
using SHCDESE.NoesisUtil;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;

namespace VanillaQoL
{
    internal sealed class CustomLordListEnhancementHook : INotifyPropertyChanged
    {
        private delegate void FrontMultiplayerUpdateDelegate(FRONT_Multiplayer self);

        private const double KeyboardRepeatMilliseconds = 150.0;

        private enum SortField
        {
            None,
            Name,
            Power,
            Workshop
        }

        private readonly ManualLogSource log;
        private readonly LocalOptions settings;
        private readonly ObservableCollection<FileRow> rows = new ObservableCollection<FileRow>();
        private readonly Random random = new Random();
        private readonly Hook updateHook;
        private readonly FrontMultiplayerUpdateDelegate updateTrampoline;
        private readonly FieldInfo lastScrollTestField;
        private FRONT_Multiplayer activeView;
        private ListView activeList;
        private TextBox activeSearchBox;
        private GridViewColumnHeader typeHeader;
        private GridViewColumnHeader nameHeader;
        private GridViewColumnHeader powerHeader;
        private Grid headerPanel;
        private Grid helpCard;
        private GridViewColumnHeader hoveredSortHeader;
        private string sortHeaderHelpText = string.Empty;
        private SortField sortField;
        private bool sortAscending;
        private bool searchHasFocus;
        private string searchText = string.Empty;
        private TextureSource selectedLordPortrait;
        private bool firstRefreshLogged;
        private bool keyboardRoutingLogged;
        private bool keyboardRoutingFailureLogged;

        public CustomLordListEnhancementHook(ManualLogSource log, LocalOptions settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            ClearSearchCommand = new RelayCommand(ClearSearch);
            RandomCustomLordCommand = new RelayCommand(AddRandomCustomLord, CanAddRandomCustomLord);

            instance=this;
            Plugin.Patches.Patch(HarmonyLib.AccessTools.Method(typeof(FRONT_Multiplayer),"SkirmishAIAddClick",new[]{typeof(string)}),
                postfix:new HarmonyLib.HarmonyMethod(typeof(CustomLordListEnhancementHook),nameof(AfterLordClick)));
            MethodInfo updateMethod = typeof(FRONT_Multiplayer).GetMethod(
                "Update",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (updateMethod == null)
                throw new MissingMethodException(typeof(FRONT_Multiplayer).FullName, "Update()");

            lastScrollTestField = typeof(FRONT_Multiplayer).GetField(
                "lastScrollTest",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (lastScrollTestField == null || lastScrollTestField.FieldType != typeof(DateTime))
                throw new MissingFieldException(typeof(FRONT_Multiplayer).FullName, "lastScrollTest");

            updateHook=new Hook(updateMethod,(FrontMultiplayerUpdateDelegate)FrontMultiplayerUpdateHook);
            updateTrampoline=updateHook.GenerateTrampoline<FrontMultiplayerUpdateDelegate>();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public RelayCommand ClearSearchCommand { get; }
        public RelayCommand RandomCustomLordCommand { get; }
        public TextureSource SelectedLordPortrait => selectedLordPortrait;
        public Visibility SelectedLordPortraitVisibility =>
            ReferenceEquals(selectedLordPortrait, null) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility EnhancementVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SortHeaderHelpVisibility =>
            IsActive && hoveredSortHeader != null ? Visibility.Visible : Visibility.Collapsed;
        public string SortHeaderHelpText => sortHeaderHelpText;
        public Visibility SearchPlaceholderVisibility =>
            IsActive && !searchHasFocus && string.IsNullOrEmpty(searchText)
                ? Visibility.Visible
                : Visibility.Collapsed;
        public string ClearSearchHelpText => SerpLocalization.Get("BugfixesAndQoL.CustomLordClearSearchHelp");
        public string RandomCustomLordHelpText => SerpLocalization.Get("BugfixesAndQoL.CustomLordRandomHelp");
        public string WorkshopSortHelpText => SerpLocalization.Get("BugfixesAndQoL.CustomLordWorkshopSortHelp");
        public string NameHeaderText => SerpLocalization.Get("BugfixesAndQoL.CustomLordNameHeader");
        public string NameSortHelpText => SerpLocalization.Get("BugfixesAndQoL.CustomLordNameSortHelp");
        public string PowerHeaderText => SerpLocalization.Get("BugfixesAndQoL.CustomLordPowerHeader");
        public string PowerSortHelpText => SerpLocalization.Get("BugfixesAndQoL.CustomLordPowerSortHelp");

        public string SearchText
        {
            get => searchText;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(searchText, normalized, StringComparison.Ordinal))
                    return;

                searchText = normalized;
                OnPropertyChanged(nameof(SearchText));
                OnPropertyChanged(nameof(SearchPlaceholderVisibility));
                RefreshRows();
            }
        }

        private bool IsActive => settings.EnableClientFeatures && settings.EnableLordAndMapListEnhancements;

        public void ApplySetting()
        {
            if (!IsActive)
                ClearSortHeaderHelp();
            OnPropertyChanged(nameof(EnhancementVisibility));
            OnPropertyChanged(nameof(SearchPlaceholderVisibility));
            RandomCustomLordCommand.RaiseCanExecuteChanged();
            RefreshActiveView();
        }

        static CustomLordListEnhancementHook instance;
        static void AfterLordClick(FRONT_Multiplayer __instance,string __0)=>instance.SkirmishAiAddClickHook(__instance,__0);
        private void SkirmishAiAddClickHook(FRONT_Multiplayer self, string param)
        {
            if (!string.Equals(param, "98", StringComparison.Ordinal))
                return;

            try
            {
                Inject(self);
                Attach(self);
                RefreshActiveView();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CustomLordListEnhancementHook/SkirmishAiAddClickHook", $"Bugfixes and QoL could not enhance the custom-lord list; the Vanilla list remains usable: {ex}");
            }
        }

        private void FrontMultiplayerUpdateHook(FRONT_Multiplayer self)
        {
            int direction = 0;
            try
            {
                direction = CaptureCustomLordKeyboardDirection(self);
            }
            catch (Exception ex)
            {
                if (!keyboardRoutingFailureLogged)
                {
                    keyboardRoutingFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CustomLordListEnhancementHook/FrontMultiplayerUpdateHook", $"Bugfixes and QoL could not route custom-lord arrow-key input; Vanilla input remains active: {ex}");
                }
            }

            updateTrampoline(self);

            if (direction != 0)
                MoveCustomLordSelection(direction);
        }

        private int CaptureCustomLordKeyboardDirection(FRONT_Multiplayer self)
        {
            if (!ShouldRouteCustomLordKeyboard(self) || KeyManager.instance == null)
                return 0;

            bool moveUp = KeyManager.instance.CursorUpHeld;
            bool moveDown = !moveUp && KeyManager.instance.CursorDownHeld;
            if (!moveUp && !moveDown)
                return 0;

            DateTime now = DateTime.UtcNow;
            DateTime lastScroll = (DateTime)lastScrollTestField.GetValue(self);
            if ((now - lastScroll).TotalMilliseconds <= KeyboardRepeatMilliseconds)
                return 0;

            // Advance Vanilla's own repeat gate before Update runs so the background map list stays unchanged.
            lastScrollTestField.SetValue(self, now);
            return moveUp ? -1 : 1;
        }

        private bool ShouldRouteCustomLordKeyboard(FRONT_Multiplayer self)
        {
            if (!IsActive || !ReferenceEquals(activeView, self) || activeList == null)
                return false;

            MainViewModel viewModel = MainViewModel.Instance;
            return viewModel.Show_AddAIPanel &&
                   viewModel.Show_AddAIPanel_Custom &&
                   activeList.Items.Count > 0;
        }

        private void MoveCustomLordSelection(int direction)
        {
            int itemCount = activeList.Items.Count;
            int currentIndex = activeList.SelectedIndex;
            int nextIndex;
            if (currentIndex < 0)
                nextIndex = direction < 0 ? itemCount - 1 : 0;
            else
                nextIndex = Math.Max(0, Math.Min(itemCount - 1, currentIndex + direction));

            if (nextIndex != currentIndex)
                activeList.SelectedIndex = nextIndex;

            if (activeList.SelectedItem != null)
                activeList.ScrollIntoView(activeList.SelectedItem);

            if (!keyboardRoutingLogged)
            {
                keyboardRoutingLogged = true;
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CustomLordListEnhancementHook/MoveCustomLordSelection", "Bugfixes and QoL routed arrow-key navigation to the open custom-lord list.");
            }
        }

        private void Inject(FRONT_Multiplayer self)
        {
            if(self.FindName("CustomLordHeaderPanel")!=null)return;
            var list=(ListView)self.FindName("CustomLordList");
            FrameworkElement ancestor=list;
            while(ancestor!=null && !(ancestor is Grid && ancestor.Width==700 && ancestor.Height==360))
                ancestor=ancestor.Parent as FrameworkElement;
            if(!(ancestor is Grid card) || !(card.Parent is Panel outer))throw new InvalidOperationException("Custom Lord panel");
            var header=OriginalUi.Element("Lobby","CustomLordHeaderPanel",list);
            var help=OriginalUi.Element("Lobby","CustomLordSortHelpPanel",list);
            var search=OriginalUi.Element("Lobby","CustomLordSearchPanel",list);
            var columns=(GridView)OriginalUi.Parse("Lobby","CustomLordColumns",list);
            foreach(var item in new[]{header,help,search}) item.DataContext=this;
            card.Background=new SolidColorBrush(Colors.Transparent);
            list.View=columns;
            var parent=(Panel)list.Parent;
            parent.Children.Insert(parent.Children.IndexOf(list),header);
            foreach(var child in card.Children)
            {
                if(!(child is Grid row))continue;
                for(int index=0;index<row.Children.Count;index++)
                    if(row.Children[index] is Button action && action.CommandParameter as string=="AddCustomLord")
                    {row.Children.Insert(index,search);break;}
            }
            if(search.Parent==null)throw new InvalidOperationException("Missing AddCustomLord host");
            outer.Children.Insert(outer.Children.IndexOf(card)+1,help);
            foreach(var child in outer.Children)
                if(child is Grid settings && BindingOperations.GetBinding(settings,UIElement.VisibilityProperty)?.Path?.Path=="Show_MPSettings")
                    Panel.SetZIndex(settings,1000);
            self.RegisterName("CustomLordHelpCard",card);
            self.RegisterName("CustomLordHeaderPanel",header);
            self.RegisterName("CustomLordSearchBox",search.FindName("CustomLordSearchBox"));
            foreach(var id in new[]{"CustomLordTypeHeader","CustomLordNameHeader","CustomLordPowerHeader"})
                self.RegisterName(id,header.FindName(id));
        }

        private void Attach(FRONT_Multiplayer self)
        {
            if (ReferenceEquals(activeView, self) && activeList != null && activeSearchBox != null)
                return;

            if (activeList != null)
                activeList.SelectionChanged -= CustomLordSelectionChanged;
            if (headerPanel != null)
                headerPanel.IsVisibleChanged -= HeaderPanelVisibilityChanged;
            if (helpCard != null)
            {
                helpCard.MouseLeave -= HelpCardMouseLeave;
                helpCard.IsVisibleChanged -= HelpCardVisibilityChanged;
                helpCard.Unloaded -= HelpCardUnloaded;
            }
            if (typeHeader != null)
                typeHeader.MouseEnter -= SortHeaderMouseEnter;
            if (nameHeader != null)
                nameHeader.MouseEnter -= SortHeaderMouseEnter;
            if (powerHeader != null)
                powerHeader.MouseEnter -= SortHeaderMouseEnter;
            ClearSortHeaderHelp();

            ListView list = self.FindName("CustomLordList") as ListView;
            TextBox searchBox = self.FindName("CustomLordSearchBox") as TextBox;
            if (list == null || searchBox == null)
                throw new InvalidOperationException("The patched custom-lord list controls were not found.");

            GridView gridView = list.View as GridView;
            if (gridView == null || gridView.Columns.Count != 3)
                throw new InvalidOperationException("The patched custom-lord GridView does not contain three columns.");

            GridViewColumnHeader newTypeHeader = self.FindName("CustomLordTypeHeader") as GridViewColumnHeader;
            GridViewColumnHeader newNameHeader = self.FindName("CustomLordNameHeader") as GridViewColumnHeader;
            GridViewColumnHeader newPowerHeader = self.FindName("CustomLordPowerHeader") as GridViewColumnHeader;
            Grid newHeaderPanel = self.FindName("CustomLordHeaderPanel") as Grid;
            Grid newHelpCard = self.FindName("CustomLordHelpCard") as Grid;
            if (newTypeHeader == null || newNameHeader == null || newPowerHeader == null ||
                newHeaderPanel == null || newHelpCard == null)
                throw new InvalidOperationException("The patched custom-lord column headers were not found.");

            activeView = self;
            activeList = list;
            activeSearchBox = searchBox;
            typeHeader = newTypeHeader;
            nameHeader = newNameHeader;
            powerHeader = newPowerHeader;
            headerPanel = newHeaderPanel;
            helpCard = newHelpCard;

            ((ButtonBase)typeHeader).Click += HeaderClicked;
            ((ButtonBase)nameHeader).Click += HeaderClicked;
            ((ButtonBase)powerHeader).Click += HeaderClicked;
            typeHeader.MouseEnter += SortHeaderMouseEnter;
            nameHeader.MouseEnter += SortHeaderMouseEnter;
            powerHeader.MouseEnter += SortHeaderMouseEnter;
            headerPanel.IsVisibleChanged += HeaderPanelVisibilityChanged;
            helpCard.MouseLeave += HelpCardMouseLeave;
            helpCard.IsVisibleChanged += HelpCardVisibilityChanged;
            helpCard.Unloaded += HelpCardUnloaded;
            activeList.SelectionChanged += CustomLordSelectionChanged;
            activeSearchBox.IsKeyboardFocusedChanged += SearchFocusChanged;

            // Reapply a retained query when the frontend recreates its lobby view.
            if (!string.Equals(activeSearchBox.Text, searchText, StringComparison.Ordinal))
                activeSearchBox.Text = searchText;

            UpdateSelectedLordPortrait();
        }

        private void CustomLordSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateSelectedLordPortrait();
        }

        private void SortHeaderMouseEnter(object sender, MouseEventArgs e)
        {
            if (!IsActive || headerPanel?.IsVisible != true ||
                !MainViewModel.Instance.Show_AddAIPanel_Custom)
                return;

            GridViewColumnHeader header = sender as GridViewColumnHeader;
            string tag = header?.Tag as string;
            string help = string.Equals(tag, "Workshop", StringComparison.Ordinal)
                ? WorkshopSortHelpText
                : string.Equals(tag, "Power", StringComparison.Ordinal)
                    ? PowerSortHelpText
                    : string.Equals(tag, "Name", StringComparison.Ordinal)
                        ? NameSortHelpText
                        : string.Empty;
            if (string.IsNullOrEmpty(help))
                return;

            hoveredSortHeader = header;
            sortHeaderHelpText = help;
            OnPropertyChanged(nameof(SortHeaderHelpText));
            OnPropertyChanged(nameof(SortHeaderHelpVisibility));
        }

        private void HelpCardMouseLeave(object sender, MouseEventArgs e) =>
            ClearSortHeaderHelp();

        private void HelpCardVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is bool visible && !visible)
                ClearSortHeaderHelp();
        }

        private void HelpCardUnloaded(object sender, RoutedEventArgs e) =>
            ClearSortHeaderHelp();

        private void HeaderPanelVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is bool visible && !visible)
                ClearSortHeaderHelp();
        }

        private void ClearSortHeaderHelp()
        {
            if (hoveredSortHeader == null)
                return;
            hoveredSortHeader = null;
            sortHeaderHelpText = string.Empty;
            OnPropertyChanged(nameof(SortHeaderHelpText));
            OnPropertyChanged(nameof(SortHeaderHelpVisibility));
        }

        private void HeaderClicked(object sender, RoutedEventArgs e)
        {
            if (!IsActive)
                return;

            GridViewColumnHeader header = sender as GridViewColumnHeader;
            string tag = header?.Tag as string;
            SortField requested;
            if (string.Equals(tag, "Power", StringComparison.Ordinal))
                requested = SortField.Power;
            else if (string.Equals(tag, "Workshop", StringComparison.Ordinal))
                requested = SortField.Workshop;
            else
                requested = SortField.Name;

            if (sortField == requested)
                sortAscending = !sortAscending;
            else
            {
                sortField = requested;
                // Names begin A-Z; power and the Steam column begin with their highlighted group.
                sortAscending = requested == SortField.Name;
            }

            RefreshRows();
        }

        private void SearchFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            searchHasFocus = e.NewValue is bool focused && focused;
            MainViewModel.Instance.SetNoesisKeyboardState(searchHasFocus);
            OnPropertyChanged(nameof(SearchPlaceholderVisibility));
        }

        private void ClearSearch()
        {
            SearchText = string.Empty;
            if (activeSearchBox != null)
                activeSearchBox.Text = string.Empty;
        }

        private bool CanAddRandomCustomLord()
        {
            return IsActive && activeView != null && activeList != null && rows.Count > 0;
        }

        private void AddRandomCustomLord()
        {
            if (!CanAddRandomCustomLord())
                return;

            // Selecting a visible row makes an active search constrain the random pool.
            activeList.SelectedItem = rows[random.Next(rows.Count)];
            // Reuse Vanilla's host, capacity, team, AIC/AIV, audio, and network path.
            activeView.ButtonClicked("AddCustomLord");
        }

        private void RefreshActiveView()
        {
            if (activeView == null || activeList == null)
                return;

            GridView gridView = activeList.View as GridView;
            if (gridView == null || gridView.Columns.Count != 3)
                return;

            bool active = IsActive;
            if (!active)
                ClearSortHeaderHelp();
            gridView.Columns[1].Width = active ? 280f : 370f;
            gridView.Columns[2].Width = active ? 90f : 0f;
            activeList.Margin = active ? new Thickness(0f, 24f, 0f, 0f) : new Thickness(0f);
            typeHeader.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            nameHeader.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            powerHeader.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

            RefreshRows();
            if (!firstRefreshLogged)
            {
                firstRefreshLogged = true;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CustomLordListEnhancementHook/RefreshActiveView", $"Bugfixes and QoL custom-lord list refreshed. enabled={active}, entries={rows.Count}");
            }
        }

        private void RefreshRows()
        {
            if (activeView == null || activeList == null)
                return;

            CustomisationFileManager.CustomLord selectedLord =
                (activeList.SelectedItem as FileRow)?.lord;
            List<CustomisationFileManager.CustomLord> lords =
                CustomisationFileManager.Instance.GetCustomLords();

            if (IsActive)
            {
                lords.RemoveAll(lord => !MatchesSearch(lord));
                if (sortField != SortField.None)
                    lords.Sort(CompareLords);
            }

            rows.Clear();
            FileRow selectedRow = null;
            foreach (CustomisationFileManager.CustomLord lord in lords)
            {
                FileRow row = new FileRow
                {
                    Text1 = lord.lordDisplayName,
                    Text2 = IsActive ? GetPower(lord).ToString() : string.Empty,
                    lord = lord,
                    TypeImage = lord.workshop ? MainViewModel.Instance.GameSprites[89] : null
                };
                rows.Add(row);
                if (ReferenceEquals(lord, selectedLord))
                    selectedRow = row;
            }

            activeList.ItemsSource = rows;
            if (selectedRow != null)
                activeList.SelectedItem = selectedRow;
            else if (rows.Count > 0)
                activeList.SelectedIndex = 0;

            UpdateSelectedLordPortrait();
            RandomCustomLordCommand.RaiseCanExecuteChanged();
        }

        private void UpdateSelectedLordPortrait()
        {
            TextureSource portrait = (activeList?.SelectedItem as FileRow)?.lord?.image;
            if (ReferenceEquals(selectedLordPortrait, portrait))
                return;

            selectedLordPortrait = portrait;
            OnPropertyChanged(nameof(SelectedLordPortrait));
            OnPropertyChanged(nameof(SelectedLordPortraitVisibility));
        }

        private bool MatchesSearch(CustomisationFileManager.CustomLord lord)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return true;

            return ContainsIgnoreCase(lord.lordDisplayName, searchText) ||
                   ContainsIgnoreCase(lord.lordName, searchText);
        }

        private int CompareLords(CustomisationFileManager.CustomLord left, CustomisationFileManager.CustomLord right)
        {
            int comparison;
            if (sortField == SortField.Workshop)
            {
                comparison = left.workshop.CompareTo(right.workshop);
                if (!sortAscending)
                    comparison = -comparison;
                if (comparison != 0)
                    return comparison;
            }
            else if (sortField == SortField.Power)
            {
                comparison = GetPower(left).CompareTo(GetPower(right));
                if (!sortAscending)
                    comparison = -comparison;
                if (comparison != 0)
                    return comparison;
            }

            comparison = StringComparer.CurrentCultureIgnoreCase.Compare(
                left?.lordDisplayName ?? string.Empty,
                right?.lordDisplayName ?? string.Empty);
            return sortField == SortField.Name && !sortAscending ? -comparison : comparison;
        }

        private static int GetPower(CustomisationFileManager.CustomLord lord)
        {
            // Vanilla selects configs[0] when the lord is first added, so the list reports that same AIC.
            return lord?.configs != null && lord.configs.Count > 0
                ? lord.configs[0].lordData.lord_power_display_level
                : 0;
        }

        private static bool ContainsIgnoreCase(string value, string query)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

