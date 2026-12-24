using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using BepInEx.Configuration;
using VanillaQoL;

// Local contracts for the two imports in the shared BlueprintHudViewModel.
// No Extender assembly, type discovery or global UI registry is involved.
namespace SHCDESE.NoesisUtil
{
    internal sealed class RelayCommand : UiCommand
    {
        internal RelayCommand(Action execute,Func<bool> enabled=null):base(execute,enabled){}
        internal void RaiseCanExecuteChanged()=>Changed();
    }
}

namespace SHCDESE.API
{
    internal sealed class GameXAMLManagerAPI
    {
        internal static readonly GameXAMLManagerAPI Instance=new GameXAMLManagerAPI();
        internal SHCDESE.NoesisUtil.INoesisElementBindingAware goods;
        internal void RegisterBinding(string id,SHCDESE.NoesisUtil.INoesisElementBindingAware binding)=>goods=binding;
        internal Noesis.FrameworkElement FindGlobalElement(string id)=>
            Blueprint.panel?.Name==id ? Blueprint.panel : null;
    }
}

namespace CastlePlanner
{
    internal static class SerpLocalization
    {
        internal static string Get(string key)=>OriginalUi.Text("Planner",key);
    }

    internal sealed class BulkObservableCollection<T> : ObservableCollection<T>
    {
        internal void ReplaceWith(IEnumerable<T> source)
        {
            Items.Clear();
            foreach(T item in source) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs("Count"));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
                System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    // Only the manual blueprint mode is available. The synchronized castle
    // spawn preview must stay collapsed and its command cannot be executed.
    internal sealed class FreeCastlePreviewRuntime
    {
        internal event PropertyChangedEventHandler PropertyChanged {add{} remove{}}
        internal bool CanConfirm=>false;
        internal bool IsPreviewActive=>false;
        internal bool HasRotatableSelection=>false;
        internal bool HasSelectedCastle=>false;
        internal bool IsLocalConfirmed=>false;
        internal string TitleText=>string.Empty;
        internal string TimerText=>string.Empty;
        internal string StatusText=>string.Empty;
        internal string RotationText=>string.Empty;
        internal string ConfirmText=>string.Empty;
        internal string NothingText=>string.Empty;
        internal string KeepOnlyText=>string.Empty;
        internal string SelectedChoice{get;set;}
        internal string SelectedRotation{get;set;}
        internal ObservableCollection<string> CastleChoices {get;}=new ObservableCollection<string>();
        internal ObservableCollection<string> RotationChoices {get;}=new ObservableCollection<string>();
        internal ICommand ConfirmCommand {get;}=new UiCommand(()=>{},()=>false);
    }

    internal sealed class BlueprintParticipantCommand : UiCommand
    {
        internal BlueprintParticipantCommand(ICommand inner,Func<bool> allowed)
            :base(()=>inner.Execute(null),()=>allowed() && inner.CanExecute(null)){}
        internal void NotifyChanged()=>Changed();
    }

