using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PairedResyncSteps
    {
        private static (int X, int Y) moat, buildingA, buildingB;
        private static bool haveMoat, haveHuts;
        private static object engineGate;
        private static (long Session, int Player, int Unit, int Global) surrenderLord;

        private static void RegisterMoat()
        {
            Runner.Register("Paired.CreateMoat", CreateMoat);
            Runner.Register("TerrainBroker.Register", RegisterForeignTerrain);
            Runner.Register("TerrainBroker.MoatRoundTrip", ForeignTerrainMoatRoundTrip);
            Runner.Register("Paired.SelectFixture", SelectFixture);
            Runner.Register("Paired.ReceiveFixture", ReceiveFixture);
            Runner.Register("Paired.WaitMoat", s => WaitForTerrain(dug: true));
            Runner.Register("Paired.RemoveMoat", RemoveMoat);
            Runner.Register("Paired.WaitSoil", s => WaitForTerrain(dug: false));
            Runner.Register("Paired.ClientCheckpoint", ClientCheckpoint);
            Runner.Register("Paired.WaitCheckpoint", s => Checkpoint(s.Arg(0)));
            Runner.Register("Paired.HostSetup", s => Checkpoint("host-setup"));
            Runner.Register("Paired.EnablePause", EnablePause);
            Runner.Register("Paired.SelectPauseFixture", SelectPauseFixture);
            Runner.Register("Paired.PauseBuildings", PauseBuildings);
            Runner.Register("Paired.CheckPausedBuilding", CheckPausedBuilding);
            Runner.Register("Paired.SelectBothPausePairs", SelectBothPausePairs);
            Runner.Register("Paired.BuildOwnPausePair", BuildOwnPausePair);
            Runner.Register("Paired.ToggleOwnPausePair", ToggleOwnPausePair);
            Runner.Register("Paired.CheckForeignPause", CheckForeignPause);
            Runner.Register("Paired.CheckBothPausePairs", CheckBothPausePairs);
            Runner.Register("Paired.AutoSendPause", AutoSendPause);
            Runner.Register("Paired.TrackClientLord", TrackClientLord);
            Runner.Register("Paired.ExpectClientLordDefeated", ExpectClientLordDefeated);
        }

        private static IEnumerable<Wait> AutoSendPause(Step step)
        {
            bool submit = step.Arg(0) == "submit";
            int sender = step.Int(1);
            var mission = UiAcceptancePlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.Mode.RealNetworkGameMembers == 2 &&
                mission.LocalPlayerId.HasValue && (mission.LocalPlayerId.Value == sender) == submit,
                "AutoSend pause requires the sending host and the observing client");

            // Change the setting through the same command used by the panel. Inspect both
            // peers' synchronized state under the runtime's lock, without substituting a receiver.
            var feature = HarmonyLib.AccessTools.TypeByName("BugfixesAndQoL.AutoSend.AutoSendFeature");
            var runtime = HarmonyLib.AccessTools.Field(feature, "runtime").GetValue(null);
            Runner.Require(runtime != null, "AutoSend runtime is unavailable");
            var runtimeType = runtime.GetType();
            var gate = HarmonyLib.AccessTools.Field(runtimeType, "sync").GetValue(runtime);
            var stateField = HarmonyLib.AccessTools.Field(runtimeType, "state");
            var stateType = stateField.FieldType;
            var revision = HarmonyLib.AccessTools.Method(stateType, "GetRevision");
            var paused = HarmonyLib.AccessTools.Method(stateType, "IsPaused");
            object[] slot = { sender };
            if (submit)
            {
                var epochs = HarmonyLib.AccessTools.Field(runtimeType, "epochs").GetValue(runtime);
                var isReady = HarmonyLib.AccessTools.Method(epochs.GetType(), "IsReady");
                var rosterMask = HarmonyLib.AccessTools.Field(runtimeType, "expectedMask");
                yield return new Until("AutoSend peers acknowledged their epochs", () =>
                {
                    lock (gate) return (bool)isReady.Invoke(epochs, new[] { rosterMask.GetValue(runtime) });
                });
                lock (gate)
                {
                    var state = stateField.GetValue(runtime);
                    Runner.Require((long)revision.Invoke(state, slot) == 0 && !(bool)paused.Invoke(state, slot),
                        "fresh sender should have no AutoSend edits and should be active");
                }

                var edit = HarmonyLib.AccessTools.Method(runtimeType, "Edit");
                var operation = Enum.Parse(edit.GetParameters()[0].ParameterType, "Paused");
                edit.Invoke(runtime, new[] { operation, (object)0, 0, 0, true });
            }

            yield return new Until("one AutoSend pause edit was applied", () =>
            {
                lock (gate)
                {
                    var state = stateField.GetValue(runtime);
                    return (long)revision.Invoke(state, slot) == 1 && (bool)paused.Invoke(state, slot);
                }
            });
            AcceptLog.Info($"PAIRED_AUTOSEND_PAUSE sender={sender} local={mission.LocalPlayerId} revision=1");
        }

        private static unsafe IEnumerable<Wait> TrackClientLord(Step step)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            int player = step.Int(0);
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.Mode.RealNetworkGameMembers == 2 &&
                player >= 1 && player <= 8 && mission.LocalPlayerId.HasValue &&
                ((mission.LocalPlayerId.Value == player) == (mission.IsHost == false)),
                "the selected slot must belong to the client of the two-player mission");
            lock (Gate())
            {
                int id = GamePlayerManagerAPI.Instance.GetLordUnitId(player);
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_UnitChimp == eChimps.CHIMP_TYPE_LORD && unit->r_ControllableForPlayerId == player,
                    "the client must have a living lord before the surrender command");
                surrenderLord = (mission.SessionId, player, id, (int)unit->r_GlobalId);
                AcceptLog.Info($"PAIRED_LORD_BEFORE player={player} unit={id} global={surrenderLord.Global}");
            }
            return Array.Empty<Wait>();
        }

        private static IEnumerable<Wait> ExpectClientLordDefeated(Step step)
        {
            Runner.Require(surrenderLord.Unit > 0, "capture the living client lord before surrendering");
            yield return new Until("the recorded client lord to be defeated in the same mission", ClientLordDefeated);
            AcceptLog.Info($"PAIRED_LORD_DEFEATED player={surrenderLord.Player} unit={surrenderLord.Unit} global={surrenderLord.Global}");
        }

        private static unsafe bool ClientLordDefeated()
        {
            Runner.Require(UiAcceptancePlugin.Missions.Current?.SessionId == surrenderLord.Session,
                "the live mission changed before the lord defeat was verified");
            lock (Gate())
                return !UnitAccess.TryGetById(surrenderLord.Unit, out GameUnit* unit, out _) ||
                    unit->r_GlobalId != surrenderLord.Global || !UnitAccess.IsReallyAlive(unit);
        }

        private static IEnumerable<Wait> EnablePause(Step step)
        {
            Runner.Require(Runner.Active.Role == "host" && UiAcceptancePlugin.Missions.Current == null,
                "the host must prepare the pause setting before starting a mission");
            var mod = RequirePauseMod();
            var settings = mod.Instance.GetType().GetProperty("Settings")?.GetValue(mod.Instance);
            Runner.Require(settings != null, "BugfixesAndQoL settings are unavailable");
            foreach (string name in new[] { "EnableMod", "EnableSingleBuildingPause" })
            {
                var property = settings.GetType().GetProperty(name);
                Runner.Require(property?.PropertyType == typeof(bool) && property.CanRead && property.CanWrite,
                    "setting contract differs: " + name);
                property.SetValue(settings, true);
                Runner.Require(Equals(property.GetValue(settings), true), "setting was not applied: " + name);
            }
            yield break;
        }

        private static IEnumerable<Wait> PauseBuildings(Step step)
        {
            RequireRole(host: true);
            RequirePauseMap();
            int player = LocalPausePlayer();
            RequireHuts();
            foreach (var point in new[] { buildingA, buildingB })
                foreach (var wait in BuildPauseHut(point, player)) yield return wait;

            lock (Gate())
            {
                var first = BuildingAt(buildingA);
                var second = BuildingAt(buildingB);
                Runner.Require(first.Global > 0 && second.Global > 0 && first.Global != second.Global &&
                    first.Owner == player && second.Owner == player && !first.Sleeping && !second.Sleeping,
                    "both woodcutter huts must be live and initially unpaused");
                object hook = PauseHook();
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                var send = hook.GetType().GetMethod("TrySendPauseChore", instance, null,
                    new[] { typeof(int), typeof(int), typeof(bool), typeof(int), typeof(bool) }, null);
                var action = hook.GetType().GetField("SetSingleBuildingAction", BindingFlags.Static | BindingFlags.NonPublic);
                Runner.Require(send?.ReturnType == typeof(bool) && action?.FieldType == typeof(int),
                    "single-building synchronized sender changed");
                Runner.Require((bool)send.Invoke(hook, new[] { (object)player, first.Global, true, action.GetRawConstantValue(), false }),
                    "the normal single-building pause Chore was not queued");
            }
            foreach (var wait in CheckPausedBuilding(step)) yield return wait;
        }

        private static IEnumerable<Wait> BuildPauseHut((int X, int Y) point, int player)
        {
            lock (Gate())
            {
                Runner.Require(IsClearPad(point, grass: false), "production building fixture is occupied at " + point);
                int woodCost = GameBuildingManagerAPI.Instance.GetWoodCost(eStructs.STRUCT_WOODCUTTERS_HUT);
                int wood = GamePlayerManagerAPI.Instance.GetGoodAmount(player, eGoods.STORED_WOOD_PLANKS);
                Runner.Require(wood >= woodCost, $"player {player} needs {woodCost} wood for the woodcutter hut (has {wood})");
                PlaceMapper(eMappers.MAPPER_WOODSMAN, point.X, point.Y, player);
            }
            yield return new Until("player " + player + " has a live woodcutter hut at " + point, () =>
            {
                lock (Gate()) return BuildingAt(point).Owner == player;
            });
        }

        // The paired checkpoint carries two anchors. Each sibling is eight tiles to the east.
        private static (int X, int Y) SiblingPad((int X, int Y) anchor) => (anchor.X + 8, anchor.Y);

        private static int LocalPausePlayer()
        {
            RequirePauseMap();
            int player = UiAcceptancePlugin.Missions.Current.LocalPlayerId ?? 0;
            Runner.Require(player > 0, "local multiplayer player is unavailable");
            return player;
        }

        private static IEnumerable<Wait> SelectBothPausePairs(Step step)
        {
            RequireRole(host: true);
            int host = LocalPausePlayer();
            int client = step.Int(0);
            Runner.Require(client > 0 && client != host, "the client fixture requires a different player slot");
            lock (Gate())
            {
                var hostAnchor = FindPadMatching(KeepPosition(host), point =>
                    IsClearPad(point, grass: false) && IsClearPad(SiblingPad(point), grass: false));
                Runner.Require(hostAnchor.HasValue, "no clear pair of woodcutter pads near the host keep");
                var hostPads = new[] { hostAnchor.Value, SiblingPad(hostAnchor.Value) };
                var clientAnchor = FindPadMatching(KeepPosition(client), point =>
                    Array.TrueForAll(hostPads, pad => !PadsOverlap(pad, point) && !PadsOverlap(pad, SiblingPad(point))) &&
                    IsClearPad(point, grass: false) && IsClearPad(SiblingPad(point), grass: false));
                Runner.Require(clientAnchor.HasValue, "no clear pair of woodcutter pads near the client keep");
                buildingA = hostAnchor.Value;
                buildingB = clientAnchor.Value;
                haveMoat = false;
                haveHuts = true;
            }
            LogFixture();
            yield break;
        }

        private static bool PadsOverlap((int X, int Y) first, (int X, int Y) second) =>
            Math.Abs(first.X - second.X) < 8 && Math.Abs(first.Y - second.Y) < 8;

        private static IEnumerable<Wait> BuildOwnPausePair(Step step)
        {
            int player = LocalPausePlayer();
            Runner.Require(player == step.Int(0, player), "actual player slot differs from the layout");
            RequireHuts();
            var anchor = UiAcceptancePlugin.Missions.Current.IsHost == true ? buildingA : buildingB;
            foreach (var wait in BuildPauseHut(anchor, player)) yield return wait;
            foreach (var wait in BuildPauseHut(SiblingPad(anchor), player)) yield return wait;
        }

        private static IEnumerable<Wait> ToggleOwnPausePair(Step step)
        {
            int player = LocalPausePlayer();
            RequireHuts();
            string action = step.Arg(0);
            Runner.Require(action == "single" || action == "type", "unknown building pause action: " + action);
            bool single = action == "single";
            var anchor = UiAcceptancePlugin.Missions.Current.IsHost == true ? buildingA : buildingB;
            // Using the active sibling for the type command makes the requested type state asleep.
            var target = single ? anchor : SiblingPad(anchor);
            int localBuildingId;
            lock (Gate())
            {
                var tiles = GameTileManagerAPI.Instance;
                localBuildingId = tiles.GetTileBuildingId(tiles.GetTileId(target.X, target.Y));
                Runner.Require(localBuildingId > 0 && BuildingAt(target).Owner == player && !BuildingAt(target).Sleeping,
                    "the pause control requires the local player's live, active fixture hut");
            }
            foreach (var wait in InputSteps.ClickTile(target.X, target.Y)) yield return wait;
            yield return new Until("local fixture hut selected by the normal map input", () =>
                GameData.Instance?.lastGameState?.in_structure == localBuildingId);

            var hook = PauseHook();
            var sequence = hook.GetType().GetField("nextOperationId", BindingFlags.Instance | BindingFlags.NonPublic);
            Runner.Require(sequence?.FieldType == typeof(int), "pause operation counter contract changed");
            int before = (int)sequence.GetValue(hook);
            var director = EditorDirector.instance;
            var command = MainViewModel.Instance.ButtonBuildingZZZCommand;
            Runner.Require(director != null && command?.CanExecute(null) == true, "building pause command is unavailable");
            bool previousCtrl = director.ctrlPressed;
            try
            {
                director.ctrlPressed = single;
                command.Execute(null);
                if (single) command.Execute(null);
            }
            finally { director.ctrlPressed = previousCtrl; }
            int sent = unchecked((int)sequence.GetValue(hook) - before);
            Runner.Require(sent == 1, $"player {player} {action} issued {sent} synchronized pause operations, expected one");
            AcceptLog.Info($"PAIRED_BUILDING_COMMAND player={player} action={action} clicks={(single ? 2 : 1)} operations={sent}");
        }

        private static IEnumerable<Wait> CheckForeignPause(Step step)
        {
            int player = LocalPausePlayer();
            RequireHuts();
            var target = UiAcceptancePlugin.Missions.Current.IsHost == true ? buildingB : buildingA;
            var sibling = SiblingPad(target);
            var tiles = GameTileManagerAPI.Instance;
            int id;
            (int Global, int Owner, bool Sleeping) beforeTarget, beforeSibling;
            lock (Gate())
            {
                id = tiles.GetTileBuildingId(tiles.GetTileId(target.X, target.Y));
                beforeTarget = BuildingAt(target);
                beforeSibling = BuildingAt(sibling);
                Runner.Require(id > 0 && beforeTarget.Owner > 0 && beforeTarget.Owner != player &&
                    beforeSibling.Owner == beforeTarget.Owner && !beforeTarget.Sleeping && !beforeSibling.Sleeping,
                    "two active foreign huts are required for the pause control check");
                GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(id);
            }

            var hook = PauseHook();
            var sequence = hook.GetType().GetField("nextOperationId", BindingFlags.Instance | BindingFlags.NonPublic);
            Runner.Require(sequence?.FieldType == typeof(int), "pause operation counter contract changed");
            int before = (int)sequence.GetValue(hook);
            foreach (var wait in InputSteps.ClickTile(target.X, target.Y)) yield return wait;
            var view = MainViewModel.Instance;
            int selected = GameData.Instance.lastGameState.in_structure;
            var panel = view.HUDBuildingPanel;
            bool visible = panel?.RefBuildingZZZButtonOn?.IsVisible == true || panel?.RefBuildingZZZButtonOff?.IsVisible == true;
            bool offered = selected == id && view.Show_HUD_Building && visible && view.ButtonBuildingZZZCommand?.CanExecute(null) == true;
            Runner.Require(!offered, "the pause control was available for a foreign hut");
            lock (Gate())
                Runner.Require(BuildingAt(target) == beforeTarget && BuildingAt(sibling) == beforeSibling,
                    "the foreign huts changed during the click");
            Runner.Require((int)sequence.GetValue(hook) == before, "clicking the foreign hut issued a synchronized pause operation");
            AcceptLog.Info($"PAIRED_BUILDING_FOREIGN player={player} owner={beforeTarget.Owner} id={id}/{beforeTarget.Global} selected={selected} offered={offered}");
            var home = UiAcceptancePlugin.Missions.Current.IsHost == true ? buildingA : buildingB;
            lock (Gate())
                GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(tiles.GetTileBuildingId(tiles.GetTileId(home.X, home.Y)));
        }

        private static IEnumerable<Wait> SelectFixture(Step step)
        {
            RequireRole(host: true);
            RequireMap();
            return SelectBuildingPads(includeMoat: true);
        }

        private static IEnumerable<Wait> SelectPauseFixture(Step step)
        {
            RequireRole(host: true);
            RequirePauseMap();
            return SelectBuildingPads(includeMoat: false);
        }

        private static IEnumerable<Wait> SelectBuildingPads(bool includeMoat)
        {
            int before = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("a simulation tick before selecting test tiles", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) > before);
            lock (Gate())
            {
                RequirePauseMap();
                var origin = HostKeepPosition();
                var moatPad = includeMoat ? FindPad(origin, grass: true) : null;
                var reserves = moatPad.HasValue ? new[] { moatPad.Value } : Array.Empty<(int, int)>();
                var firstHut = FindPad(origin, grass: false, reserves);
                var secondHut = firstHut.HasValue
                    ? FindPad(origin, grass: false, moatPad.HasValue ? new[] { moatPad.Value, firstHut.Value } : new[] { firstHut.Value })
                    : null;
                haveMoat = moatPad.HasValue;
                haveHuts = firstHut.HasValue && secondHut.HasValue;
                moat = moatPad.GetValueOrDefault();
                buildingA = firstHut.GetValueOrDefault();
                buildingB = secondHut.GetValueOrDefault();
            }
            LogFixture();
        }

        private static void LogFixture()
        {
            AcceptLog.Info($"PAIRED_FIXTURE run={AcceptLog.RunId} moat={FormatPoint(moat, haveMoat)} " +
                $"hutA={FormatPoint(buildingA, haveHuts)} hutB={FormatPoint(buildingB, haveHuts)}");
        }

        private static string FormatPoint((int X, int Y) point, bool available) => available ? $"{point.X},{point.Y}" : "none";

        private static (int X, int Y) HostKeepPosition() => KeepPosition(LocalPausePlayer());

        internal static unsafe (int X, int Y) KeepPosition(int player)
        {
            int keepId = GamePlayerManagerAPI.Instance.GetPlayerKeepId(player);
            if (!BuildingAccess.TryGetById(keepId, out GameBuilding* keep, out var failure))
                throw new StepFailure($"player {player}'s keep is unavailable: {failure}");
            Runner.Require(keep->r_PlayerIdOwner == player, "the reported keep belongs to another player");
            return (keep->r_TilePositionXBegin, keep->r_TilePositionYBegin);
        }

        private static (int X, int Y)? FindPad((int X, int Y) origin, bool grass, params (int X, int Y)[] reserved) =>
            FindPadMatching(origin, point => !Array.Exists(reserved, other => PadsOverlap(point, other)) && IsClearPad(point, grass));

        internal static (int X, int Y)? FindPadMatching((int X, int Y) origin, Func<(int X, int Y), bool> matches)
        {
            // Search near the keep first, then widen the search on the loaded map.
            for (int radius = 12; radius <= 180; radius += 3)
                for (int dy = -radius; dy <= radius; dy += 3)
                    for (int dx = -radius; dx <= radius; dx += 3)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                        var point = (X: origin.X + dx, Y: origin.Y + dy);
                        if (matches(point)) return point;
                    }
            return null;
        }

        internal static bool IsClearPad((int X, int Y) point, bool grass)
        {
            if (grass) return TerrainMatches(point, dug: false, vacancy: true);
            var tiles = GameTileManagerAPI.Instance;
            var height = tiles.GetHeightLayer();
            var logic = tiles.GetLogicLayer();
            var organisms = tiles.GetOrganismLayer();
            var units = tiles.GetChimpLayer();
            var structures = tiles.GetStructureLayer();
            int? level = null;
            for (int y = point.Y - 2; y <= point.Y + 2; y++)
                for (int x = point.X - 2; x <= point.X + 2; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                    int id = tiles.GetTileId(x, y);
                    if (!tiles.IsValidTileId(id) || units[id] != 0 || structures[id] != 0 || organisms[id] != 0 ||
                        (TilePropertyFlag)logic[id] != TilePropertyFlag.IsLand) return false;
                    level ??= height[id];
                    if (height[id] != level.Value) return false;
                }
            return true;
        }

        private static IEnumerable<Wait> ReceiveFixture(Step step)
        {
            RequireRole(host: false);
            haveMoat = false;
            haveHuts = false;
            var path = CheckpointPath("fixture");
            string[] fields = null;
            yield return new Until("host test tile selection", () =>
            {
                RequireTerrainAvailable();
                if (!File.Exists(path)) return false;
                try { fields = File.ReadAllLines(path); }
                catch (IOException) { return false; } // SMB may expose the renamed file before the writer releases it.
                return true;
            });
            Runner.Require(fields.Length == 4 && fields[0] == AcceptLog.RunId, "invalid host fixture data");
            haveMoat = fields[1] != "none";
            haveHuts = fields[2] != "none" && fields[3] != "none";
            if (haveMoat) moat = ParsePoint(fields[1]);
            if (haveHuts)
            {
                buildingA = ParsePoint(fields[2]);
                buildingB = ParsePoint(fields[3]);
            }
        }

        private static (int X, int Y) ParsePoint(string data)
        {
            var parts = data.Split(',');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y) ||
                !GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y)) throw new StepFailure("invalid host test tile: " + data);
            return (x, y);
        }

        private static void RequireHuts() => Runner.Require(haveHuts, "no clear pads were found for two woodcutter huts");
        private static void RequireMoat() => Runner.Require(haveMoat, "no clear 3x3 oasis grass was found for the moat");

        private static void RequireTerrainAvailable() =>
            Runner.Require(!File.Exists(CheckpointPath("terrain-aborted")), "the host could not complete the terrain test");

        private static IEnumerable<Wait> CheckPausedBuilding(Step step)
        {
            RequirePauseMap();
            RequireHuts();
            var readOverrides = PauseOverrideReader();
            string evidence = null;
            yield return new Until("only woodcutter A has an active pause override", () =>
            {
                lock (Gate()) return PausePairEvidence(buildingA, buildingB, "single", readOverrides(), out evidence);
            });
            AcceptLog.Info("PAIRED_BUILDING_PAUSE_CONFIRMED " + evidence);
        }

        private static IEnumerable<Wait> CheckBothPausePairs(Step step)
        {
            int player = LocalPausePlayer();
            bool isHost = UiAcceptancePlugin.Missions.Current.IsHost == true;
            RequireHuts();
            string hostPhase = step.Arg(0);
            string clientPhase = step.Arg(1, hostPhase);
            Runner.Require(IsPausePhase(hostPhase) && IsPausePhase(clientPhase), "unknown pause fixture phase");
            var readOverrides = PauseOverrideReader();
            string hostEvidence = null, clientEvidence = null;
            yield return new Until($"host pair in phase {hostPhase} and client pair in phase {clientPhase}", () =>
            {
                lock (Gate())
                {
                    int hostOwner = BuildingAt(buildingA).Owner;
                    int clientOwner = BuildingAt(buildingB).Owner;
                    if (hostOwner <= 0 || clientOwner <= 0 || hostOwner == clientOwner ||
                        (isHost ? hostOwner : clientOwner) != player) return false;
                    var overrides = readOverrides();
                    return PausePairEvidence(buildingA, SiblingPad(buildingA), hostPhase, overrides, out hostEvidence) &&
                        PausePairEvidence(buildingB, SiblingPad(buildingB), clientPhase, overrides, out clientEvidence);
                }
            });
            AcceptLog.Info($"PAIRED_BUILDING_PAIR phase={hostPhase} peer=host {hostEvidence}");
            AcceptLog.Info($"PAIRED_BUILDING_PAIR phase={clientPhase} peer=client {clientEvidence}");
        }

        private static bool IsPausePhase(string phase) => phase == "initial" || phase == "single" || phase == "type";

        private static Func<Dictionary<int, bool>> PauseOverrideReader()
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            object hook = PauseHook();
            var overrides = hook.GetType().GetField("overrides", privateInstance);
            var snapshot = overrides?.FieldType.GetMethod("Snapshot", privateInstance);
            var entryType = snapshot?.ReturnType.GetElementType();
            var globalId = entryType?.GetProperty("GlobalId", privateInstance);
            var isSleeping = entryType?.GetProperty("IsSleeping", privateInstance);
            Runner.Require(globalId?.PropertyType == typeof(int) && isSleeping?.PropertyType == typeof(bool),
                "single-building pause override store changed");

            return () =>
            {
                var result = new Dictionary<int, bool>();
                foreach (object entry in (Array)snapshot.Invoke(overrides.GetValue(hook), null))
                {
                    int id = (int)globalId.GetValue(entry);
                    result.Add(id, (bool)isSleeping.GetValue(entry));
                }
                return result;
            };
        }

        private static bool PausePairEvidence((int X, int Y) firstPad, (int X, int Y) secondPad, string phase,
            Dictionary<int, bool> overrides, out string evidence)
        {
            evidence = null;
            var first = BuildingAt(firstPad);
            var second = BuildingAt(secondPad);
            if (first.Global <= 0 || second.Global <= 0 || first.Global == second.Global || first.Owner <= 0 ||
                first.Owner != second.Owner || first.Sleeping != (phase != "initial") || second.Sleeping != (phase == "type"))
                return false;
            bool overrideA = overrides.TryGetValue(first.Global, out bool overrideSleeping);
            if (overrideA != (phase == "single") || (overrideA && !overrideSleeping) || overrides.ContainsKey(second.Global))
                return false;
            evidence = $"owner={first.Owner} hutA={FormatPoint(firstPad, true)} idA={first.Global} sleepingA={first.Sleeping} " +
                $"hutB={FormatPoint(secondPad, true)} idB={second.Global} sleepingB={second.Sleeping} overrideA={overrideA}";
            return true;
        }

        private static unsafe (int Global, int Owner, bool Sleeping) BuildingAt((int X, int Y) point)
        {
            var tiles = GameTileManagerAPI.Instance;
            int id = tiles.GetTileBuildingId(tiles.GetTileId(point.X, point.Y));
            if (!BuildingAccess.TryGetById(id, out GameBuilding* building, out _) ||
                building->r_BuildingType != eStructs.STRUCT_WOODCUTTERS_HUT) return default;
            return (unchecked((int)building->r_GlobalId), building->r_PlayerIdOwner, building->r_IsSleeping != 0);
        }

        private static BepInEx.PluginInfo RequirePauseMod()
        {
            Runner.Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("BugfixesAndQoL_Serp", out var mod),
                "BugfixesAndQoL is missing");
            return mod;
        }

        private static object PauseHook()
        {
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var mod = RequirePauseMod();
            var runtime = mod.Instance.GetType().GetField("runtime", instance)?.GetValue(mod.Instance);
            var hook = runtime?.GetType().GetField("singleBuildingPauseHook", instance)?.GetValue(runtime);
            Runner.Require(hook != null, "single-building pause owner is unavailable");
            return hook;
        }

        private static IEnumerable<Wait> CreateMoat(Step step)
        {
            RequireRole(host: true);
            RequireMap();
            RequireTerrainAvailable();
            RequireMoat();
            lock (Gate())
            {
                int player = UiAcceptancePlugin.Missions.Current.LocalPlayerId ?? 0;
                Runner.Require(player > 0, "host player is not resolved");
                Runner.Require(TerrainMatches(moat, dug: false, vacancy: true), "the nine fixture tiles are no longer flat, clear oasis grass");
                PlaceMapper(eMappers.MAPPER_DUGMOAT, moat.X, moat.Y, player);
            }
            foreach (var wait in WaitForTerrain(dug: true)) yield return wait;
            AcceptLog.Info("PAIRED_MOAT_CREATED x=" + moat.X + " y=" + moat.Y);
        }

        private static IEnumerable<Wait> RemoveMoat(Step step)
        {
            RequireRole(host: true);
            RequireMap();
            RequireTerrainAvailable();
            RequireMoat();
            lock (Gate())
            {
                int player = UiAcceptancePlugin.Missions.Current.LocalPlayerId ?? 0;
                Runner.Require(player > 0 && TerrainMatches(moat, dug: true, vacancy: true), "the repaired test moat is unavailable or occupied");
                PlaceMapper(eMappers.MAPPER_UNDUGMOAT, moat.X, moat.Y, player);
            }
            foreach (var wait in WaitForTerrain(dug: false)) yield return wait;
            AcceptLog.Info("PAIRED_MOAT_SOIL_RESTORED tiles=9");
        }

        private static IEnumerable<Wait> WaitForTerrain(bool dug)
        {
            RequireMap();
            RequireTerrainAvailable();
            RequireMoat();
            yield return new Until(dug ? "nine dug moat cells" : "restored oasis grass on all nine cells", () =>
            {
                RequireTerrainAvailable();
                lock (Gate()) return TerrainMatches(moat, dug, vacancy: false);
            });
        }

        private static IEnumerable<Wait> ClientCheckpoint(Step step)
        {
            RequireRole(host: true);
            string checkpoint = step.Arg(0);
            Runner.Require(checkpoint == "moat" || checkpoint == "soil", "unknown client checkpoint");
            var path = CheckpointPath(checkpoint);
            yield return new Until("paired checkpoint " + checkpoint, () => { RequireTerrainAvailable(); return File.Exists(path); });
        }

        private static IEnumerable<Wait> Checkpoint(string checkpoint)
        {
            var path = CheckpointPath(checkpoint);
            yield return new Until("paired checkpoint " + checkpoint, () => File.Exists(path));
        }

        private static string CheckpointPath(string checkpoint)
        {
            Runner.Require(Regex.IsMatch(AcceptLog.RunId, "^paired-[a-f0-9]+$"), "invalid paired run label");
            Runner.Require(Regex.IsMatch(checkpoint, "^[A-Za-z0-9_-]{1,48}$"), "invalid paired checkpoint name");
            return Path.Combine(BepInEx.Paths.ConfigPath, "UiAcceptance", AcceptLog.RunId + "-" + checkpoint + ".ok");
        }

        private static void PlaceMapper(eMappers mapper, int x, int y, int player)
        {
            // The public Vanilla mapper path sends Chore 21. The completed and removal
            // variants operate on its normal three-by-three brush in a live MP game.
            int nativeMapper = (int)mapper;
            Runner.Require(EngineInterface.StartMapperItem(nativeMapper) == nativeMapper, "Vanilla declined " + mapper);
            try { EngineInterface.PlaceMapperItem(nativeMapper, x, y, 0, player, true, false, 1); }
            finally { EngineInterface.StartMapperItem(0); }
        }

        private static bool TerrainMatches((int X, int Y) point, bool dug, bool vacancy)
        {
            var tiles = GameTileManagerAPI.Instance;
            var logic = tiles.GetLogicLayer();
            var soil = tiles.GetLogic2Layer();
            var height = tiles.GetHeightLayer();
            var organisms = tiles.GetOrganismLayer();
            var units = tiles.GetChimpLayer();
            var structures = tiles.GetStructureLayer();
            for (int y = point.Y - 1; y <= point.Y + 1; y++)
                for (int x = point.X - 1; x <= point.X + 1; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                    int tile = tiles.GetTileId(x, y);
                    if ((uint)tile >= (uint)logic.Length || (uint)tile >= (uint)soil.Length ||
                        (uint)tile >= (uint)height.Length || (uint)tile >= (uint)organisms.Length ||
                        (uint)tile >= (uint)units.Length || (uint)tile >= (uint)structures.Length) return false;
                    var flags = (TilePropertyFlag)logic[tile];
                    if (vacancy && (units[tile] != 0 || structures[tile] != 0 || organisms[tile] != 0)) return false;
                    if (dug)
                    {
                        if ((flags & TilePropertyFlag.IsMoat) == 0 || soil[tile] == (byte)TileType.OasisGrass) return false;
                    }
                    else
                    {
                        if ((flags & (TilePropertyFlag.IsMoat | TilePropertyFlag.PlannedMoat)) != 0 ||
                            soil[tile] != (byte)TileType.OasisGrass || height[tile] != 8 ||
                            (vacancy && flags != TilePropertyFlag.IsLand)) return false;
                    }
                }
            return true;
        }

        internal static object EngineGateForTest() => Gate();

        private static object Gate()
        {
            if (engineGate == null)
            {
                var field = typeof(EngineInterface).GetField("threadLock", BindingFlags.NonPublic | BindingFlags.Static);
                Runner.Require(field?.FieldType == typeof(object), "engine monitor contract differs");
                engineGate = field.GetValue(null);
                Runner.Require(engineGate != null, "no engine monitor");
            }
            return engineGate;
        }

        private static void RequireMap()
        {
            var mission = UiAcceptancePlugin.Missions?.Current;
            Runner.Require(Runner.Active.Series.StartsWith("paired-resync-", StringComparison.Ordinal) &&
                mission?.Mode.IsRealMultiplayer == true, "the fixture is only valid in the dedicated paired run");
        }

        private static void RequirePauseMap() => Runner.Require(UiAcceptancePlugin.Missions?.Current?.Mode.IsRealMultiplayer == true,
            "the building fixture requires a live multiplayer mission");
    }
}
