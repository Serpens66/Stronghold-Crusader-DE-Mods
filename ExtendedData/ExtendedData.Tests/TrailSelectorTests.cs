using APIShared.ModSettings;
using ExtendedData;
using ExtendedData.Core;
using Noesis;

internal static class TrailSelectorTests
{
    internal static void Run()
    {
        var settings = TrailIntegration.Settings = new ExtendedDataSettingsViewModel();
        ComboBox Create(string name)
        {
            var box = new ComboBox();
            TrailRule.SetKey(box, "test|" + name);
            box.Load();
            if (box.Visibility != Visibility.Collapsed) throw new Exception("Selector outside Trail Maker");
            return box;
        }
        var all = Create("*");
        var table = Create("Buying,Selling");
        var single = Create("Enabled");
        var unknown = Create("Unknown");
        settings.ShowRules(true);
        if (all.SelectedIndex != 2 || table.Visibility != Visibility.Visible ||
            unknown.Visibility != Visibility.Collapsed || settings.Writes != 0) throw new Exception("Initial selection");
        var input = new FrameworkElement();
        TrailRule.SetInput(input, "test|Buying,Selling");
        input.Load();
        table.SelectedIndex = 1;
        if (input.IsEnabled || input.Opacity >= 1 || !table.IsEnabled) throw new Exception("Host table lock");
        if (all.SelectedIndex != 3 || single.SelectedIndex != 2 || settings.Writes != 1 ||
            settings.GetTrailPropertyMode("test", "Selling") != TrailSettingMode.Player) throw new Exception("Grouped edit");
        single.Unload();
        all.SelectedIndex = 0;
        if (settings.Writes != 2 || table.SelectedIndex != 0 || single.SelectedIndex != 2)
            throw new Exception("Bulk edit or unloaded listener");
        single.Load();
        if (single.SelectedIndex != 0 || settings.Writes != 2) throw new Exception("View reload changed preferences");
        if (input.IsEnabled) throw new Exception("Default must lock the table");
        table.SelectedIndex = 2;
        if (!input.IsEnabled || input.Opacity != 1) throw new Exception("Author did not unlock table");
        all.SelectedIndex = 0;
        settings.ShowRules(false);
        if (!input.IsEnabled || input.Opacity != 1) throw new Exception("Stale lock outside maker");
        if (all.Visibility != Visibility.Collapsed || single.Visibility != Visibility.Collapsed)
            throw new Exception("Leaving the maker did not collapse the controls");
    }
}

namespace ExtendedData
{
    internal sealed partial class ExtendedDataSettingsViewModel
    {
        private class Settings { public int Buying { get; set; } public int Selling { get; set; } public bool Enabled { get; set; } }
        private readonly TrailRules rules = new();
        internal event Action RuleChanged;
        internal bool Authoring;
        internal int Writes;
        internal void ShowRules(bool value) { Authoring = value; RuleChanged?.Invoke(); }
        internal TrailModCompatibilityInfo Participant(string id) => new(id, id, typeof(Settings).GetProperties(), null, new Settings());
        internal bool IsWritableRule(object endpoint, string key) => true;
        internal bool TryGetDefault(string id, object source, string name, out byte[] value) { value = null; return false; }
        internal TrailSettingMode GetTrailPropertyMode(string id, string name) => rules.Current(id, name);
        internal void ChangeRules(string id, string[] names, TrailSettingMode mode)
        {
            Writes++;
            rules.Select(id, names, mode);
            RuleChanged?.Invoke();
        }
    }
}

namespace Noesis
{
    public sealed class SelectionChangedEventArgs : EventArgs { }
    public sealed class ToolTip { public object Content; }
    public static class ToolTipService { public static object GetToolTip(object box) => new ToolTip(); }
    public sealed partial class ComboBox
    {
        public object ItemsSource;
        public event EventHandler<SelectionChangedEventArgs> SelectionChanged;
        private int index = -1;
        public int SelectedIndex
        {
            get => index;
            set { if (index == value) return; index = value; SelectionChanged?.Invoke(this, new()); }
        }
    }
    public sealed class PropertyMetadata
    {
        public Action<DependencyObject, DependencyPropertyChangedEventArgs> Callback;
        public PropertyMetadata(string initial, Action<DependencyObject, DependencyPropertyChangedEventArgs> callback) { Callback = callback; }
    }
    public sealed class DependencyProperty
    {
        public PropertyMetadata Metadata;
        public static DependencyProperty RegisterAttached(string key, Type type, Type owner, PropertyMetadata meta) => new() { Metadata = meta };
    }
    public partial class DependencyObject
    {
        private object value;
        public object GetValue(DependencyProperty property) => value;
        public void SetValue(DependencyProperty property, object next)
        {
            object old = value;
            value = next;
            property.Metadata.Callback(this, new() { OldValue = old, NewValue = next });
        }
    }
}