    internal sealed class CastlePlannerSettingsViewModel : INotifyPropertyChanged
    {
        readonly ConfigEntry<double> left,top;
        readonly ConfigEntry<float> scale,alpha;
        readonly ConfigEntry<bool> forts,buildings,ground,fear;
        readonly Action<string> select;
        readonly Action redraw;
        string current;
        public event PropertyChangedEventHandler PropertyChanged;
        internal CastlePlannerSettingsViewModel(ConfigFile config,ConfigEntry<float> size,ConfigEntry<float> opacity,
            Action<string> select,Action redraw)
        {
            this.select=select;this.redraw=redraw;
            scale=size;alpha=opacity;
            left=config.Bind("Blueprint","PanelX",-1d,"Normalized horizontal position");
            top=config.Bind("Blueprint","PanelY",-1d,"Normalized vertical position");
            forts=config.Bind("Blueprint","Fortifications",true,"Show fortifications");
            buildings=config.Bind("Blueprint","Buildings",true,"Show buildings");
            ground=config.Bind("Blueprint","GroundFeatures",true,"Show defensive ground features");
            fear=config.Bind("Blueprint","Fear",true,"Show fear buildings");
        }
        void Changed(string property)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
        void Set<T>(ConfigEntry<T> entry,T value,[System.Runtime.CompilerServices.CallerMemberName]string name=null)
        {
            if(EqualityComparer<T>.Default.Equals(value,entry.Value)) return;
            entry.Value=value;
            Changed(name);
            if(name==nameof(BlueprintIconScale)) Changed(nameof(BlueprintIconScaleText));
            if(name==nameof(BlueprintIconAlpha)) Changed(nameof(BlueprintIconAlphaText));
            redraw();
        }
        internal bool AllowRotation=>false;
        internal bool BlueprintShowFortifications {get=>forts.Value;set=>Set(forts,value);}
        internal bool BlueprintShowBuildings {get=>buildings.Value;set=>Set(buildings,value);}
        internal bool BlueprintShowDefensiveGroundFeatures {get=>ground.Value;set=>Set(ground,value);}
        internal bool BlueprintShowFearFactorBuildings {get=>fear.Value;set=>Set(fear,value);}
        internal static float Normalize(double value,bool size)
        {
            if(double.IsNaN(value) || double.IsInfinity(value))return size?1f:.3f;
            return (float)Math.Round(Math.Max(size?.05:0,Math.Min(1,value)),2,MidpointRounding.AwayFromZero);
        }
        internal double BlueprintIconScale {get=>scale.Value;set=>Set(scale,Normalize(value,true));}
        internal double BlueprintIconAlpha {get=>alpha.Value;set=>Set(alpha,Normalize(value,false));}
        internal string BlueprintIconScaleText=>BlueprintIconScale.ToString("0.00");
        internal string BlueprintIconAlphaText=>BlueprintIconAlpha.ToString("0.00");
        internal readonly BulkObservableCollection<string> CastleOptions=new BulkObservableCollection<string>();
        internal int AvailableFileCount=>CastleOptions.Count;
        internal string SelectedCastle
        {
            get=>current;
            set { if(value==current) return; Sync(value); select(value); }
        }
        internal void Sync(string value) { if(current==value)return; current=value; Changed(nameof(SelectedCastle)); }
        readonly Dictionary<string,string> displayNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal void Catalog(List<string> paths,string selected)
        {
            if(CastleOptions.SequenceEqual(paths)){Sync(selected);return;}
            displayNames.Clear();
            var options=paths.Select(path=>System.IO.Path.IsPathRooted(path)?
                "[CustomLords] "+System.IO.Path.GetDirectoryName(path)+"\\"+System.IO.Path.GetFileName(path):
                "[Vanilla] "+path.Substring("Vanilla ".Length).Replace(" ","")+".aivjson").ToArray();
            var names=AivOptionDisplayNames.Build(options);
            for(int i=0;i<paths.Count;i++)displayNames[paths[i]]=names[options[i]];
            CastleOptions.ReplaceWith(paths);
            Sync(selected);
            Changed(nameof(AvailableFileCount));
        }
        internal string GetCastleDisplayName(string option)
        {
            if(option!=null && displayNames.TryGetValue(option,out string label))return label;
            if(string.IsNullOrEmpty(option) || !System.IO.Path.IsPathRooted(option)) return option??"";
            return System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(option))+"/"+
                System.IO.Path.GetFileNameWithoutExtension(option);
        }
        internal bool TryResolveCastleDisplayName(string display,IEnumerable<string> options,out string option)
        {
            option=options.FirstOrDefault(x=>GetCastleDisplayName(x)==display);
            return option!=null;
        }
        internal void LogBlueprintHudMessage(string message)=>Plugin.Log.LogDebug(message);
        internal bool TryGetBlueprintHudPosition(out double x,out double y)
        {
            x=left.Value;y=top.Value;
            return x>=0 && x<=1 && y>=0 && y<=1;
        }
        internal void SaveBlueprintHudPosition(double x,double y){left.Value=x;top.Value=y;}
    }
}
