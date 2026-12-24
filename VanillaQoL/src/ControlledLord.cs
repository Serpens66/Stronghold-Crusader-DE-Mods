using Noesis;
using System;
using APIShared;
using BugfixesAndQoL;
using CrusaderDE;
using HarmonyLib;

namespace VanillaQoL
{
    // Same ordering and transforms as UnitHudPresentationService.RenderTroopCategories.
    // The local category consumes no simulation actions and never changes the selection.
    internal static partial class TroopCards
    {
        const int Lord=(int)eChimps.CHIMP_TYPE_LORD;
        static readonly System.Reflection.FieldInfo transforms=AccessTools.Field(typeof(HUD_Troops),"SelTroopPositions"),
            pages=AccessTools.Field(typeof(HUD_Troops),"pages");
        static HUD_Troops categoryOwner;
        static Grid categoryHost,activePortrait;
        static int requestedPage=-1;
        static GM lordMaterial;
        static bool hasLord;
        static int[] lastCounts, countBuffer;
        static bool CountsMatch(int[] totals)
        {
            if(lastCounts==null || lastCounts.Length!=totals.Length)return false;
            for(int i=0;i<totals.Length;i++)if(lastCounts[i]!=totals[i])return false;
            return true;
        }
        static int lastPage=-1;
        static ImageSource portrait;
        internal static void BeforePage(HUD_Troops panel)
        {
            requestedPage=(int)page.GetValue(panel);
            lastCounts=null;
            HidePortrait();
        }
        static void HidePortrait()
        {
            if(activePortrait!=null)activePortrait.Visibility=Visibility.Collapsed;
            activePortrait=null;
        }
        static void BindCategory(HUD_Troops panel)
        {
            if(categoryOwner==panel)return;
            var parent=(Grid)panel.FindName("TroopSelectionControls");
            var host=(Grid)OriginalUi.Element("Categories","APISharedUnitHudCategoryHost",parent);
            for(int i=1;i<=8;i++)
            {
                var button=(Button)host.FindName("APISharedUnitHudSlot"+i);
                button.CommandParameter=nameof(eChimps.CHIMP_TYPE_LORD);
                button.Tag="BugfixesAndQoL_Serp:controlled-lord";
                button.ToolTip="Lord";
                button.PreviewMouseDown+=Presentation.Jump;
            }
            parent.Children.Add(host);
            categoryHost=host;
            categoryOwner=panel;
            lastCounts=null;
        }
        static void ShowLord(MainViewModel main,HUD_Troops panel,int[] totals)
        {
            if(!hasLord || totals==null || totals.Length<=Lord || totals[Lord]!=1 || !main.Show_HUD_Troops)
            {
                HidePortrait();
                requestedPage=-1;
                lastCounts=null;
                return;
            }
            EnsureAtlas();
            BindCategory(panel);
            colors.Reset();
            LordSkins.TryGetFromMaterial(lordMaterial,out var skin);
            var icon=LordPortraits.Get(skin,colors.Get(GameData.Instance.playerID).PortraitColorId);
            if(icon==null){HidePortrait();lastCounts=null;return;}
            int types=SelectedUnitHealthPageLayout.CountVisibleTypes(totals);
            int length=Math.Max(1,(types+7)/8);
            int current=Math.Max(0,Math.Min(requestedPage<0?(int)page.GetValue(panel):requestedPage,length-1));
            requestedPage=-1;
            if(CountsMatch(totals) && current==lastPage && icon==portrait)return;
            var positions=(TranslateTransform[])transforms.GetValue(panel);
            if(positions==null || positions.Length<8)return;
            SelectedUnitHealthPageLayout.FillVisibleTypes(totals,current,visible);
            HidePortrait();
            panel.HideAllSelectedTroops();
            panel.HideAllSelectedTroopsNumbers();
            pages.SetValue(panel,length);
            page.SetValue(panel,current);
            PropEx.SetButtonVisibility((Button)panel.FindName("ButtonTroopPanelPage1"),current+1<length?Visibility.Visible:Visibility.Hidden);
            PropEx.SetButtonVisibility((Button)panel.FindName("ButtonTroopPanelPage2"),current>0?Visibility.Visible:Visibility.Hidden);
            for(int i=0;i<8;i++)
            {
                int type=visible[i];
                if(type<0)break;
                if(type!=Lord)
                {
                    positions[i].Y=panel.SetSelectedTroopVisible(type);
                    panel.SetSelectedTroopPosition(type,i);
                    panel.ShowSelectedTroopsNumber(i,totals[type]);
                    continue;
                }
                var slot=(Grid)categoryHost.FindName("APISharedUnitHudSlotHost"+(i+1));
                var button=(Button)categoryHost.FindName("APISharedUnitHudSlot"+(i+1));
                positions[i].Y=0;
                slot.RenderTransform=positions[i];
                PropEx.SetSprite1(button,icon); PropEx.SetSprite2(button,icon);
                PropEx.SetSprite3(button,icon); PropEx.SetSprite4(button,icon);
                // Original count style hides the single Lord's "1".
                slot.Visibility=Visibility.Visible;
                activePortrait=slot;
            }
            if(countBuffer==null || countBuffer.Length!=totals.Length)countBuffer=new int[totals.Length];
            Array.Copy(totals,countBuffer,totals.Length);
            lastCounts=countBuffer;
            lastPage=current;
            portrait=icon;
        }
    }
}
