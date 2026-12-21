using BepInEx.Configuration;
using CrusaderDE;
using Noesis;
using System;
using System.Collections.Generic;
using System.Linq;

namespace VanillaQoL
{
    internal static partial class LordChoices
    {
        private static ConfigEntry<string> profileSetting;
        private static StackPanel browser;
        private static int category,offset;
        private static bool reverse;

        private static void ShowProfiles()
        {
            var view=FRONT_Multiplayer_AISettings.Instance;
            if(!(view?.Content is Grid root)) return;
            if(browser!=null && browser.Parent is Grid old) old.Children.Remove(browser);
            browser=new StackPanel {Width=240,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,40,6,0),
                Background=new SolidColorBrush(Color.FromArgb(245,39,26,17))};
            Grid.SetColumnSpan(browser,Math.Max(1,root.ColumnDefinitions.Count));
            Grid.SetRowSpan(browser,Math.Max(1,root.RowDefinitions.Count));
            root.Children.Add(browser);
            category=offset=0;
            Draw();
        }

        // Vanilla uses fixed indices for historic and community castles.
        // Sort an independent index only and keep the original selection handlers intact.
        private static void Draw()
        {
            browser.Children.Clear();
            string current=profileSetting.Value.Trim();
            ListTools.Action(browser,PartyMenu.T("Profil ","Profile ")+(current.Length==0?"Standard":current)+"  ≡",()=>{
                category=category==0?1:0; offset=0; Draw();
            });
            if(category==0 || editing==null) return;
            string[] headings={ "",PartyMenu.T("Profile","Profiles"),"Lords",PartyMenu.T("Burgen","Castles"),"KI / AI" };
            ListTools.Action(browser,headings[category]+"   ›",()=>{ category=category%4+1; offset=0; Draw(); });
            var rows=new List<string>();
            if(category==1)
            {
                rows.AddRange(new[]{"","1","2","3",current});
                foreach(var key in saved.Keys)
                    if(key.StartsWith("Profile/",StringComparison.Ordinal) && key.IndexOf('/',8)>8)
                        rows.Add(Uri.UnescapeDataString(key.Split('/')[1]));
                rows=rows.Distinct().ToList();
            }
            else if(category==2)
            {
                for(int i=0;i<29;i++) if(Owned(i)) rows.Add(Translate.Instance.GetLordName(i));
                if(!string.IsNullOrEmpty(editing.lordName)) rows.Add(editing.lordName);
            }
            else
            {
                var files=CustomisationFileManager.Instance;
                bool custom=!string.IsNullOrEmpty(editing.lordName);
                if(category==3)
                {
                    var all=custom?files.getLordAIVList(-1,editing.lordName):files.getLordAIVList(editing.lordType);
                    if(all!=null) foreach(var item in all) if(item!=null) rows.Add(item.AIVName+"  "+Id(item).Substring(0,1)+item.checksum.ToString("X16").Substring(12));
                }
                else
                {
                    var all=custom?files.getLordLordList(-1,editing.lordName):files.getLordLordList(editing.lordType);
                    if(all!=null) foreach(var item in all) if(item!=null) rows.Add(item.name+"  "+Id(item).Substring(0,1)+item.checksum.ToString("X16").Substring(12));
                }
            }
            rows.Sort(StringComparer.CurrentCultureIgnoreCase);
            if(reverse) rows.Reverse();
            ListTools.Action(browser,reverse?"Z → A":"A → Z",()=>{reverse=!reverse; Draw();});
            if(offset>=rows.Count) offset=0;
            foreach(string item in rows.Skip(offset).Take(8))
            {
                if(category==1)
                    ListTools.Action(browser,(current==item?"✓ ":"")+(item==""?"Standard":item),()=>{
                        profileSetting.Value=item;
                        profile=item==""?"":"Profile/"+Uri.EscapeDataString(item)+"/";
                        category=0; Draw();
                    });
                else browser.Children.Add(new TextBlock{Text=item,TextWrapping=TextWrapping.Wrap,FontSize=14,Foreground=new SolidColorBrush(Colors.White),Margin=new Thickness(4)});
            }
            if(rows.Count>8) ListTools.Action(browser,(offset+1)+" / "+rows.Count+"  ›",()=>{offset+=8;Draw();});
        }
    }
}
