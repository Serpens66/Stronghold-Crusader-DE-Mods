using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using APIShared.Costs;

namespace Shared
{
    // One immutable, sparse host setting. Unknown variant and provider keys survive
    // round trips while their owning mod is absent. Blank inherits, zero overrides.
    internal sealed class CostProfiles
    {
        private readonly SortedDictionary<string, SortedDictionary<string, int>> rows =
            new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);

        // The existing host keys retain independent mission selection and preset locks.
        // Fixed rows use the original encoding. Signed rows carry an explicit version.
        internal const string Prefix = "v2|";
        internal const string Horse = "HORSE";
        internal const string Credit = "GOLD_CREDIT";
        private readonly bool relative;

        internal CostProfiles(string text = "", bool changes = false)
        {
            relative = changes;
            if (string.IsNullOrEmpty(text)) return;
            if (changes)
            {
                if (!text.StartsWith(Prefix, StringComparison.Ordinal)) throw new FormatException("Invalid adjustment version.");
                text = text.Substring(Prefix.Length);
                if (text.Length == 0) return;
            }
            foreach (string record in text.Split(';'))
            {
                string[] fields = record.Split(',');
                if (fields.Length != 4 || (fields[0] != "H" && fields[0] != "A") ||
                    !int.TryParse(fields[3], relative ? NumberStyles.AllowLeadingSign : NumberStyles.None, CultureInfo.InvariantCulture, out int amount) ||
                    amount < -10000 || amount > 10000 || fields[1].Length == 0 || fields[2].Length == 0)
                    throw new FormatException("Invalid cost profile.");
                Put(fields[0] + Uri.UnescapeDataString(fields[1]), Uri.UnescapeDataString(fields[2]), amount);
            }
        }

        private void Put(string row, string good, int amount)
        {
            if (!rows.TryGetValue(row, out var costs))
                rows.Add(row, costs = new SortedDictionary<string, int>(StringComparer.Ordinal));
            if (relative && amount == 0) costs.Remove(good);
            else costs[good] = amount;
        }

        internal string Read(string target, bool ai, string good) =>
            rows.TryGetValue((ai ? "A" : "H") + target, out var costs) && costs.TryGetValue(good, out int n)
                ? n.ToString(CultureInfo.InvariantCulture) : string.Empty;

        internal string Edit(string target, bool ai, string good, string text)
        {
            bool clear = string.IsNullOrWhiteSpace(text);
            int amount = 0;
            if (!clear && (!int.TryParse(text.Trim(), relative ? NumberStyles.AllowLeadingSign : NumberStyles.None,
                CultureInfo.InvariantCulture, out amount) || amount < -10000 || amount > 10000)) return null;
            var copy = new CostProfiles(ToString(), relative);
            string row = (ai ? "A" : "H") + target;
            if (clear)
            {
                if (copy.rows.TryGetValue(row, out var cells)) cells.Remove(good);
            }
            else copy.Put(row, good, amount);
            return copy.ToString();
        }

        internal void Import(string target, string good, int amount)
        {
            if (!relative) throw new InvalidOperationException();
            if (amount != 0) Put("H" + target, good, amount);
        }

        internal int Resolve(string target, bool ai, string good, int basis)
        {
            if (!rows.TryGetValue((ai ? "A" : "H") + target, out var costs) ||
                !costs.TryGetValue(good, out int n)) return basis;
            return relative ? (int)Math.Max(0L, Math.Min(int.MaxValue, (long)basis + n)) : n;
        }

        internal IEnumerable<KeyValuePair<string,int>> HumanValues(string target)
        {
            if (rows.TryGetValue("H" + target, out var cells))
                foreach (var cell in cells) yield return cell;
        }

        internal IEnumerable<string> HumanTargets
        {
            get { foreach (var row in rows.Keys) if (row[0] == 'H') yield return row.Substring(1); }
        }

        // Unknown inherited prices (e.g. an external variant) stay unknown until overridden.
        internal string Preview(CostProfiles adjustments, string target, bool ai, string good, int? basis, bool unitGold = false)
        {
            int amount = Resolve(target, ai, good, basis ?? -1);
            if (amount < 0) return "?";
            amount = adjustments.Resolve(target, ai, good, amount);
            return (unitGold ? amount : Math.Min(10000, amount)).ToString(CultureInfo.InvariantCulture);
        }

        internal void Apply(string target, PurchasePrice price)
        {
            if (rows.Count == 0 || target == null || !rows.TryGetValue((price.IsAI ? "A" : "H") + target, out var costs)) return;
            foreach (var pair in costs)
                if (pair.Key != Horse && pair.Key != Credit &&
                    (price.Building.IsValid || pair.Key != nameof(SHCDESE.Interop.eGoods.STORED_GOLD)))
                    price.Set(pair.Key, relative ? Math.Max(0, Math.Min(10000, price.Get(pair.Key) + pair.Value)) : pair.Value);
        }

        public override string ToString()
        {
            var records = new List<string>();
            foreach (var row in rows)
                foreach (var pair in row.Value)
                    records.Add(row.Key[0] + "," + Uri.EscapeDataString(row.Key.Substring(1)) + "," +
                        Uri.EscapeDataString(pair.Key) + "," + pair.Value.ToString(CultureInfo.InvariantCulture));
            return (relative ? Prefix : "") + string.Join(";", records);
        }
    }

    public sealed class CostProfileCell : INotifyPropertyChanged
    {
        private readonly Func<bool, string> preview;
        private readonly Func<bool, string> read;
        private readonly Action<bool, string> write;
        private readonly Func<bool, string> change;
        private readonly Action<bool, string> setChange;
        internal CostProfileCell(string label, string key, string help, Func<bool, string, string> get,
            Action<bool, string, string> set, Func<bool, string, string> getChange, Action<bool, string, string> editChange,
            Func<bool, string, string> total)
        {
            Label = label;
            preview = ai => total(ai, key);
            Help = help;
            change = ai => getChange(ai, key);
            setChange = (ai, value) => editChange(ai, key, value);
            read = ai => get(ai, key);
            write = (ai, value) => set(ai, key, value);
        }
        public string Label { get; }
        public string Help { get; }
        public string Human { get => read(false); set { write(false, value); Notify(nameof(Human)); Notify(nameof(HumanTotal)); } }
        public string AI { get => read(true); set { write(true, value); Notify(nameof(AI)); Notify(nameof(AITotal)); } }
        public string HumanChange { get => change(false); set { setChange(false, value); Notify(nameof(HumanChange)); Notify(nameof(HumanTotal)); } }
        public string AIChange { get => change(true); set { setChange(true, value); Notify(nameof(AIChange)); Notify(nameof(AITotal)); } }
        public string HumanTotal => preview(false);
        public string AITotal => preview(true);
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
