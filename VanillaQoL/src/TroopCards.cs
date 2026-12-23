using Noesis;
using System;
using System.Collections.Generic;
using System.Reflection;
using BugfixesAndQoL;
using CrusaderDE;
using HarmonyLib;

namespace VanillaQoL
{
    internal static partial class TroopCards
    {
        static readonly ForeignTroopHudView view=new ForeignTroopHudView{CenterOnGroup=Center};
        static readonly ForeignTroopPlayerColors colors=new ForeignTroopPlayerColors();
        static readonly List<ForeignTroopEntry> groups=new List<ForeignTroopEntry>(),pool=new List<ForeignTroopEntry>();
        static readonly SelectedUnitHealthSummary[] own=new SelectedUnitHealthSummary[89];
        static readonly SelectedUnitHealthViewModel health=new SelectedUnitHealthViewModel();
        static readonly int[] visible=new int[8];
        static readonly FieldInfo counts=AccessTools.Field(typeof(HUD_Troops),"SelectedChimpArray"),
            page=AccessTools.Field(typeof(HUD_Troops),"currentPage"),number=AccessTools.Field(typeof(HUD_Troops),"NoSelectedChimpTypes");
        static HUD_Troops attached;
        static MainViewModel owned;
        static bool selected;
        static TextureSource atlas;
        static readonly ForeignTroopEntry[,] byOwner=new ForeignTroopEntry[9,own.Length];
        internal static void Clear()
        {
            foreach(var entry in groups)byOwner[entry.Owner,entry.Type]=null;
            groups.Clear();Array.Clear(own,0,own.Length);selected=hasLord=false;
        }
        internal static void Own(int type,int hp,int max,GM material)
        {
            if((uint)type>=own.Length)return;
            if(type==Lord){hasLord=true;lordMaterial=material;}
            own[type].Add(hp,max);selected=true;
        }
        internal static void Add(int type,int owner,int hp,int max,GM material)
        {
            if(type<=0 || type>=own.Length || (uint)owner>=9)return;
            var item=byOwner[owner,type];
            if(item!=null)
            {item.Count++;item.CurrentHealth+=(ulong)hp;item.MaxHealth+=(ulong)max;return;}
            if(groups.Count==pool.Count)pool.Add(new ForeignTroopEntry());
            var entry=pool[groups.Count];
            entry.Type=type;entry.Owner=owner;entry.Count=1;entry.Material=material;
            entry.CurrentHealth=(ulong)hp;entry.MaxHealth=(ulong)max;
            byOwner[owner,type]=entry;
            groups.Add(entry);
        }
        static void Center(int owner,int type)
        {
            if(owned==null || !owned.Show_HUD_Troops || GameMap.instance==null || CameraControls2D.instance==null)return;
            var sprites=Presentation.Sprites(GameMap.instance);
            if(sprites==null || !WorldView.Begin())return;
            Chimp target=null;
            try{
                foreach(var pair in sprites)
                    if(pair.Value!=null && pair.Value.gameObjectType==type && WorldView.UnitLocked(pair.Key,type,out var u)
                        && u.Hover && u.Owner==owner){target=pair.Value;break;}
            }finally{WorldView.End();}
            if(target!=null)CameraControls2D.instance.setNewPosition(target.position);
        }
        static void Attach(IngameUIScreens screen)
        {
            if(screen.FindName("ForeignTroopHudPanel")!=null)return;
            EnsureAtlas();
            AttachPanel(screen);
        }
        static void EnsureAtlas()
        {
            var resources=GUI.GetApplicationResources();
            if(!resources.Contains("BugfixesAndQoL-LordSource"))
            {
                if(atlas==null)
                using(var stream=typeof(Plugin).Assembly.GetManifestResourceStream("Original.Lords.png"))
                using(var reader=new System.IO.BinaryReader(stream))
                {
                    var texture=new UnityEngine.Texture2D(2,2,UnityEngine.TextureFormat.RGBA32,false);
                    texture.hideFlags=UnityEngine.HideFlags.HideAndDontSave;
                    if(!UnityEngine.ImageConversion.LoadImage(texture,reader.ReadBytes((int)stream.Length),true))
                    {UnityEngine.Object.Destroy(texture);throw new InvalidOperationException("Lord atlas");}
                    atlas=new TextureSource(texture);
                }
                resources.Add("BugfixesAndQoL-LordSource",atlas);
            }
        }
        static void AttachPanel(IngameUIScreens screen)
        {
            var parent=(Grid)screen.FindName("MainHUD");
            var panel=OriginalUi.Element("Troops","ForeignTroopHudPanel",parent);
            parent.Children.Add(panel);
            foreach(string prefix in new[]{"Previous","Next","Slot","Image","Type","Owner","Count","CurrentHealth","MaxHealth"})
            {
                bool single=prefix=="Previous" || prefix=="Next";
                for(int i=1;i<=(single?1:8);i++){
                    string id="ForeignTroop"+prefix+(single?"":i.ToString());
                    if(screen.FindName(id)==null)screen.RegisterName(id,panel.FindName(id));
                }
            }
            if(screen.FindName(panel.Name)==null)screen.RegisterName(panel.Name,panel);
        }
        internal static void Hide()
        {
            HidePortrait();lastCounts=null;
            view.Hide();health.Hide();
            if(owned!=null && MainViewModel.viewModelLoaded && owned==MainViewModel.Instance &&
                GameData.Instance?.lastGameState?.numSelectedChimps==0 && owned.Show_HUD_Troops)owned.Show_HUD_Troops=false;
            owned=null;
        }
        internal static void Display()
        {
            var main=MainViewModel.Instance;
            var troop=main.HUDTroopPanel;
            if(selected && troop!=null)
            {
                if(view.IsVisible)Hide();
                if(attached!=troop)
                {
                    var host=OriginalUi.Element("Health","BugfixesAndQoLSelectedUnitHealthHost",troop);
                    host.DataContext=health;
                    var rollover=(TextBlock)troop.FindName("TroopsPanelRollover");
                    var parent=(Panel)rollover.Parent;
                    parent.Children.Insert(parent.Children.IndexOf(rollover)+1,host);
                    attached=troop;
                }
                var totals=(int[])counts.GetValue(troop);
                if(totals==null || totals.Length<=Lord){Hide();return;}
                ShowLord(main,troop,totals);
                int excluded=lastCounts==null && (int)number.GetValue(troop)!=SelectedUnitHealthPageLayout.CountVisibleTypes(totals)?(int)eChimps.CHIMP_TYPE_LORD:-1;
                SelectedUnitHealthPageLayout.FillVisibleTypes(totals,(int)page.GetValue(troop),visible,excluded);
                health.Show(own,visible);
                return;
            }
            if(groups.Count==0 || main.Show_HUD_Troops && owned!=main || main.IngameUI==null){Hide();return;}
            HidePortrait();lastCounts=null;
            health.Hide();
            Attach(main.IngameUI);
            colors.Reset();
            foreach(var item in groups){
                var color=colors.Get(item.Owner);item.ColorId=color.PortraitColorId;item.OwnerColorArgb=color.LabelArgb;
            }
            groups.Sort((a,b)=>a.Owner==b.Owner?a.Type.CompareTo(b.Type):a.Owner.CompareTo(b.Owner));
            if(!view.ActivateVanilla(main,out string error) || !view.Show(main,groups,true,out error))
            {Hide();throw new InvalidOperationException(error);}
            if(!main.Show_HUD_Troops){owned=main;main.Show_HUD_Troops=true;}
        }
    }
}
