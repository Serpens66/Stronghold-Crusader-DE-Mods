using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace VanillaQoL
{
    public sealed class ObserverPanel : MonoBehaviour
    {
        private static bool hiddenDate, hiddenPanel;
        private static float x, y;
        private static int sort;
        private static bool descending, hideDefeated;
        private static int page;
        private static bool toolsVisible, spectatorTools;
        private static MainHUD displayedHud;
        private enum Metric
        {
            Merit, Earned, Trained, Kills, Food, Wood, Stone, Iron,
            Weapons, Pitch, Sent, Received, Losses, Lords, Destroyed, Lost,
            Gold, Army, Popularity, Peak, Fear
        }
        private static Metric[] custom;
        private static readonly string[][] Headings =
        {
            new[] { "Rang", "Gold verdient", "Rekrutiert", "Tötungen", "Merit", "Gold earned", "Trained", "Kills" },
            new[] { "Nahrung", "Holz", "Stein", "Eisen", "Food", "Wood", "Stone", "Iron" },
            new[] { "Waffen", "Pech", "Gesendet", "Erhalten", "Weapons", "Pitch", "Sent", "Received" },
            new[] { "Verluste", "Lords besiegt", "Zerstört", "Bauten verl.", "Losses", "Lords killed", "Destroyed", "Bldgs lost" },
            new[] { "Gold", "Armee", "Beliebtheit", "Max. Volk", "Gold", "Army", "Popularity", "Peak pop." },
            new string[8]
        };
        private static ObserverPanel instance;
        private readonly List<Row> rows = new List<Row>(8);
        private bool expanded;
        private float refresh;
        private GUIStyle label;

        private sealed class Row
        {
            internal string Name;
            internal int Number;
            internal long? Order;
            internal string A,B,C,D;
        }

        private static Metric[] Columns(string value)
        {
            var fields=value.Split(',');
            if(fields.Length!=4) return null;
            var result=new Metric[4];
            for(int i=0;i<4;i++)
            {
                string key=fields[i].Trim();
                if(!Enum.TryParse(key,true,out Metric metric) ||
                    !string.Equals(metric.ToString(),key,StringComparison.OrdinalIgnoreCase) ||
                    !Enum.IsDefined(typeof(Metric),metric) || Array.IndexOf(result,metric,0,i)>=0) return null;
                result[i]=metric;
            }
            return result;
        }

        private static string Title(Metric metric,int offset) => metric==Metric.Fear ?
            (offset==0 ? "Angstfaktor" : "Fear") : Headings[(int)metric/4][offset+(int)metric%4];

        private static Metric Column(int index) => page==5 ? custom[index] : (Metric)(page*4+index);

        internal static void Install(ConfigFile config)
        {
            hiddenDate = config.Bind("Display","DateWithoutHud",false,"Show the game date with hidden HUD.").Value;
            hiddenPanel = config.Bind("Display","OverviewWithoutHud",false,"Keep the spectator table when hiding the HUD.").Value;
            var range = new ConfigDescription("Relative position on screen.", new AcceptableValueRange<float>(0,1));
            x = config.Bind("Display","DateX",1f,range).Value;
            y = config.Bind("Display","DateY",1f,range).Value;
            const string defaults="Gold,Army,Popularity,Fear";
            custom=Columns(config.Bind("Display","OverviewColumns",defaults,
                "Four different columns on page 6: "+string.Join(", ",Enum.GetNames(typeof(Metric)))).Value);
            if(custom==null)
            {
                Plugin.Log.LogWarning("Invalid OverviewColumns. Using "+defaults);
                custom=Columns(defaults);
            }
            for(int i=0;i<4;i++)
            {
                Headings[5][i]=Title(custom[i],0);
                Headings[5][i+4]=Title(custom[i],4);
            }
            sort = config.Bind("Display","OverviewSort",0,new ConfigDescription("0 player, 1 merit, 2 gold earned, 3 trained, 4 kills, 5 to 8 current page columns",
                new AcceptableValueRange<int>(0,8))).Value;
            hideDefeated = config.Bind("Display","HideDefeated",false,"Initially hide defeated lords.").Value;
            page = config.Bind("Display","OverviewPage",0,new ConfigDescription("0 score, 1 resources, 2 production, 3 combat, 4 live, 5 custom",
                new AcceptableValueRange<int>(0,5))).Value;
            descending = config.Bind("Display","OverviewDescending",false,"Reverse sort order.").Value;
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "Update"),
                postfix: new HarmonyMethod(typeof(ObserverPanel), nameof(Sample)));
        }

        internal static bool Ready(MainViewModel vm) => vm != null && vm.Show_InGame &&
            !vm.Show_BlackOut && !vm.Show_HUD_Briefing && !vm.Show_HUD_MissionOver &&
            !vm.Show_HUD_IngameMenu && !vm.Show_HUD_Options && !vm.Show_HUD_Help &&
            !vm.Show_HUD_FreebuildMenu && !vm.Show_HUD_WorkshopUploader &&
            !vm.Show_HUD_Confirmation && !vm.Show_HUD_LoadSaveRequester && !vm.Show_HUD_LoadSaveRequesterMP &&
            !vm.Show_HUD_OptionsMP && !vm.IsMapEditorMode;

        private static bool Viewer() => GameData.Instance?.lastGameState != null &&
            GameData.Instance.lastGameState.spectatorMode != 0 && EditorDirector.instance != null &&
            EditorDirector.instance.ActivePlayerID <= 0;

        internal static void Toggle()
        {
            if (instance == null || !Viewer() || !Ready(MainViewModel.Instance)) return;
            instance.expanded = !instance.expanded;
            instance.refresh = 0;
        }

        private static void Sample(Director __instance)
        {
            if (!__instance.SimRunning || !MainViewModel.viewModelLoaded)
            {
                if(toolsVisible){ toolsVisible=false; LocalHud.HideButtons(); }
                if (instance != null && (instance.enabled || instance.expanded)) { instance.expanded = false; instance.rows.Clear(); instance.enabled = false; }
                return;
            }
            var vm = MainViewModel.Instance;
            bool viewer = Viewer();
            bool show=vm!=null && vm.Show_InGameUI && Ready(vm);
            if (show!=toolsVisible || (show && (spectatorTools!=viewer || !ReferenceEquals(displayedHud,vm.HUDRoot))))
            {
                toolsVisible=show;
                spectatorTools=viewer;
                displayedHud=vm?.HUDRoot;
                try { if(show) LocalHud.Tools(vm,viewer); else LocalHud.HideButtons(); }
                catch(Exception e){ Plugin.Log.LogError(e); }
            }
            bool visible = (viewer || (hiddenDate && vm != null && !vm.Show_InGameUI)) && Ready(vm);
            if (!visible)
            {
                if (instance != null && (instance.enabled || (!viewer && instance.expanded))) { instance.enabled = false; if (!viewer) { instance.expanded = false; instance.rows.Clear(); } }
                return;
            }
            if (instance == null) instance = __instance.gameObject.AddComponent<ObserverPanel>();
            if (!viewer) { instance.expanded = false; instance.rows.Clear(); }
            else if (!FatControler.instance.NoesisHasKeyboard && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                if (Input.GetKeyDown(KeyCode.L)) Toggle();
                if (instance.expanded && Input.GetKeyDown(KeyCode.K)) { bool back=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
                    page=(page+(back ? Headings.Length-1 : 1))%Headings.Length; instance.refresh=0; }
                if (instance.expanded && Input.GetKeyDown(KeyCode.J)) { hideDefeated=!hideDefeated; instance.refresh=0; }
            }
            instance.enabled = instance.expanded || (hiddenDate && !vm.Show_InGameUI);
            if (!instance.expanded || (!vm.Show_InGameUI && !hiddenPanel) || Time.unscaledTime < instance.refresh) return;
            instance.refresh = Time.unscaledTime + 1;
            try { instance.ReadScores(); }
            catch (Exception ex) { instance.expanded = false; instance.rows.Clear(); Plugin.Log.LogError(ex); }
        }

        private readonly int[] popularity=new int[9];
        private readonly int?[] fear=new int?[9];
        private readonly long?[] values=new long?[21];

        private static long Losses(int[] matrix,int player)
        {
            // Vanilla includes row zero (environment) only for losses.
            long total=0;
            for(int killer=0;killer<=8;killer++)
                if(killer!=player) total+=matrix[killer*9+player];
            return total;
        }

        private string Cell(int index) => values[(int)Column(index)]?.ToString() ?? "–";

        private void ReadScores()
        {
            rows.Clear();
            if(!Viewer()) return;
            bool snapshot=page>=4 && WorldView.Begin();
            if(snapshot)
            {
                try
                {
                    for(int i=1;i<=8;i++)
                    {
                        popularity[i]=WorldView.PopularityLocked(i);
                        fear[i]=WorldView.FearLocked(i);
                    }
                }
                finally { WorldView.End(); }
            }
            var data = EngineInterface.GetMPScoreData();
            var merit = EngineInterface.GetMeritData();
            for (int i = 1; i <= 8; i++)
            {
                if (data.valid[i] <= 0) continue;
                bool defeated = data.time_lord_killed[i]>0 || merit[i,1]<0;
                if (hideDefeated && defeated) continue;
                long kills=0;
                for(int j=1;j<=8;j++) if(i!=j) kills+=data.who_killed_who[i*9+j];
                values[(int)Metric.Merit]=merit[i,1];
                values[(int)Metric.Earned]=data.gold_acquired[i];
                values[(int)Metric.Trained]=data.troops_produced[i];
                values[(int)Metric.Kills]=kills;
                values[(int)Metric.Food]=data.food_produced[i];
                values[(int)Metric.Wood]=data.wood_produced[i];
                values[(int)Metric.Stone]=data.stone_produced[i];
                values[(int)Metric.Iron]=data.iron_produced[i];
                values[(int)Metric.Weapons]=data.weapons_produced[i];
                values[(int)Metric.Pitch]=data.pitch_produced[i];
                values[(int)Metric.Sent]=data.goods_sent[i];
                values[(int)Metric.Received]=data.goods_received[i];
                values[(int)Metric.Losses]=Losses(data.who_killed_who,i);
                values[(int)Metric.Lords]=data.lords_killed[i];
                values[(int)Metric.Destroyed]=data.enemy_buildings_destroyed[i];
                values[(int)Metric.Lost]=data.buildings_lost[i];
                values[(int)Metric.Gold]=merit[i,0]>0 ? (long?)merit[i,2] : null;
                values[(int)Metric.Army]=merit[i,0]>0 ? (long?)merit[i,3] : null;
                values[(int)Metric.Popularity]=snapshot && !defeated && popularity[i]>=0 ? (long?)popularity[i] : null;
                values[(int)Metric.Peak]=data.max_population[i];
                values[(int)Metric.Fear]=snapshot && !defeated ? fear[i] : null;
                rows.Add(new Row {
                    Name=i+(defeated ? " × " : "  ")+data.playerName[i], Number=i,
                    A=Cell(0), B=Cell(1), C=Cell(2), D=Cell(3),
                    Order=sort==0 ? i : values[sort<=4 ? sort-1 : (int)Column(sort-5)]
                });
            }
            rows.Sort((a,b) => {
                if(a.Order.HasValue!=b.Order.HasValue) return a.Order.HasValue ? -1 : 1;
                int cmp=Nullable.Compare(a.Order,b.Order);
                return cmp == 0 ? a.Number.CompareTo(b.Number) : descending ? -cmp : cmp;
            });
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !MainViewModel.viewModelLoaded ||
                Director.instance == null || !Director.instance.SimRunning) return;
            var vm = MainViewModel.Instance;
            if (!Ready(vm)) return;
            if (label == null) label = new GUIStyle(GUI.skin.label) { richText = false, clipping = TextClipping.Clip };
            if (hiddenDate && !vm.Show_InGameUI && vm.OST_Date_Vis && MainControls.instance != null && !MainControls.instance.IsUIVisible)
                GUI.Box(new Rect((Screen.width-190)*x,(Screen.height-30)*y,190,30),vm.OST_Date_Text);
            if (!expanded || !Viewer() || (!vm.Show_InGameUI && !hiddenPanel)) return;
            GUI.Box(new Rect(12,56,606,62+rows.Count*23), "");
            bool de = FatControler.locale == "dede";
            var h=Headings[page];
            int a=de ? 0 : 4;
            Line(63,de ? "Spieler" : "Player",h[a],h[a+1],h[a+2],h[a+3]);
            int top = 86;
            foreach (var r in rows)
            {
                Line(top, r.Name, r.A, r.B, r.C, r.D);
                top += 23;
            }
            GUI.Label(new Rect(22,top,570,22), de ? "Alt+K   Seite wechseln      Alt+J   Ausgeschiedene ein/aus" :
                "Alt+K   Next page      Alt+J   Toggle defeated lords",label);
        }

        private void Line(int top, string player, string score, string gold, string trained, string kills)
        {
            GUI.Label(new Rect(22,top,185,22), player, label);
            GUI.Label(new Rect(210,top,100,22), score, label);
            GUI.Label(new Rect(310,top,110,22), gold, label);
            GUI.Label(new Rect(420,top,96,22), trained, label);
            GUI.Label(new Rect(516,top,94,22), kills, label);
        }
    }
}
