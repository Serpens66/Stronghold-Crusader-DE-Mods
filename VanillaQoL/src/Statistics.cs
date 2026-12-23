using CrusaderDE;
using HarmonyLib;
using Noesis;
using System;
using System.Runtime.CompilerServices;

namespace VanillaQoL
{
    internal static class Statistics
    {
        private static readonly ConditionalWeakTable<HUD_MissionOver, Badge[,]> badges =
            new ConditionalWeakTable<HUD_MissionOver, Badge[,]>();
        private static bool failed;

        private static bool easy;
        private sealed class Badge
        {
            readonly Grid host, simple;
            readonly Image icon;
            readonly Noesis.Path shield;
            readonly TextBlock number;
            internal Badge(Grid cell,int page,int row)
            {
                string key="BugfixesAndQoLTeamBadgePage"+(page+1)+"Row"+(row+1);
                host=(Grid)OriginalUi.Element("Score",key,cell);
                icon=(Image)host.FindName(key+"VanillaIcon");
                simple=(Grid)host.FindName(key+"EasyReadIcon");
                shield=(Noesis.Path)host.FindName(key+"Shield");
                number=(TextBlock)host.FindName(key+"Number");
                cell.Children.Add(host);
            }
            internal void Update(int id,ImageSource source)
            {
                bool valid=id>=1 && id<=4;
                icon.Source=easy || !valid ? null : source;
                icon.Visibility=icon.Source==null ? Visibility.Collapsed : Visibility.Visible;
                simple.Visibility=easy && valid ? Visibility.Visible : Visibility.Collapsed;
                if(easy && valid)
                {
                    var color=id==1 ? Color.FromArgb(255,204,80,80) : id==2 ? Color.FromArgb(255,204,204,80) :
                        id==3 ? Color.FromArgb(255,80,140,204) : Color.FromArgb(255,80,204,80);
                    shield.Fill=new SolidColorBrush(color);
                    number.Text=id.ToString();
                    number.Foreground=id==2 ? new SolidColorBrush(Color.FromArgb(255,20,16,10)) : Brushes.White;
                }
                host.Visibility=easy ? simple.Visibility : icon.Visibility;
            }
        }

        internal static void Install(BepInEx.Configuration.ConfigFile config)
        {
            easy=config.Bind("Display","EasyReadTeamIcons",false,"Use numbered team shields on both score pages.").Value;
            Plugin.Patches.Patch(AccessTools.Method(typeof(HUD_MissionOver), "ShowMPScore"),
                postfix: new HarmonyMethod(typeof(Statistics), nameof(Show)));
        }

        private static void Show(HUD_MissionOver __instance, EngineInterface.MPScoreData __0,
            int ___mp_sortType, bool ___sortReversed, int[] ___ranking, int[][] ___individual_ranking)
        {
            if (failed || !MainViewModel.viewModelLoaded || __0 == null) return;
            try
            {
                var images = badges.GetValue(__instance, Attach);
                int[] rows = new int[8];
                bool valid = TeamRows.TryBuildStatisticsRowPlayerIds(__0.valid, ___ranking,
                    ___individual_ranking, ___mp_sortType, ___sortReversed, rows);
                for (int i = 0; i < rows.Length; i++)
                {
                    int id = valid ? TeamRows.ResolveStatisticsTeamShield(rows[i], __0.team_shield) : 0;
                    var source = id > 0 ? MainViewModel.Instance.getTeamAlliesShield(id, false) : null;
                    for (int page = 0; page < 2; page++)
                    {
                        images[page,i].Update(id,source);
                    }
                }
            }
            catch (Exception ex) { failed = true; Plugin.Log.LogError(ex); }
        }

        private static Badge[,] Attach(HUD_MissionOver view)
        {
            var cells = new Grid[2,8];
            Find(view, cells);
            foreach (var cell in cells)
                if (cell == null) throw new InvalidOperationException("Scoreboard shield grid changed");
            var result = new Badge[2,8];
            for (int page = 0; page < 2; page++)
                for (int i = 0; i < 8; i++)
                {
                    result[page,i] = new Badge(cells[page,i],page,i);
                }
            return result;
        }

        private static void Find(DependencyObject node, Grid[,] cells)
        {
            const string prefix = "MO_MP_PlayersShields";
            if (node is Grid grid && grid.ColumnDefinitions.Count >= 2)
            {
                var width = grid.ColumnDefinitions[1].Width.Value;
                if (width == 470 || width == 510)
                    foreach (var child in grid.Children)
                        if (child is Image image)
                        {
                            string path = BindingOperations.GetBinding(image, Image.SourceProperty)?.Path?.Path;
                            if (path != null && path.StartsWith(prefix, StringComparison.Ordinal) &&
                                int.TryParse(path.Substring(prefix.Length), out int row) && row >= 0 && row < 8)
                                cells[width == 470 ? 0 : 1, row] = grid;
                        }
            }
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) Find(VisualTreeHelper.GetChild(node, i), cells);
        }
    }
}
