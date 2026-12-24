using Noesis;
using CrusaderDE;
using System;
using System.ComponentModel;
using System.Collections.Generic;

namespace VanillaQoL
{
    internal sealed partial class VanillaMapEditorHook
    {
        readonly Dictionary<HUD_LoadSaveRequester,SaveControls> saveControls=new Dictionary<HUD_LoadSaveRequester,SaveControls>();

        void AttachSaveControls(HUD_LoadSaveRequester requester,ListView list)
        {
            if(!(requester.FindName("RadarRequesterGrid") is Grid radar) ||
                !(requester.FindName("HideQuicksaveCheck") is CheckBox hide) ||
                !(hide.Parent is Grid grid) || !(requester.FindName("ButtonAction") is Button action) ||
                !(requester.FindName("ButtonOpenFolder") is Button folder))return;
            var controls=new SaveControls(this,requester,list);
            var remove=(Grid)OriginalUi.Element("Saves","BugfixesAndQoLDeleteSaveHost",grid);
            var name=OriginalUi.Element("Saves","BugfixesAndQoLSaveMapName",radar);
            var button=(Button)remove.Children[0];
            button.MouseEnter+=MainViewModel.Instance.CommonRedButtonEnter;
            remove.DataContext=name.DataContext=controls;
            grid.Children.Insert(grid.Children.IndexOf(hide),remove);
            radar.Children.Add(name);
            saveControls.Add(requester,controls);
            var originalHide=hide.Margin;
            var originalAction=action.Margin;
            var originalFolder=folder.Margin;
            controls.Layout=show=>{
                hide.Margin=show?new Thickness(45,386,67,0):originalHide;
                folder.Margin=show?new Thickness(45,420,0,0):originalFolder;
                action.Margin=show?new Thickness(45,504,0,0):originalAction;
            };
            list.IsVisibleChanged+=(sender,args)=>{if(list.IsVisible){activeRequester=requester;RefreshUiState();}};
        }

        sealed class SaveControls : INotifyPropertyChanged
        {
            readonly VanillaMapEditorHook owner;
            readonly HUD_LoadSaveRequester requester;
            readonly ListView list;
            internal Action<bool> Layout;
            public event PropertyChangedEventHandler PropertyChanged;
            public SaveControls(VanillaMapEditorHook owner,HUD_LoadSaveRequester requester,ListView list)
            {
                this.owner=owner;this.requester=requester;this.list=list;
                DeleteSaveCommand=new UiCommand(()=>{
                    if(Current && list.IsVisible && list.SelectedItem!=null && owner.CanDeleteSelectedSave())
                        owner.DeleteSelectedSave();
                });
            }
            bool Current=>ReferenceEquals(requester,owner.activeRequester) && owner.DialogControlsEnabled &&
                IsLoadSaveRequester(owner.GetActiveRequesterType());
            public UiCommand DeleteSaveCommand {get;}
            public string DeleteSaveText=>OriginalUi.Text("QoL","BugfixesAndQoL.DeleteSave");
            public string DeleteSaveHelpText=>OriginalUi.Text("QoL","BugfixesAndQoL.DeleteSaveHelp");
            public Visibility DeleteSaveVisibility=>Current?Visibility.Visible:Visibility.Collapsed;
            public bool DeleteSaveEnabled=>Current && list.SelectedItem!=null && owner.CanDeleteSelectedSave();
            public string SelectedSaveMapName {get;private set;}="";
            public Visibility SelectedSaveMapNameVisibility=>SelectedSaveMapName.Length==0?Visibility.Collapsed:Visibility.Visible;
            internal void Refresh(string label)
            {
                Layout?.Invoke(Current);
                SelectedSaveMapName=Current?label:"";
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(DeleteSaveVisibility)));
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(DeleteSaveEnabled)));
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(SelectedSaveMapName)));
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(SelectedSaveMapNameVisibility)));
            }
        }
    }
}
