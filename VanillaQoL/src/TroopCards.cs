using Noesis;
using System;
using System.Collections.Generic;
using eChimps=Enums.eChimps;

namespace VanillaQoL
{
    internal static class TroopCards
    {
        private struct Entry
        {
            internal int Type,Owner,Count;
            internal long Hp,Max;
        }
        private sealed class Card
        {
            internal Grid Root;
            internal Image Icon;
            internal TextBlock Label;
            internal Entry Last;
        }

        private static readonly List<Entry> groups=new List<Entry>();
        private static readonly List<Card> cards=new List<Card>();
        private static Grid parent;
        private static int shown,page;
        private static Button pager;
        private static string caption;
        internal static void Clear() => groups.Clear();
        internal static void Add(int type,int owner,int hp,int max)
        {
            for(int i=0;i<groups.Count;i++)
            {
                var old=groups[i];
                if(old.Type!=type || old.Owner!=owner) continue;
                old.Count++;
                old.Hp+=hp;
                old.Max+=max;
                groups[i]=old;
                return;
            }
            groups.Add(new Entry{Type=type,Owner=owner,Count=1,Hp=hp,Max=max});
        }

        internal static void Hide()
        {
            page=0;
            if(pager!=null) pager.Visibility=Visibility.Collapsed;
            while(shown>0) cards[--shown].Root.Visibility=Visibility.Collapsed;
        }

        private static Card Create()
        {
            var root=new Grid { Width=144,Height=44,IsHitTestVisible=false,
                VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Center,
                Background=new SolidColorBrush(Color.FromArgb(195,28,21,15)) };
            var icon=new Image { Width=32,Height=40,Stretch=Stretch.Uniform,
                HorizontalAlignment=HorizontalAlignment.Left };
            var label=new TextBlock { FontSize=13,Foreground=new SolidColorBrush(Colors.White),
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(36,0,0,0) };
            root.Children.Add(icon);
            root.Children.Add(label);
            parent.Children.Add(root);
            return new Card{Root=root,Icon=icon,Label=label};
        }

        internal static ImageSource Portrait(int type)
        {
            var resources=GUI.GetApplicationResources();
            int code=(uint)type<PortraitCodes.Length ? PortraitCodes[type] : 0;
            string key=type==(int)eChimps.CHIMP_TYPE_LORD ? "shield_crown" :
                code!=0 ? "UI-Buttons K"+code.ToString("000") : null;
            return key!=null && resources!=null && resources.Contains(key) ? resources[key] as ImageSource : null;
        }

        internal static void Display()
        {
            if(groups.Count==0) { Hide(); return; }
            var overlay=LocalHud.Layer(CrusaderDE.MainViewModel.Instance.HUDRoot);
            if(overlay==null) { Hide(); return; }
            if(!ReferenceEquals(parent,overlay)) { Hide(); cards.Clear(); parent=overlay; pager=null; caption=null; }
            int columns=Math.Max(1,Math.Min(6,(int)(parent.ActualWidth-180)/148));
            int capacity=columns*Math.Max(1,(int)(parent.ActualHeight*.32)/46);
            int pages=(groups.Count+capacity-1)/capacity;
            if(page>=pages) page=0;
            if(pages>1)
            {
                if(pager==null)
                {
                    pager=new Button { VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right,
                        Margin=new Thickness(0,100,8,0),Width=76,Height=32 };
                    pager.Click+=(s,e)=>{ e.Handled=true; if(!PartyMenu.Blocks) { page++; Display(); } };
                    parent.Children.Add(pager);
                }
                string label=(page+1)+"/"+pages+"  ›";
                if(label!=caption) pager.Content=caption=label;
                pager.Visibility=Visibility.Visible;
            }
            else if(pager!=null) pager.Visibility=Visibility.Collapsed;
            int total=Math.Min(groups.Count-page*capacity,capacity);
            while(shown>total) cards[--shown].Root.Visibility=Visibility.Collapsed;
            for(int i=0;i<total;i++)
            {
                if(i==cards.Count) cards.Add(Create());
                var card=cards[i];
                var row=groups[page*capacity+i];
                var old=card.Last;
                if(old.Type!=row.Type) card.Icon.Source=Portrait(row.Type);
                if(old.Type!=row.Type || old.Count!=row.Count || old.Hp!=row.Hp || old.Max!=row.Max || old.Owner!=row.Owner)
                {
                    string name=row.Type==(int)eChimps.CHIMP_TYPE_LORD ? "Lord" : card.Icon.Source==null ? "#"+row.Type : "";
                    card.Label.Text="P"+row.Owner+"   "+row.Count+"× "+name+"\n"+row.Hp+" / "+row.Max;
                    card.Last=row;
                }
                int rowCount=Math.Min(columns,total-(i/columns)*columns);
                card.Root.Margin=new Thickness((2*(i%columns)-rowCount+1)*148,Blueprint.ShowingCaption ? 100+i/columns*46 : 70+i/columns*46,0,0);
                if(i>=shown) card.Root.Visibility=Visibility.Visible;
            }
            shown=total;
        }
        private static readonly int[] PortraitCodes=CreatePortraitCodes();
        private static int[] CreatePortraitCodes()
        {
            int[] codes = new int[89];
            int[] pairs = {
                22,23, 24,1, 26,3, 23,5, 25,25, 27,7, 28,27, 30,9, 29,29, 5,31,
                39,13, 40,15, 59,17, 58,19, 60,33, 41,21, 61,35, 70,37, 71,39, 72,41,
                73,43, 74,45, 75,47, 76,49, 77,51, 78,53, 79,55, 80,57, 81,59, 82,61,
                83,63, 84,65, 85,67
            };
            for (int i = 0; i < pairs.Length; i += 2) codes[pairs[i]] = pairs[i + 1];
            codes[(int)eChimps.CHIMP_TYPE_MONK] = 11;
            return codes;
        }
    }
}
