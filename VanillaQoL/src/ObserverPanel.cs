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
        private static bool descending;
        private static ObserverPanel instance;
        private readonly List<Row> rows = new List<Row>(8);
        private bool expanded;
        private float refresh;
        private GUIStyle label;

        private sealed class Row
        {
            internal string Name;
            internal int Number, Score, Earned, Trained;
            internal long Kills;
            internal long Value(int column)
            {
                switch (column)
                {
                    case 1: return Score;
                    case 2: return Earned;
                    case 3: return Trained;
                    case 4: return Kills;
                    default: return Number;
                }
            }
        }

        internal static void Install(ConfigFile config)
        {
            hiddenDate = config.Bind("Display","DateWithoutHud",false,"Show the game date with hidden HUD.").Value;
            hiddenPanel = config.Bind("Display","OverviewWithoutHud",false,"Keep the spectator table when hiding the HUD.").Value;
            var range = new ConfigDescription("Relative position on screen.", new AcceptableValueRange<float>(0,1));
            x = config.Bind("Display","DateX",1f,range).Value;
            y = config.Bind("Display","DateY",1f,range).Value;
            sort = config.Bind("Display","OverviewSort",0,new ConfigDescription("0 player, 1 merit, 2 gold earned, 3 trained, 4 kills",
                new AcceptableValueRange<int>(0,4))).Value;
            descending = config.Bind("Display","OverviewDescending",false,"Reverse sort order.").Value;
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "Update"),
                postfix: new HarmonyMethod(typeof(ObserverPanel), nameof(Sample)));
        }

        private static bool Ready(MainViewModel vm) => vm != null && vm.Show_InGame &&
            !vm.Show_BlackOut && !vm.Show_HUD_Briefing && !vm.Show_HUD_MissionOver &&
            !vm.Show_HUD_IngameMenu && !vm.Show_HUD_Options && !vm.Show_HUD_Help &&
            !vm.Show_HUD_FreebuildMenu && !vm.Show_HUD_WorkshopUploader &&
            !vm.Show_HUD_Confirmation && !vm.Show_HUD_LoadSaveRequester && !vm.IsMapEditorMode;

        private static bool Viewer() => GameData.Instance?.lastGameState != null &&
            GameData.Instance.lastGameState.spectatorMode != 0 && EditorDirector.instance != null &&
            EditorDirector.instance.ActivePlayerID <= 0;

        private static void Sample(Director __instance)
        {
            if (!__instance.SimRunning || !MainViewModel.viewModelLoaded)
            {
                if (instance != null && (instance.enabled || instance.expanded)) { instance.expanded = false; instance.rows.Clear(); instance.enabled = false; }
                return;
            }
            var vm = MainViewModel.Instance;
            bool viewer = Viewer();
            bool visible = (viewer || (hiddenDate && vm != null && !vm.Show_InGameUI)) && Ready(vm);
            if (!visible)
            {
                if (instance != null && (instance.enabled || (!viewer && instance.expanded))) { instance.enabled = false; if (!viewer) { instance.expanded = false; instance.rows.Clear(); } }
                return;
            }
            if (instance == null) instance = __instance.gameObject.AddComponent<ObserverPanel>();
            if (!viewer) { instance.expanded = false; instance.rows.Clear(); }
            else if (Input.GetKeyDown(KeyCode.L) && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                instance.expanded = !instance.expanded;
                instance.refresh = 0;
            }
            instance.enabled = instance.expanded || (hiddenDate && !vm.Show_InGameUI);
            if (!instance.expanded || (!vm.Show_InGameUI && !hiddenPanel) || Time.unscaledTime < instance.refresh) return;
            instance.refresh = Time.unscaledTime + 1;
            try { instance.ReadScores(); }
            catch (Exception ex) { instance.expanded = false; instance.rows.Clear(); Plugin.Log.LogError(ex); }
        }

        private void ReadScores()
        {
            rows.Clear();
            var data = EngineInterface.GetMPScoreData();
            var merit = EngineInterface.GetMeritData();
            for (int i = 1; i <= 8; i++)
            {
                if (data.valid[i] <= 0) continue;
                long kills = 0;
                for (int j = 1; j <= 8; j++) if (i != j) kills += data.who_killed_who[i*9+j];
                rows.Add(new Row { Name = i + "  " + data.playerName[i], Number = i, Kills = kills,
                    Score = merit[i,1], Earned = data.gold_acquired[i], Trained = data.troops_produced[i] });
            }
            rows.Sort((a,b) => {
                int cmp = a.Value(sort).CompareTo(b.Value(sort));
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
            GUI.Box(new Rect(12,56,606,38+rows.Count*23), "");
            bool de = FatControler.locale == "dede";
            Line(63, de ? "Spieler" : "Player", de ? "Rangpunkte" : "Merit", de ? "Gold verdient" : "Gold earned",
                de ? "Rekrutiert" : "Trained", de ? "Tötungen" : "Kills");
            int top = 86;
            foreach (var r in rows)
            {
                Line(top, r.Name, r.Score.ToString(), r.Earned.ToString(), r.Trained.ToString(), r.Kills.ToString());
                top += 23;
            }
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
