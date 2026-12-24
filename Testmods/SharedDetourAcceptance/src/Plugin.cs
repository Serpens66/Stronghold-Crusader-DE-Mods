using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using APIShared.NativeSites;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.GameGlobals;

[assembly: AssemblyVersion("0.2.0")]

namespace SharedDetourAcceptance
{
    [BepInPlugin(Id, "Shared detour acceptance", "0.2.0")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.102.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string Id = "SharedDetourAcceptance_Serp";
        private const int Entry = 0x5C2D0;
        private static ManualLogSource log;
        private static Guid runId;
        private static bool compatibility;
        private static DetourGroup group;
        private static IntPtr module;
        [ThreadStatic] private static int expectedManagerRva;
        [ThreadStatic] private static int expectedTile;
        [ThreadStatic] private static int expectedRaw;
        [ThreadStatic] private static int verified;
        [ThreadStatic] private static bool skip;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Predicate(IntPtr tiles, int tile, int row, int direction);
        private static Predicate predicate;

        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Id + ".run");
            if (!File.Exists(request)) return;
            var lines = File.ReadAllLines(request);
            if (lines.Length != 2 || (lines[1] != "shared" && lines[1] != "compatibility") ||
                !Guid.TryParseExact(lines[0], "N", out runId) || runId == Guid.Empty) return;
            compatibility = lines[1] == "compatibility";
            File.Delete(request);
            log = Logger;
            CrusaderLibrary.Instance.LibraryLoaded += Register;
        }

        private static void Register(CrusaderLibraryLoadContext context)
        {
            var client = ApiShared.ForMod(Id);
            string failure = null;
            if (!compatibility)
            {
                try { InstallTestHooks(context, client); }
                catch (Exception ex) { failure = ex.ToString(); log.LogError(failure); }
            }
            Start(client, failure);
        }

        private static void InstallTestHooks(CrusaderLibraryLoadContext context, ModApiClient client)
        {
            module = context.ModuleHandle;
            DetourPeer.Register();
            var target = new DetourTarget("FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2",
                Entry, new byte[] { 0x48,0x89,0x5C,0x24,8,0x48,0x89,0x74,0x24,16 }, DetourSignature.Int32PointerThreeInt32);
            var item = new DetourRegistration(target, "main",
                (ref DetourCall c) => { if (skip && DetourPeer.Testing) c.SkipWithResult(100); },
                (ref DetourCall c) => { if (DetourPeer.Testing) c.Result += 10; }, 10, VerifyCleanup);
            if (!client.TryRegisterGroup("test", new[] { item }, out group, out var reason))
                throw new InvalidOperationException(reason);
            predicate = Marshal.GetDelegateForFunctionPointer<Predicate>(context.ModuleHandle + Entry);
        }

        private static void Start(ModApiClient client, string failure)
        {
            client.WhenReady(_ => client.Ui.TryPost(() => client.Automation.Start(runId, new[] {
                new AutomationStep("load", TimeSpan.FromSeconds(110), r => failure == null
                    ? r.LoadSave("test_dustynoattack2.sav") : throw new InvalidOperationException(failure)),
                new AutomationStep("game", TimeSpan.FromSeconds(45), Check, missionBound: true),
                new AutomationStep("menu", TimeSpan.FromSeconds(35), Menu),
                new AutomationStep("editor", TimeSpan.FromSeconds(50), Editor)
            }, log, quitWhenDone: true)));
        }

        private static IEnumerable<AutomationWait> Check(AutomationRun run)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, compatibility ? 300 : 5);
            log.LogInfo("GAME " + run.InSimulation(mission, Exercise));
        }

        private static void VerifyCleanup(ref DetourCall call)
        {
            if (!DetourPeer.Testing || !call.IsFinal || !call.MatchesContextRva(expectedManagerRva) ||
                call.OriginalArguments[1] != expectedTile || call.OriginalCompleted == skip ||
                call.WasSkipped != skip || call.OriginalResult != (skip ? (long?)null : expectedRaw) ||
                call.VetoOwner != (skip ? Id : null) || call.PassedArguments.HasValue == skip ||
                call.Result != (skip ? 330 : (expectedRaw + 10) * 3)) return;
            verified++;
        }

        private static string Exercise()
        {
            // No test registrations or direct native calls in a production plugin layout.
            if (compatibility)
            {
                var diagnostics = SharedDetours.GetDiagnostics();
                if (diagnostics.InstalledEntries != 0 || diagnostics.RefusedGroups != 0 ||
                    diagnostics.Registrations != 0 || NativeSiteRegistry.Refusals.Count != 0)
                    throw new InvalidOperationException("Unexpected shared detour or refused native site.");
                if (!NativeSiteRegistry.TryGetWriter(Entry, out var owner) || owner.OwnerGuid != "BugfixesAndQoL_Serp")
                    throw new InvalidOperationException("Expected the existing BugfixesAndQoL crenel hook.");
                return $"sites={NativeSiteRegistry.Registrations.Count} owner={owner.OwnerGuid} shared=0 refused=0";
            }
            var tiles = GameTileManagerAPI.Instance;
            // Every playable diamond is centered in the full backing grid.
            int center = GameTileManagerAPI.MAX_WIDTH / 2;
            if (!tiles.IsTileInsideMapBounds(center, center)) throw new InvalidOperationException("Center out of bounds.");
            int tile = tiles.GetTileId(center, center);
            var deltas = tiles.GetPackedNeighborTileDeltas();
            for (int i = 0; i < 8; i += 2)
                if (!tiles.IsValidTileId(tile + deltas[center * 8 + i])) throw new InvalidOperationException("Invalid neighbor.");
            IntPtr manager = new IntPtr((long)GameGlobalsManager.Instance.GameTileManagerVA);
            if (manager == IntPtr.Zero || SharedDetours.GetSnapshot().Count(s => s.Rva == Entry && s.Enabled) != 2)
                throw new InvalidOperationException("Entry not shared.");
            int Call() => predicate(manager, tile, center, 0);
            var report = SharedDetours.GetDiagnostics();
            if (report.SharedEntries != 1 || report.InstalledEntries != 1 || report.Owners != 2 ||
                report.Registrations != 2 || report.Callbacks != 4 || report.RefusedGroups != 0)
                throw new InvalidOperationException("Unexpected diagnostic counts.");
            expectedManagerRva = checked((int)(manager.ToInt64() - module.ToInt64()));
            expectedTile = tile;
            verified = 0;
            int raw = expectedRaw = Call();
            try
            {
                DetourPeer.Testing = true;
                int both = Call();
                group.SetEnabled(false);
                int peer = Call();
                group.SetEnabled(true);
                skip = true;
                int veto = Call();
                if (verified != 2 || (raw != 0 && raw != 1) || both != (raw + 10) * 3 || peer != raw * 3 || veto != 330)
                    throw new InvalidOperationException($"Unexpected results {raw}/{both}/{peer}/{veto}");
                return $"raw={raw} both={both} peer={peer} veto={veto} cleanup={verified}";
            }
            finally { skip = false; DetourPeer.Testing = false; group.SetEnabled(true); }
        }

        private static IEnumerable<AutomationWait> Menu(AutomationRun run)
        {
            var view = MainViewModel.Instance;
            // A saved skirmish may otherwise return to its lobby instead of the main menu.
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("menu", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private static IEnumerable<AutomationWait> Editor(AutomationRun run)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "Maps", "test_assassinkeep.map");
            var header = MapFileManager.Instance.GetFileInfoFromFileName(path, path, 0, true);
            if (header == null || !header.isMapEditable()) throw new InvalidOperationException("Missing editable map.");
            GameData.Instance.SetMissionTextFromHeader(header);
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.MapEditor);
            Director.instance.SetPausedState(false);
            if (!EditorDirector.instance.loadMapIntoEditor(header.filePath, header.standAlone_filename))
                throw new InvalidOperationException("Editor load failed.");
            yield return AutomationWait.Until("editor", () => run.CurrentMission?.Mode.IsMapEditor == true &&
                Director.instance.SimRunning && GameData.Instance.lastGameState != null);
            var monitor = typeof(EngineInterface).GetField("threadLock", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            if (!System.Threading.Monitor.TryEnter(monitor, 100)) throw new InvalidOperationException("Editor busy.");
            try { log.LogInfo("EDITOR " + Exercise()); }
            finally { System.Threading.Monitor.Exit(monitor); }
        }
    }
}
