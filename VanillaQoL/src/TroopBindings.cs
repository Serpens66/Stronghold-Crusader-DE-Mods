global using GM=Enums.GM;
using System;
using System.ComponentModel;
using Noesis;
namespace APIShared
{
    public enum LordSkin
    {
        /// <summary>No recognized Lord material was available.</summary>
        Unknown = 0,
        /// <summary>The default Crusader Lord.</summary>
        Crusader = 1,
        /// <summary>The Arabic Lord.</summary>
        Arabic = 2,
        /// <summary>The Bedouin Lord.</summary>
        Bedouin = 3,
        /// <summary>The Scribe.</summary>
        Scribe = 4,
        /// <summary>The female Crusader Lord.</summary>
        CrusaderFemale = 5,
        /// <summary>Bessy, the crowned cow.</summary>
        Bessy = 6,
        /// <summary>The female Arabic Lord.</summary>
        ArabicFemale = 7,
        /// <summary>The female Bedouin Lord.</summary>
        BedouinFemale = 8
    }


    internal static class LordSkins
    {
        public static bool TryGetFromMaterial(GM material, out LordSkin skin)
        {
            switch (material)
            {
                case GM.GM_BODY_LORD: skin = LordSkin.Crusader; break;
                case GM.GM_BODY_ARABIC_LORD: skin = LordSkin.Arabic; break;
                case GM.GM_BODY_BEDOUIN_LORD: skin = LordSkin.Bedouin; break;
                case GM.GM_BODY_SCRIBE_LORD: skin = LordSkin.Scribe; break;
                case GM.GM_BODY_LORD_FEMALE: skin = LordSkin.CrusaderFemale; break;
                case GM.GM_BODY_LORD_BESSY: skin = LordSkin.Bessy; break;
                case GM.GM_BODY_ARABIC_LORD_FEMALE: skin = LordSkin.ArabicFemale; break;
                case GM.GM_BODY_BEDOUIN_LORD_FEMALE: skin = LordSkin.BedouinFemale; break;
                default: skin = LordSkin.Unknown; return false;
            }
            return true;
        }


    }
}
namespace BugfixesAndQoL
{
    internal sealed class ForeignTroopEntry
    {
        internal int Owner,Type,ColorId,Count;
        internal GM Material;
        internal uint OwnerColorArgb;
        internal ulong CurrentHealth,MaxHealth;
    }
    internal abstract class LocalHealthBinding : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
    }
    internal sealed class SelectedUnitHealthSlotViewModel : LocalHealthBinding
    {
        private static readonly SolidColorBrush GreenBrush =
            new SolidColorBrush(Noesis.Color.FromArgb(byte.MaxValue, 102, 204, 102));
        private static readonly SolidColorBrush YellowBrush =
            new SolidColorBrush(Noesis.Color.FromArgb(byte.MaxValue, 255, 214, 102));
        private static readonly SolidColorBrush RedBrush =
            new SolidColorBrush(Noesis.Color.FromArgb(byte.MaxValue, 255, 102, 102));

        private string currentText = string.Empty;
        private string maximumText = string.Empty;
        private Brush currentForeground = GreenBrush;
        private long displayedCurrent = long.MinValue;
        private long displayedMaximum = long.MinValue;
        private int displayedType = -1;
        private SelectedUnitHealthBand displayedBand;
        private bool hasDisplayedSummary;

        internal static Brush GetBandBrush(SelectedUnitHealthBand band) =>
            band == SelectedUnitHealthBand.Green
                ? GreenBrush
                : band == SelectedUnitHealthBand.Yellow
                    ? YellowBrush
                    : RedBrush;

        public string CurrentText
        {
            get => currentText;
            private set
            {
                if (currentText == value)
                    return;
                currentText = value;
                OnPropertyChanged(nameof(CurrentText));
            }
        }

        public string MaximumText
        {
            get => maximumText;
            private set
            {
                if (maximumText == value)
                    return;
                maximumText = value;
                OnPropertyChanged(nameof(MaximumText));
            }
        }

        public Brush CurrentForeground
        {
            get => currentForeground;
            private set
            {
                if (ReferenceEquals(currentForeground, value))
                    return;
                currentForeground = value;
                OnPropertyChanged(nameof(CurrentForeground));
            }
        }

        public void Show(int type, SelectedUnitHealthSummary summary)
        {
            long current = SelectedUnitHealthSummary.ScaleForDisplay(summary.CurrentHealth);
            long maximum = SelectedUnitHealthSummary.ScaleForDisplay(summary.MaximumHealth);
            SelectedUnitHealthBand band = summary.Band;
            if (hasDisplayedSummary && displayedType == type && displayedCurrent == current &&
                displayedMaximum == maximum && displayedBand == band)
            {
                return;
            }

            displayedType = type;
            displayedCurrent = current;
            displayedMaximum = maximum;
            displayedBand = band;
            hasDisplayedSummary = true;
            CurrentText = current.ToString();
            MaximumText = maximum.ToString();
            CurrentForeground = GetBandBrush(band);
        }

        public void Clear()
        {
            if (!hasDisplayedSummary && currentText.Length == 0 && maximumText.Length == 0)
                return;

            hasDisplayedSummary = false;
            displayedType = -1;
            displayedCurrent = long.MinValue;
            displayedMaximum = long.MinValue;
            CurrentText = string.Empty;
            MaximumText = string.Empty;
        }
    }

    internal sealed class SelectedUnitHealthViewModel : LocalHealthBinding
    {
        private Visibility healthVisibility = Visibility.Collapsed;
        public SelectedUnitHealthViewModel()
        {
            Slots = new SelectedUnitHealthSlotViewModel[SelectedUnitHealthPageLayout.SlotCount];
            for (int i = 0; i < Slots.Length; i++)
                Slots[i] = new SelectedUnitHealthSlotViewModel();
        }

        public SelectedUnitHealthSlotViewModel[] Slots { get; }
        public SelectedUnitHealthSlotViewModel Slot1 => Slots[0];
        public SelectedUnitHealthSlotViewModel Slot2 => Slots[1];
        public SelectedUnitHealthSlotViewModel Slot3 => Slots[2];
        public SelectedUnitHealthSlotViewModel Slot4 => Slots[3];
        public SelectedUnitHealthSlotViewModel Slot5 => Slots[4];
        public SelectedUnitHealthSlotViewModel Slot6 => Slots[5];
        public SelectedUnitHealthSlotViewModel Slot7 => Slots[6];
        public SelectedUnitHealthSlotViewModel Slot8 => Slots[7];

        public Visibility HealthVisibility
        {
            get => healthVisibility;
            private set
            {
                if (healthVisibility == value)
                    return;
                healthVisibility = value;
                OnPropertyChanged(nameof(HealthVisibility));
            }
        }

        public void Show(SelectedUnitHealthSummary[] summaries, int[] visibleTypes)
        {
            bool anyVisible = false;
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                int type = visibleTypes != null && slot < visibleTypes.Length ? visibleTypes[slot] : -1;
                if (type >= 0 && type < summaries.Length && summaries[type].HasUnits)
                {
                    Slots[slot].Show(type, summaries[type]);
                    anyVisible = true;
                }
                else
                {
                    Slots[slot].Clear();
                }
            }

            HealthVisibility = anyVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ShowSlots(SelectedUnitHealthSummary[] summaries)
        {
            bool anyVisible = false;
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                if (summaries != null && slot < summaries.Length && summaries[slot].HasUnits)
                {
                    Slots[slot].Show(int.MinValue + slot, summaries[slot]);
                    anyVisible = true;
                }
                else Slots[slot].Clear();
            }
            HealthVisibility = anyVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Hide()
        {
            HealthVisibility = Visibility.Collapsed;
            for (int i = 0; i < Slots.Length; i++)
                Slots[i].Clear();
        }
    }
}
