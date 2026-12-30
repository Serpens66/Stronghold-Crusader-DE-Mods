using APIShared;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static string editorLadderMapCopy;
        private static string editorLadderSeed;
        private static bool editorLadderSeedCleanup;
        private static HashSet<((int X, int Y) Foot, (int X, int Y) Crest)> editorLadderPortals;

        private static void RegisterEditorLadderSteps()
        {
            Runner.Register("PathfindingEditorLadders.Save", SaveEditorLadderMap);
            Runner.Register("PathfindingEditorLadders.Author", AuthorNativeMapLadders);
            Runner.Register("PathfindingEditorLadders.OpenNativeFixture", OpenNativeLadderFixture);
            Runner.Register("PathfindingEditorLadders.Reload", ReloadEditorLadderMap);
            Runner.Register("PathfindingEditorLadders.ExpectConverted", ExpectConvertedMapLadders);
            Runner.Register("PathfindingEditorLadders.DeleteNativeFixture", DeleteNativeLadderFixture);
        }

        private static IEnumerable<Wait> SaveEditorLadderMap(Step step)
        {
            RequireLocalEditor();
            bool seed = step.Arg(0, "") == "playable-seed";
            if (!seed) ReadEffectiveSettings(moats: true);
            Director.instance.SetPausedState(true);
            yield return new Until("quiescent director for the editor map save", () => Director.instance.SafeToSave());

            string path = seed
                ? Path.Combine(ConfigSettings.GetUserMapsPath(), "InGameTestFramework-Pathfinding-NativeLadders.map")
                : Path.Combine(BepInEx.Paths.ConfigPath, "InGameTestFramework", "Ladders-" + Guid.NewGuid().ToString("N") + ".map");
            if (seed) PrepareNativeLadderSeed(path);
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int rotationX = -1, rotationY = -1;
            GameMap.instance.getRotationCentre(ref rotationX, ref rotationY);
            lock (WorldActions.Engine())
            {
                var live = ReadNativeEditorLadders();
                Runner.Require(live.Count > 0, "No native ladder was installed in the editor fixture.");
                if (!seed && editorLadderPortals != null)
                    Runner.Require(editorLadderPortals.SetEquals(live), "the enabled Pathfinding editor load changed the fixture's native ladder endpoints");
                editorLadderPortals = live;
                Runner.Require(!File.Exists(path), "temporary editor map already exists: " + path);
                bool saved = false;
                try
                {
                    saved = EngineInterface.SaveSaveGame(path, screen.x, screen.y, rotationX, rotationY, false, false, true) && File.Exists(path);
                    Runner.Require(saved, "native editor map save did not create its temporary copy: " + path);
                    if (seed) editorLadderSeed = path;
                    else editorLadderMapCopy = path;
                }
                finally
                {
                    if (!saved) File.Delete(path);
                }
            }
            AcceptLog.Info($"PATHFINDING_EDITOR_LADDERS_SAVED count={editorLadderPortals.Count} copy={path}");
        }

        // The seed lies in the user's map folder under a name only these scenarios use. A run that stops early still quits
        // the game and removes it then; what a killed game leaves behind goes before the next save.
        private static void PrepareNativeLadderSeed(string path)
        {
            if (!editorLadderSeedCleanup)
            {
                editorLadderSeedCleanup = true;
                UnityEngine.Application.quitting += () =>
                {
                    if (editorLadderSeed == null) return;
                    try
                    {
                        File.Delete(editorLadderSeed);
                        AcceptLog.Info("PATHFINDING_EDITOR_LADDERS_SEED removed at quit: " + editorLadderSeed);
                    }
                    catch (Exception error) { AcceptLog.Warn("native ladder seed not removed: " + error.Message); }
                };
            }
            if (!File.Exists(path)) return;
            File.Delete(path);
            AcceptLog.Info("PATHFINDING_EDITOR_LADDERS_SEED removed the rest of an aborted run: " + path);
        }

        private static IEnumerable<Wait> OpenNativeLadderFixture(Step step)
        {
            Runner.Require(editorLadderSeed != null, "save the native ladder seed before opening it");
            foreach (var wait in LoadManualLadderEditorMap(editorLadderSeed)) yield return wait;
        }

        private static IEnumerable<Wait> DeleteNativeLadderFixture(Step step)
        {
            Runner.Require(GameSteps.MenuReady() && editorLadderSeed != null, "return to the main menu before removing the native ladder seed");
            File.Delete(editorLadderSeed);
            editorLadderSeed = null;
            yield break;
        }

        private static IEnumerable<Wait> AuthorNativeMapLadders(Step step)
        {
            RequireLocalEditor();
            int player = int.Parse(step.Arg(0));
            EditorDirector.instance.SetEditorPlayerID(player);
            Runner.Require(WorldActions.Local() == player, "native ladder author is not the active editor player");
            var sites = step.Args.Skip(1).Select(value => value.Split('>'))
                .Select(parts => (Foot: MassTile(parts[0]), Crest: MassTile(parts[1]))).ToArray();
            Runner.Require(sites.Length > 0, "provide at least one foot>crest pair");
            var oldLaddermen = ReadEditorLaddermen(player);
            foreach (var actor in oldLaddermen) RemoveRegressionActor(actor.Id, actor.Global);
            yield return new Until("the base map's ladders have been removed from the temporary fixture", () =>
                oldLaddermen.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global)));
            foreach (var site in sites)
            {
                int actor = SpawnRegressionActor(player, site.Foot, eChimps.CHIMP_TYPE_LADDERMAN);
                yield return new Until("native ladder author spawned", () => IsAlive(actor));
                lock (WorldActions.Engine())
                    Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(EnsureRegressionTribe(player, actor),
                        GameTileManagerAPI.Instance.GetTileId(site.Crest.X, site.Crest.Y)),
                        $"native ladder rejected the wall at {site.Crest}");
            }
            int attachedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("native portals at every authored site", () =>
            {
                lock (WorldActions.Engine())
                {
                    var portals = ReadNativeEditorLadders(allowPending: true);
                    if (sites.All(portals.Contains)) return true;
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) - attachedAt < 1200,
                        $"expected native portals [{string.Join(", ", sites)}], found [{string.Join(", ", portals)}]");
                    return false;
                }
            });
        }

        private static unsafe List<(int Id, uint Global)> ReadEditorLaddermen(int player)
        {
            var result = new List<(int, uint)>();
            lock (WorldActions.Engine())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitArray();
                for (int index = 0; index < units.Length; index++)
                {
                    GameUnit* unit = units.GetValuePointer(index);
                    if (unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_UnitChimp != eChimps.CHIMP_TYPE_LADDERMAN ||
                        unit->r_ControllableForPlayerId != player) continue;
                    result.Add((index + 1, unit->r_GlobalId));
                }
            }
            return result;
        }

        private static IEnumerable<Wait> ReloadEditorLadderMap(Step step)
        {
            string path = editorLadderMapCopy;
            Runner.Require(path != null && File.Exists(path) && editorLadderPortals != null, "save the editor ladder map before reloading it");
            try
            {
                foreach (Wait wait in LoadManualLadderEditorMap(path)) yield return wait;
                int loadedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("reloaded editor map simulates", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= loadedAt + 20);
                lock (WorldActions.Engine())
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
            Runner.Require(FrameworkPlugin.LastContext != null && !FrameworkPlugin.LastContext.IsEditor && editorLadderPortals != null,
                "start a skirmish on the original map after recording the editor's native ladders");
            ReadEffectiveSettings(moats: true);
            lock (WorldActions.Engine())
            {
                Runner.Require(LogNativeLadderRecords() == 0, "skirmish load retained native ladder portals that had no climbers in the editor fixture");
                var installed = SlotlessLadderState.Read(out bool accepting).Where(ladder => ladder.Installed).ToArray();
                Runner.Require(accepting && editorLadderPortals.IsSubsetOf(installed.Select(ladder => (ladder.FootTile, ladder.CrestTile))),
                    $"skirmish did not publish the same authored ladders as usable slotless entries: [{string.Join("; ", installed.Select(ladder => ladder.ToString()))}]");
                AcceptLog.Info($"PATHFINDING_EDITOR_LADDERS_CONVERTED authored={editorLadderPortals.Count} installed={installed.Length}");
            }
            yield break;
        }

        private static HashSet<((int X, int Y) Foot, (int X, int Y) Crest)> ReadNativeEditorLadders(
            bool verifyNativeRoute = false, bool allowPending = false)
        {
            var pathing = GamePathingManagerAPI.Instance;
            var endpoints = new HashSet<((int X, int Y), (int X, int Y))>();
            var records = pathing.GetPathConnectionRecords();
            for (int index = 1; index < records.Length; index++)
            {
                ref readonly var record = ref records[index];
                if (record.r_IsActive == 0 || record.r_ConnectionClass != PathConnectionClass.LadderClimb) continue;
                // Vanilla reserves a portal record while the ladderman is still setting it up.
                if (allowPending && record.r_IsEnabledOrOpen == 0) continue;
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
