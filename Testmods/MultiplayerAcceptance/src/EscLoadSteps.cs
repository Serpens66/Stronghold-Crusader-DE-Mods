using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Threading;
using CrusaderDE;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string EscVeto = "MP ESC acceptance veto";
        private static ulong escLobby;

        private static bool EscLobbyReady(bool host)
        {
            var active = Platform_Multiplayer.Instance?.activeLobby;
            return active != null && active.isHost == host && ReferenceEquals(active, Lobby?.currentLobby) &&
                MainViewModel.Instance.Show_MultiplayerSetup && HumanMembers() == 2;
        }

        // Use a private store while the handoff runs. Even an unexpected RememberMap/Sort
        // call can then touch only a fresh test file, never the player's preferences.
        private static IEnumerable<Wait> EscLoad(Step step)
        {
            bool host = step.Arg(0) == "host";
            var workshop = MapFileManager.Instance.GetMultiplayerMaps(0, true, 2, false, false, true);
            bool hasWorkshopMap = workshop.Exists(h => string.Equals(h.fileName, "Battle Royale", StringComparison.OrdinalIgnoreCase));
            AcceptLog.Info("ESC_WORKSHOP host=" + host + " BattleRoyale=" + hasWorkshopMap);
            int ready = 0;
            Runner.Require(APIShared.Lobby.LobbyActionEvents.TryRegisterObserver("MultiplayerAcceptance", "esc-ready", action =>
            {
                if (action.Command == "Ready" || action.Command == "ReadyLock") ready++;
            }, out string reason), reason);
            if (!host || step.Arg(2, "") == "")
            {
                foreach (var wait in EscReturn(step)) yield return wait;
            }
            else
            {
                var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos["BugfixesAndQoL_Serp"].Instance;
                var hook = EscMember(EscMember(plugin, "runtime"), "mapOriginSortHook");
                Runner.Require((bool)EscMember(hook, "IsActive"), "map memory disabled");
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var field = hook.GetType().GetField("lobbyMapSelectionStore", flags);
                object original = field.GetValue(hook);
                string target = Path.Combine(Path.GetTempPath(), "esc-" + Guid.NewGuid().ToString("N") + ".json");
                string mapPath = Path.GetFullPath(Path.Combine(BepInEx.Paths.GameRootPath, "..", "..", "workshop",
                    "content", "3024040", step.Arg(2), step.Arg(3)));
                Runner.Require(File.Exists(mapPath), "missing Workshop fixture " + mapPath);
                object store = Activator.CreateInstance(field.FieldType, flags, null,
                    new object[] { FrameworkPlugin.Log, target, null }, null);
                object snapshot = EscMember(store, "current");
                var property = snapshot.GetType().GetProperty("Map", flags);
                var factory = field.FieldType.Assembly.GetType("BugfixesAndQoL.LobbyMapSelectionPolicy")
                    .GetMethod("CreateIdentity", BindingFlags.NonPublic | BindingFlags.Static);
                var identity = factory.Invoke(null, new object[] { false, false, true, mapPath, Path.GetFileNameWithoutExtension(mapPath) });
                property.SetValue(snapshot, identity);
                field.SetValue(hook, store);
                try
                {
                    foreach (var wait in EscReturn(step)) yield return wait;
                    Runner.Require(identity != null && ReferenceEquals(property.GetValue(snapshot), identity),
                        "the loading lobby replaced the remembered Workshop map");
                    var header = (FileHeader)EscMember(Lobby, "selectedMPHeader");
                    Runner.Require(header != null && header.builtinMap && string.Equals(header.fileName, "Close Encounters", StringComparison.OrdinalIgnoreCase), "expected a built-in map in the replacement lobby");
                    AcceptLog.Info("ESC_MEMORY intact=" + mapPath + " selected=" + header.fileName);
                }
                finally
                {
                    field.SetValue(hook, original);
                    if (File.Exists(target)) File.Delete(target);
                }
            }
            Runner.Require(ready == 0, "unexpected Ready action in the replacement lobby");
            AcceptLog.Info("ESC_READY actions=" + ready);
        }

        private static object EscMember(object owner, string key) =>
            GameSteps.Read(owner.GetType(), owner, key, BindingFlags.Instance);

        // Neither peer navigates to a lobby or presses Ready after the original mission.
        private static IEnumerable<Wait> EscReturn(Step step)
        {
            bool host = step.Arg(0) == "host";
            bool cancel = step.Arg(1) == "cancel";
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.IsHost == host &&
                mission.Mode.RealNetworkGameMembers == 2 && !mission.IsSave, "expected the initial two-player mission");
            var view = MainViewModel.Instance;
            if (host)
            {
                view.HUDmain.InGameOptions(null, null);
                Noesis.Button load = null;
                yield return new Until("enabled ESC Load button", () => view.Show_HUD_IngameMenu &&
                    (load = view.HUDIngameMenu.FindName("ButtonLoad") as Noesis.Button)?.IsVisible == true &&
                    load.IsEnabled && load.Command != null);
                load.Command.Execute(load.CommandParameter);
                yield return new Until("group return confirmation", GameSteps.ConfirmationVisible);
                view.ButtonConfirmationCommand.Execute("1");
            }
            yield return new Until("automatic group return", () =>
                !Director.instance.MultiplayerGame && !Director.instance.SimRunning && EscLobbyReady(host));
            escLobby = Lobby.currentLobby.id.m_SteamID;
            Runner.Require(escLobby != 0, "missing replacement lobby ID");
            yield return new Until("published Close Encounters", () => string.Equals(Lobby.currentLobby?.mapFileName, "Close Encounters", StringComparison.OrdinalIgnoreCase));
            AcceptLog.Info("ESC_RETURN host=" + host + " lobby=" + escLobby);
            if (host)
            {
                yield return new Until("automatic MP requester", () =>
                    view.Show_HUD_LoadSaveRequesterMP && view.HUDLoadSaveRequester?.IsVisible == true);
                if (cancel)
                {
                    view.HUDLoadSaveRequester.ButtonClicked(2, false);
                    yield return new Until("requester cancelled", () => !view.Show_HUD_LoadSaveRequesterMP);
                    yield return new Delay(1500);
                }
                else
                {
                    // Only veto a prepared host load. Leave the second request untouched.
                    bool armed = true;
                    int vetoes = 0;
                    Runner.Require(APIShared.Lobby.LobbyLaunchGuards.TryRegister("MultiplayerAcceptance", "esc-reject-once", context =>
                    {
                        if (!armed || context.Command != "HostLoadGame") return null;
                        armed = false;
                        vetoes++;
                        return EscVeto;
                    }, out string reason, int.MinValue), reason);
                    try
                    {
                        foreach (var wait in SelectSavedSettings(RunSaveName(), true)) yield return wait;
                        yield return new Until("host save rejected", () => vetoes == 1 && GameSteps.ConfirmationVisible());
                    }
                    finally { armed = false; }
                }
            }
            if (!cancel)
            {
                yield return new Until("known save rejection popup", () =>
                    GameSteps.ConfirmationVisible() && view.ConfirmationMessage?.Contains(EscVeto) == true);
                view.ButtonConfirmationCommand.Execute("1");
                yield return new Until("dismissed rejection", () => !GameSteps.ConfirmationVisible());
            }
            Runner.Require(Interlocked.Read(ref FrameworkPlugin.StartedSession) == mission.SessionId, "unexpected new mission before retry");
            CheckEscLobby(host);
            AcceptLog.Info("ESC_" + (cancel ? "CANCEL" : "VETO") + " host=" + host + " lobby=" + escLobby);
        }

        private static void CheckEscLobby(bool host)
        {
            Runner.Require(EscLobbyReady(host) && Lobby.currentLobby.id.m_SteamID == escLobby &&
                !MainViewModel.Instance.Show_HUD_LoadSaveRequesterMP && !Director.instance.MultiplayerGame && !Director.instance.SimRunning,
                "expected the same replacement lobby without a requester or a started mission");
        }
    }
}
