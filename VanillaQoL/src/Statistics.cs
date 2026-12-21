using CrusaderDE;
using HarmonyLib;
using Noesis;
using System;
using System.Runtime.CompilerServices;

namespace VanillaQoL
{
    internal static class Statistics
    {
        private static readonly ConditionalWeakTable<HUD_MissionOver, Image[,]> badges =
            new ConditionalWeakTable<HUD_MissionOver, Image[,]>();
        private static bool failed;

        internal static void Install()
        {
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
                        images[page,i].Source = source;
                        images[page,i].Visibility = source == null ? Visibility.Collapsed : Visibility.Visible;
                    }
                }
            }
            catch (Exception ex) { failed = true; Plugin.Log.LogError(ex); }
        }

        private static Image[,] Attach(HUD_MissionOver view)
        {
            var cells = new Grid[2,8];
            Find(view, cells);
            foreach (var cell in cells)
                if (cell == null) throw new InvalidOperationException("Scoreboard shield grid changed");
            var result = new Image[2,8];
            for (int page = 0; page < 2; page++)
                for (int i = 0; i < 8; i++)
                {
                    var icon = new Image { Width = 20, Height = 20, Stretch = Stretch.Uniform,
                        IsHitTestVisible = false, Margin = new Thickness(-22,22,0,0),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    cells[page,i].Children.Add(icon);
                    result[page,i] = icon;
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
