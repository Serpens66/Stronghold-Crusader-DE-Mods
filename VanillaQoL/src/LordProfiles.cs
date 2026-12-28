using BepInEx.Configuration;
using BugfixesAndQoL;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Slot=CrusaderDE.FRONT_Multiplayer.MPAIVInfo;
using View=CrusaderDE.FRONT_Multiplayer_AISettings;

namespace VanillaQoL
{
    internal static partial class LordChoices
    {
        private static ConfigEntry<string> profileSetting;
        private static Presets presets;

        private static void ShowProfiles()
        {
            View view=View.Instance;
            if(view==null) return;
            if(presets==null || !ReferenceEquals(presets.ViewInstance,view))
            {
                presets?.ReleaseSelection();
                presets=new Presets(view);
            }
            presets.Attach();
        }

        internal sealed class Row
        {
            internal AivAicPresetDefinition definition;
            public string Name=>definition.Name;
            public string Saved=>definition.SavedUtc.ToLocalTime().ToString("g");
        }

        internal sealed partial class Presets : INotifyPropertyChanged
        {
            internal readonly View ViewInstance;
            readonly FrameworkElement button,dialog;
            readonly Grid card;
            static readonly System.Reflection.FieldInfo mode=AccessTools.Field(typeof(View),"MPMode");
            static readonly System.Reflection.FieldInfo info=AccessTools.Field(typeof(View),"AIVInfo");
            static readonly string path=Shared.PersonalDataFile.GetPath("BugfixesAndQoL","AivAicPresets.json");
            string key,name="";
            Row selected;
            bool byName,ascending,open;
            int session;
            bool Multiplayer => (bool)mode.GetValue(ViewInstance);
            int Limit => Multiplayer?1:8;
            internal bool Allowed()
            {
                if(!ReferenceEquals(presets,this) || editing==null || !ReferenceEquals(info.GetValue(ViewInstance),editing)
                    || !MainViewModel.viewModelLoaded || !MainViewModel.Instance.Show_MPAISettings) return false;
                var lobby=MainViewModel.Instance.FRONTMultiplayer;
                return lobby!=null && (Multiplayer?Host(lobby):FRONT_Multiplayer.skirmishGame && !lobby.trailMakerMode);
            }
            public event PropertyChangedEventHandler PropertyChanged;
            void Changed(string property)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
            public Visibility SelectionEnhancementVisibility=>Allowed()?Visibility.Visible:Visibility.Collapsed;
            public Visibility PresetDialogVisibility=>open?Visibility.Visible:Visibility.Collapsed;
            public ObservableCollection<Row> PresetRows {get;}=new ObservableCollection<Row>();
            public Row SelectedPreset
            {
                get=>selected;
                set
                {
                    if(ReferenceEquals(value,selected)) return;
                    selected=value;
                    if(value!=null) PresetName=value.Name;
                    Changed(nameof(SelectedPreset));
                    LoadPresetCommand.Changed(); DeletePresetCommand.Changed();
                }
            }
            public string PresetName
            {
                get=>name;
                set { name=value??""; Changed(nameof(PresetName)); SavePresetCommand.Changed(); }
            }
            public UiCommand OpenPresetDialogCommand {get;}
            public UiCommand SavePresetCommand {get;}
            public UiCommand LoadPresetCommand {get;}
            public UiCommand DeletePresetCommand {get;}
            public UiCommand ClosePresetDialogCommand {get;}
            static string T(string suffix)=>OriginalUi.Text("QoL","BugfixesAndQoL.AivAicPreset"+suffix);
            public string PresetButtonText=>T("Button");
            public string PresetButtonHelpText=>T("ButtonHelp");
            public string PresetDialogTitle=>T("DialogTitle");
            public string PresetNameHeaderText=>T("NameHeader");
            public string PresetSavedHeaderText=>T("SavedHeader");
            public string PresetNameHelpText=>T("NameHelp");
            public string PresetNameSortHelpText=>T("NameSortHelp");
            public string PresetSavedSortHelpText=>T("SavedSortHelp");
            public string PresetSaveText=>T("Save");
            public string PresetLoadText=>T("Load");
            public string PresetDeleteText=>T("Delete");
            public string PresetCancelText=>T("Cancel");
            public string PresetSaveHelpText=>T("SaveHelp");
            public string PresetLoadHelpText=>T("LoadHelp");
            public string PresetDeleteHelpText=>T("DeleteHelp");
            public string PresetCancelHelpText=>T("CancelHelp");

