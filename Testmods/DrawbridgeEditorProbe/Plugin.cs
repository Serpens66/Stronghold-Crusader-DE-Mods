using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using APIShared;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace DrawbridgeEditorProbe
{
    [BepInPlugin(Guid, "Drawbridge Editor Probe", "0.1.0")]
    [BepInDependency("APIShared_Serp")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "DrawbridgeEditorProbe_Serp";

        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request)) return;

            string[] lines = File.ReadAllLines(request);
            if (lines.Length < 2 || (lines[1] != "editor-moat" && lines[1] != "editor-map") ||
                !System.Guid.TryParseExact(lines[0], "N", out var id)) return;

            string input = Environment.GetEnvironmentVariable("SHCDE_DRAWBRIDGE_EDITOR_SOURCE");
            string output = Environment.GetEnvironmentVariable("SHCDE_DRAWBRIDGE_EDITOR_OUTPUT");
            var log = Logger;
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ => api.Ui.TryPost(() =>
            {
                File.Delete(request);
                api.Automation.Start(id, new EditorProbe(input, output, log, lines[1] == "editor-map").Steps(), log,
                    _result => { }, quitWhenDone: true);
            }));
        }
    }

    internal sealed partial class EditorProbe
    {
        private const int X = 378, Y = 279;
        private const int BrushSize = 0, EditorPaint = 2;
        private readonly string input, output;
        private readonly ManualLogSource log;
        private readonly bool buildMap;
        private Snapshot before, painted;

        internal EditorProbe(string input, string output, ManualLogSource log, bool buildMap)
        {
            this.input = input;
            this.output = output;
            this.log = log;
            this.buildMap = buildMap;
        }

        internal IEnumerable<AutomationStep> Steps()
        {
            yield return new AutomationStep("open-copy", TimeSpan.FromSeconds(110), run => Open(run, input));
            yield return new AutomationStep("brush", TimeSpan.FromSeconds(55), buildMap ? PaintMap : Paint);
            yield return new AutomationStep("save-probe", TimeSpan.FromSeconds(40), Save);
            yield return new AutomationStep("leave-for-reload", TimeSpan.FromSeconds(35), Leave);
            yield return new AutomationStep("reload-probe", TimeSpan.FromSeconds(55), run => Open(run, output));
            yield return new AutomationStep("check-persisted-brush", TimeSpan.FromSeconds(35), buildMap ? VerifyMap : Verify);
            yield return new AutomationStep("leave-editor", TimeSpan.FromSeconds(35), Leave);
        }

        private static bool MenuReady() => MainViewModel.viewModelLoaded &&
            FatControler.currentScene == Enums.SceneIDS.FrontEnd &&
            MainViewModel.Instance.Show_Frontend_MainMenu && !MainViewModel.Instance.Show_IntroSequence &&
            Director.instance != null && EditorDirector.instance != null;

        private IEnumerable<AutomationWait> Open(AutomationRun run, string path)
        {
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null && MenuReady());
            Require(!string.IsNullOrEmpty(path) && File.Exists(path), "Missing test map: " + path);
            var header = MapFileManager.Instance.GetFileInfoFromFileName(path, path, 0, true);
            Require(header != null && header.isMapEditable(), "Editor rejected map header: " + path);
            GameData.Instance.SetMissionTextFromHeader(header);
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.MapEditor);
            Director.instance.SetPausedState(false);
            Require(EditorDirector.instance.loadMapIntoEditor(header.filePath, header.standAlone_filename),
                "Editor rejected test map: " + path);
            yield return AutomationWait.Until("editor mission", () => run.CurrentMission?.Mode.IsMapEditor == true);
            var mission = run.CurrentMission;
            Require(!mission.Mode.IsRealMultiplayer &&
                string.Equals(Path.GetFullPath(mission.FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase),
                "Unexpected editor source: " + mission.FilePath);
            yield return run.WaitForPlayState(mission);
            Report($"OPEN session={mission.SessionId} file={path}");
        }

        private IEnumerable<AutomationWait> Paint(AutomationRun run)
        {
            var mission = run.CurrentMission;
            before = InEditor(Capture);
            Require(before.Tiles.All(p => p == TilePropertyFlag.IsLand), "Probe rectangle must be ordinary bare land.");
            int mapper = (int)eMappers.MAPPER_DUGMOAT;
            MainViewModel.Instance.MEMode = 1;
            int player = EditorDirector.instance.ActivePlayerID;
            int selected = EngineInterface.StartMapperItem(mapper);
            Report($"BRUSH_SELECT mapper={mapper} selected={selected} player={player} xy={X},{Y} size={BrushSize} phase={EditorPaint}");
            Require(selected == mapper, "Editor did not select the completed-moat brush.");
            try
            {
                EngineInterface.PlaceMapperItem(mapper, X, Y, BrushSize, player,
                    inGameNotEditor: false, constructingOnly: false, mouseState: EditorPaint);
            }
            finally
            {
                EngineInterface.StartMapperItem((int)eMappers.MAPPER_NULL);
            }

            yield return run.WaitForTicks(mission, 20);
            painted = InEditor(Capture);
            Report("AFTER " + Describe(painted));
            Require(HasExactBrush(painted) && painted.Edges.Count(edge => edge == 0) == 9, "The editor did not produce the expected 3×3 completed-moat footprint.");
        }

        private IEnumerable<AutomationWait> Save(AutomationRun run)
        {
            Require(!string.IsNullOrEmpty(output) && !File.Exists(output), "Test map output must be new.");
            Director.instance.SetPausedState(true);
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            yield return AutomationWait.Until("quiescent director", () => Director.instance.SafeToSave());
            bool saved = InEditor(() => EngineInterface.SaveSaveGame(output, screen.x, screen.y, x, y, false, false, true));
            Require(saved && File.Exists(output), "Editor map save failed: " + output);
            Report("SAVED file=" + output);
        }

        private IEnumerable<AutomationWait> Verify(AutomationRun run)
        {
            yield return run.WaitForTicks(run.CurrentMission, 20);
            var restored = InEditor(Capture);
            Report("RELOADED " + Describe(restored));
            Require(HasExactBrush(restored) && painted.Tiles.SequenceEqual(restored.Tiles),
                "The saved map did not preserve the brush flags.");
            Report("PERSISTENCE_OK");
        }

        private static IEnumerable<AutomationWait> Leave(AutomationRun run)
        {
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Until("editor closed", () => run.CurrentMission == null && MenuReady());
        }

        private static T InEditor<T>(Func<T> action)
        {
            var field = typeof(EngineInterface).GetField("threadLock", BindingFlags.Static | BindingFlags.NonPublic);
            var monitor = field?.GetValue(null);
            Require(monitor != null, "Editor engine monitor unavailable.");
            lock (monitor) return action();
        }

        private static Snapshot Capture()
        {
            var tiles = GameTileManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            var result = new Snapshot();
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                Require(tiles.IsTileInsideMapBounds(X + dx, Y + dy), "Probe coordinate outside the map.");
                int id = tiles.GetTileId(X + dx, Y + dy);
                result.Tiles.Add(tiles.GetTilePropertyFlag(id));
                result.MoatWork.Add(tiles.TryGetMoatWorkTaskAtTile(X + dx, Y + dy, out var work) && !work.IsNull);
                result.Edges.Add((int)path.GetPathEdgeMask(X + dx, Y + dy));
                result.Regions.Add(path.GetPathComponentIdByTileId(id));
            }
            return result;
        }

        private bool HasExactBrush(Snapshot snapshot)
        {
            for (int row = 0; row < 5; row++)
            for (int column = 0; column < 5; column++)
            {
                int i = row * 5 + column;
                bool inside = row > 0 && row < 4 && column > 0 && column < 4;
                if (inside && ((snapshot.Tiles[i] & TilePropertyFlag.IsMoat) == 0 || !snapshot.MoatWork[i])) return false;
                if (!inside && snapshot.Tiles[i] != before.Tiles[i]) return false;
            }
            return true;
        }

        private static string Describe(Snapshot s) =>
            "flags=" + string.Join(",", s.Tiles.Select(t => ((uint)t).ToString("X8"))) +
            " work=" + string.Concat(s.MoatWork.Select(value => value ? "1" : "0")) +
            " edges=" + string.Join(",", s.Edges) + " regions=" + string.Join(",", s.Regions);

        private void Report(string value) =>
            log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] DRAWBRIDGE_EDITOR {value}");

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class Snapshot
        {
            internal readonly List<TilePropertyFlag> Tiles = new List<TilePropertyFlag>();
            internal readonly List<bool> MoatWork = new List<bool>();
            internal readonly List<int> Edges = new List<int>();
            internal readonly List<int> Regions = new List<int>();
        }
    }
}
