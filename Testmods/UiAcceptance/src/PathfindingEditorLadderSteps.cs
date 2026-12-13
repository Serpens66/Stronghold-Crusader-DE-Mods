using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static string editorLadderMapCopy;
        private static HashSet<((int X, int Y) Foot, (int X, int Y) Crest)> editorLadderPortals;

        private static void RegisterEditorLadderSteps()
        {
            Runner.Register("PathfindingEditorLadders.Save", SaveEditorLadderMap);
            Runner.Register("PathfindingEditorLadders.Reload", ReloadEditorLadderMap);
            Runner.Register("PathfindingEditorLadders.ExpectConverted", ExpectConvertedMapLadders);
        }

        private static IEnumerable<Wait> SaveEditorLadderMap(Step step)
        {
            RequireLocalEditor();
            ReadEffectiveSettings(moats: true);
            Director.instance.SetPausedState(true);
            yield return new Until("quiescent director for the editor map save", () => Director.instance.SafeToSave());

            // The acceptance runner snapshots this directory even if the game stops before the reload step.
            string path = Path.Combine(BepInEx.Paths.ConfigPath, "UiAcceptance", "Ladders-" + Guid.NewGuid().ToString("N") + ".map");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int rotationX = -1, rotationY = -1;
            GameMap.instance.getRotationCentre(ref rotationX, ref rotationY);
            lock (HuntSteps.Engine())
            {
                editorLadderPortals = ReadNativeEditorLadders();
                Runner.Require(editorLadderPortals.Count > 0, "opening the editor map with Pathfinding removed its native ladder portals");
                Runner.Require(!File.Exists(path), "temporary editor map already exists: " + path);
                bool saved = false;
                try
                {
                    saved = EngineInterface.SaveSaveGame(path, screen.x, screen.y, rotationX, rotationY, false, false, true) && File.Exists(path);
                    Runner.Require(saved, "native editor map save did not create its temporary copy: " + path);
                    editorLadderMapCopy = path;
                }
                finally
                {
                    if (!saved) File.Delete(path);
                }
            }
            AcceptLog.Info($"PATHFINDING_EDITOR_LADDERS_SAVED count={editorLadderPortals.Count} copy={path}");
        }

        private static IEnumerable<Wait> ReloadEditorLadderMap(Step step)
        {
            string path = editorLadderMapCopy;
            Runner.Require(path != null && File.Exists(path) && editorLadderPortals != null, "save the editor ladder map before reloading it");
            try
            {
                foreach (Wait wait in LoadManualLadderEditorMap(path)) yield return wait;
                int loadedAt = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("reloaded editor map simulates", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= loadedAt + 20);
                lock (HuntSteps.Engine())
                {
                    var reloaded = ReadNativeEditorLadders(verifyNativeRoute: true);
                    Runner.Require(editorLadderPortals.SetEquals(reloaded),
                        $"loaded native ladder endpoints differ from the editor saved copy: expected [{string.Join(", ", editorLadderPortals)}], " +
                        $"found [{string.Join(", ", reloaded)}]");
                    AcceptLog.Info($"PATHFINDING_EDITOR_LADDERS_RELOADED count={reloaded.Count} vanillaRoutes=True");
                }
            }
            finally
            {
                File.Delete(path);
                editorLadderMapCopy = null;
            }
        }

        private static IEnumerable<Wait> ExpectConvertedMapLadders(Step step)
        {
            Runner.Require(UiAcceptancePlugin.LastContext != null && !UiAcceptancePlugin.LastContext.IsEditor && editorLadderPortals != null,
                "start a skirmish on the original map after recording the editor's native ladders");
            ReadEffectiveSettings(moats: true);
            lock (HuntSteps.Engine())
            {
                Runner.Require(LogNativeLadderRecords() == 0, "skirmish load retained native ladder portals that had no climbers in the editor fixture");
                var installed = SlotlessLadderState.Read(out bool accepting).Where(ladder => ladder.Installed).ToArray();
                Runner.Require(accepting && installed.Length == editorLadderPortals.Count &&
                    editorLadderPortals.SetEquals(installed.Select(ladder => (ladder.FootTile, ladder.CrestTile))),
                    $"skirmish did not publish the same authored ladders as usable slotless entries: [{string.Join("; ", installed.Select(ladder => ladder.ToString()))}]");
                AcceptLog.Info($"PATHFINDING_EDITOR_LADDERS_CONVERTED count={installed.Length}");
            }
            yield break;
        }

        private static HashSet<((int X, int Y) Foot, (int X, int Y) Crest)> ReadNativeEditorLadders(bool verifyNativeRoute = false)
        {
            var pathing = GamePathingManagerAPI.Instance;
            var endpoints = new HashSet<((int X, int Y), (int X, int Y))>();
            var records = pathing.GetPathConnectionRecords();
            for (int index = 1; index < records.Length; index++)
            {
                ref readonly var record = ref records[index];
                if (record.r_IsActive == 0 || record.r_ConnectionClass != PathConnectionClass.LadderClimb) continue;
                var foot = ((int)record.r_EntryTilePositionX, (int)record.r_EntryTilePositionY);
                var crest = ((int)record.r_ExitTilePositionX, (int)record.r_ExitTilePositionY);
                Runner.Require(record.r_IsEnabledOrOpen != 0 && record.r_RegisteredUnitCount == 0 && endpoints.Add((foot, crest)),
                    $"editor ladder {index} is disabled, occupied or duplicates a portal: {foot} -> {crest}");
                if (verifyNativeRoute)
                {
                    int from = RegressionRegion(foot), to = RegressionRegion(crest);
                    Runner.Require(from > 0 && to > 0 && from != to &&
                        pathing.ArePathComponentsConnected(record.r_OwnerOrAccessPlayerId, from, to, PathConnectionQueryMode.LadderClimbOnly),
                        $"native ladder {index} has no route from {foot}/{from} to {crest}/{to} for its saved owner {record.r_OwnerOrAccessPlayerId}");
                }
            }
            return endpoints;
        }
    }
}