            internal Presets(View view)
            {
                ViewInstance=view;
                var ok=(Button)view.FindName("MP_OKSettings");
                var clear=(Button)view.FindName("MP_Clear");
                card=(Grid)ok.Parent;
                var box=(Viewbox)clear.Parent;
                var holder=(Grid)box.Parent;
                button=OriginalUi.Element("AI","BugfixesAndQoLAivPresetButtonHost",card);
                dialog=OriginalUi.Element("AI","BugfixesAndQoLAivPresetDialog",card);
                OpenPresetDialogCommand=new UiCommand(Open,Allowed);
                ClosePresetDialogCommand=new UiCommand(Close);
                SavePresetCommand=new UiCommand(()=>Edit(false),()=>open && name.Trim().Length>0 &&
                    name.Trim().Length<=AivAicPresetStore.MaximumPresetNameLength && Allowed());
                LoadPresetCommand=new UiCommand(Load,()=>open && selected!=null && Allowed());
                DeletePresetCommand=new UiCommand(()=>Edit(true),()=>open && selected!=null && Allowed());
                dialog.DataContext=button.DataContext=this;
                var list=(ListView)dialog.FindName("BugfixesAndQoLAivPresetList");
                list.MouseDoubleClick+=(s,e)=>{
                    if(LoadPresetCommand.CanExecute(null)) { e.Handled=true; LoadPresetCommand.Execute(null); }
                };
                foreach(bool field in new[]{true,false})
                {
                    var header=(GridViewColumnHeader)dialog.FindName("BugfixesAndQoLPreset"+(field?"Name":"Saved")+"Header");
                    header.Click+=(s,e)=>{
                        e.Handled=true;
                        if(!open || !Allowed()) return;
                        ascending=byName==field?!ascending:field;
                        byName=field;
                        Refresh(selected?.Name);
                    };
                    Shared.AiSettingsHelpHover.SetText(header,field?PresetNameSortHelpText:PresetSavedSortHelpText);
                    Shared.AiSettingsHelpHover.SetEnabled(header,true);
                }
                dialog.KeyDown+=(s,e)=>{if(e.Key==Noesis.Key.Escape){e.Handled=true;Close();}};
                var controls=new Grid{Width=340,Height=34,Margin=new Thickness(-40,289,-100,-100),
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
                int position=holder.Children.IndexOf(box);
                holder.Children.Remove(box);
                controls.Children.Add(button);
                controls.Children.Add(box);
                holder.Children.Insert(position,controls);
                card.Children.Insert(card.Children.IndexOf(ok)+1,dialog);
                box.Width=150; box.Height=34; box.Margin=new Thickness(190,0,0,0);
                clear.Width=200; clear.HorizontalAlignment=HorizontalAlignment.Left;clear.VerticalAlignment=VerticalAlignment.Top;
                box.HorizontalAlignment=HorizontalAlignment.Left;box.VerticalAlignment=VerticalAlignment.Top;
                ok.Width=100; ok.Margin=new Thickness(0,0,20,20); ok.HorizontalAlignment=HorizontalAlignment.Right;
                view.IsVisibleChanged+=(s,e)=>{ if(!view.IsVisible){session++; Close();} };
            }

            internal void Attach()
            {
                session++;
                Close();
                CloseSelection();
                if(Allowed()){
                    if(activeView==null) BuildLists();
                    CloseAicDropdown();
                    Shared.AiSettingsHelpHover.RegisterScope(card,aicDropdownPopup);
                    RefreshEnhancedLists();
                }
                Changed(nameof(EnhancementVisibility));
                Changed(nameof(SelectionEnhancementVisibility));
                OpenPresetDialogCommand.Changed();
            }
            void Open()
            {
                key=AivAicPresetStore.BuildLordKey(editing);
                byName=ascending=false;
                PresetName="";
                Refresh(null);
                Show(true);
            }
            void Show(bool value)
            {
                open=value;
                Changed(nameof(PresetDialogVisibility));
                SavePresetCommand.Changed(); LoadPresetCommand.Changed(); DeletePresetCommand.Changed();
                if(value) MainViewModel.Instance.SetNoesisKeyboardState(true);
            }
            void Close()
            {
                if(!open) return;
                Shared.AiSettingsHelpHover.ClearCurrentHelp();
                Show(false);
                if(MainViewModel.viewModelLoaded) MainViewModel.Instance.SetNoesisKeyboardState(ViewInstance.IsVisible);
            }
            // The original store can migrate oversized entries on construction. A standalone
            // client must not rewrite a shared library merely by opening the dialog.
            internal static AivAicPresetStore ReadLibrary(BepInEx.Logging.ManualLogSource logger,string file)
            {
                if(!Shared.RuntimeFiles.Exists(file))return new AivAicPresetStore(logger,file);
                var input=new Shared.PersonalDataFile(file,null,null,maximumReadBytes:16*1024*1024);
                if(!(Shared.DependencyFreeJson.Parse(input.ReadAllText()) is Dictionary<string,object> root) ||
                    !root.TryGetValue("version",out var version) || version?.ToString()!="1" ||
                    !root.TryGetValue("lords",out var data) || !(data is Dictionary<string,object> lords))
                    throw new InvalidDataException("Unknown shared preset format");
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var pair in lords)
                {
                    if(!names.Add(pair.Key) || !(pair.Value is List<object> entries))
                        throw new InvalidDataException("Invalid preset group");
                    foreach(var raw in entries)
                        if(!(raw is Dictionary<string,object> entry) || !entry.TryGetValue("aivs",out var items) ||
                            !(items is List<object> list) || list.Count>AivAicPresetStore.MaximumAivEntries)
                            throw new InvalidDataException("Invalid or oversized preset");
                }
                var store=new AivAicPresetStore(logger,file);
                foreach(var pair in lords)
                    if(store.GetPresets(pair.Key).Count!=((List<object>)pair.Value).Count)
                        throw new InvalidDataException("Ambiguous or unreadable preset");
                return store;
            }
            static AivAicPresetStore Read()=>ReadLibrary(Plugin.Log,path);
            static bool SameAsset(AivAicAssetReference a,AivAicAssetReference b)=>
                ReferenceEquals(a,b) || a!=null && b!=null && a.Name==b.Name && a.Path==b.Path &&
                a.Checksum==b.Checksum && a.LordType==b.LordType && a.BuiltIn==b.BuiltIn && a.Workshop==b.Workshop;
            static bool SamePreset(AivAicPresetDefinition a,AivAicPresetDefinition b)=>
                ReferenceEquals(a,b) || a!=null && b!=null && a.Name==b.Name && a.SavedUtc==b.SavedUtc &&
                a.Rotation==b.Rotation && a.UseVanillaAic==b.UseVanillaAic && SameAsset(a.Aic,b.Aic) &&
                a.Aivs.Count==b.Aivs.Count && a.Aivs.Zip(b.Aivs,SameAsset).All(match=>match);
            void Refresh(string select)
            {
                var entries=Read().GetPresets(key).ToList();
                entries.Sort((a,b)=>{
                    int c=byName?StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name):a.SavedUtc.CompareTo(b.SavedUtc);
                    return c==0?StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name):ascending?c:-c;
                });
                SelectedPreset=null;
                PresetRows.Clear();
                foreach(var entry in entries) PresetRows.Add(new Row{definition=entry});
                SelectedPreset=PresetRows.FirstOrDefault(r=>String.Equals(r.Name,select,StringComparison.OrdinalIgnoreCase));
            }
            void Load()
            {
                var store=Read();
                var entry=store.Find(key,selected.Name);
                if(entry==null || !SamePreset(entry,selected.definition)){Refresh(null);return;}
                var assets=CustomisationFileManager.Instance;
                bool custom=!string.IsNullOrEmpty(editing.lordName);
                var aivs=custom?assets.getLordAIVList(-1,editing.lordName):assets.getLordAIVList(editing.lordType);
                var aics=custom?assets.getLordLordList(-1,editing.lordName):assets.getLordLordList(editing.lordType);
                store.Apply(entry,editing,aivs,aics,Limit);
                MainViewModel.Instance.CustomLordName=editing.builtInLord?"":editing.lordConfig?.name??"";
                RestoreCanonicalLists(ViewInstance,editing);
                ViewInstance.populateList(null,false);
                RefreshEnhancedLists();
                Close();
            }
            internal static bool Protected(AivAicPresetDefinition entry,int limit)=>entry!=null && entry.Aivs.Count>limit;
            internal static bool SaveLimited(AivAicPresetStore store,string key,string name,Slot slot,int limit,AivAicPresetDefinition confirmed)
            {
                if(slot==null || slot.aivs==null || slot.aivs.Count>limit || (limit!=1 && limit!=8) ||
                    key!=AivAicPresetStore.BuildLordKey(slot))return false;
                var entry=store.Find(key,name);
                if(Protected(entry,limit) || !SamePreset(entry,confirmed))return false;
                store.Save(key,name,slot);
                return true;
            }
            void Edit(bool delete)
            {
                string target=delete?selected.Name:name.Trim();
                var store=Read();
                var old=store.Find(key,target);
                if(old==null)
                {
                    if(!delete) SaveLimited(store,key,target,editing,Limit,null);
                    Refresh(target);
                    return;
                }
                if(!delete && Protected(old,Limit))
                {
                    Shared.AiSettingsHelpHover.ShowHelp(dialog,PartyMenu.T("Zu viele Burgen für diesen Modus. Bitte einen neuen Namen verwenden.",
                        "This preset exceeds the castle limit. Please use a new name."));
                    return;
                }
                int token=session;
                string action=delete?"Delete":"Overwrite";
                Close();
                void Finish(bool confirm)
                {
                    if(token!=session || !Allowed() || AivAicPresetStore.BuildLordKey(editing)!=key) return;
                    try
                    {
                        var latest=Read();
                        var found=latest.Find(key,target);
                        if(confirm && found!=null && SamePreset(found,old))
                        {
                            if(delete) latest.Delete(key,target);
                            else SaveLimited(latest,key,target,editing,Limit,old);
                        }
                        Refresh(target);
                        Show(true);
                    }
                    catch(Exception ex){Plugin.Log.LogError(ex);}
                }
                HUD_ConfirmationPopup.ShowConfirmationMessage(T(action+"Title"),()=>Finish(true),()=>Finish(false),
                    T(action+"Message").Replace("{PresetName}",target),MPConf:true);
            }
        }
    }
}
