using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CrusaderDE;
using SHCDESE.API;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private static Platform_Multiplayer.MPLobby rejoinRoom;
        private static ulong rejoinPeer;
        private static string approvedAivHash;

        // A second Play with identical AIV bytes must distinguish a rejoin from a double click.
        private static IEnumerable<Wait> RejoinCoop(Step step)
        {
            var platform = Platform_Multiplayer.Instance;
            var room = platform.activeLobby;
            switch (step.Arg(0))
            {
                case "normalize":
                    // The initial picker may still contain the Rat placeholder. Use the actual
                    // mission Lord before opening the same two-file picker on either attempt.
                    int slot = FirstCoopAiSlot();
                    Runner.Require(slot >= 0 && room.isHost, "expected a Coop AI on the host");
                    var ai = room.GetLobbyMemberFromThis_PlayerID(slot + 1);
                    Runner.Require(ai != null && !IsHuman(ai), "invalid mission AI");
                    Lobby.AIVs[slot].Init(ai.GetLordType(), "");
                    break;
                case "remember":
                    rejoinRoom = room;
                    rejoinPeer = room.members.Single(m => IsHuman(m) && !m.dummyToBeKicked && !m.IsSelf()).id.m_SteamID;
                    approvedAivHash = null;
                    Runner.Require(rejoinPeer != 0, "missing partner");
                    break;
                case "late":
                    // The launch guards inspect the real file first. Withhold its in-memory path
                    // only while the host awaits the remote ACK. No map file is modified.
                    Runner.Require(room.isHost && ReferenceEquals(room, rejoinRoom), "wrong host lobby");
                    var header = MapFileManager.Instance.GetHeaderFromFileNameMP(room.mapFileName, int.Parse(room.crc));
                    string path = header.filePath;
                    Runner.Require(System.IO.File.Exists(path), "host map path missing");
                    string missing = path + ".missing-rejoin-fixture";
                    Runner.Require(!System.IO.File.Exists(missing), "fixture path already exists");
                    Lobby.ButtonClicked("Play");
                    try
                    {
                        header.filePath = missing;
                        yield return new Until("approved AIV handoff", () =>
                            !string.IsNullOrEmpty((string)ReadRejoin(AivRuntime(), "activeManifestHash")) &&
                            !(bool)ReadRejoin(AivRuntime(), "transferInProgress"));
                    }
                    finally { header.filePath = path; }
                    approvedAivHash = (string)ReadRejoin(AivRuntime(), "activeManifestHash");
                    Runner.Require(!string.IsNullOrEmpty(approvedAivHash) && string.IsNullOrEmpty(room.startGame) &&
                        LobbyReady(), "missing approval or unexpected launch");
                    AcceptLog.Info("REJOIN approved hash=" + approvedAivHash);
                    break;
                case "leave":
                    Runner.Require(!room.isHost && ReferenceEquals(room, rejoinRoom), "wrong client lobby");
                    Lobby.ButtonClicked("Back");
                    yield return new Until("leave confirmation", () => GameSteps.ConfirmationVisible() || platform.activeLobby == null);
                    if (GameSteps.ConfirmationVisible()) MainViewModel.Instance.ButtonConfirmationCommand.Execute("1");
                    yield return new Until("client left Steam lobby", () => platform.activeLobby == null);
                    break;
                case "alone":
                    Runner.Require(room != null && room.isHost && ReferenceEquals(room, rejoinRoom) &&
                        HumanMembers() == 1, "original host lobby did not survive the departure");
                    AcceptLog.Info("MP_HOST lobby=" + room.id.m_SteamID + " run=" + AcceptLog.RunId);
                    break;
                case "returned":
                    yield return new Until("original partner and customized setup", () =>
                        room != null && ReferenceEquals(room, platform.activeLobby) && room.id == rejoinRoom.id &&
                        room.isHost == rejoinRoom.isHost && room.isHost == ReferenceEquals(room, rejoinRoom) && MainViewModel.Instance.Show_MultiplayerSetup &&
                        room.members.Any(m => IsHuman(m) && !m.IsSelf() && !m.dummyToBeKicked && m.id.m_SteamID == rejoinPeer));
                    break;
                case "bank":
                    VerifyRejoinedAivs();
                    yield break;
                default: throw new StepFailure("unknown Coop rejoin step");
            }
            AcceptLog.Info("REJOIN " + step.Arg(0) + " lobby=" + platform.activeLobby?.id.m_SteamID +
                " humans=" + platform.activeLobby?.CountHumanPlayers());
        }

        private static object ReadRejoin(object owner, string key) =>
            GameSteps.Read(owner.GetType(), owner, key, BindingFlags.Instance);

        private static object AivRuntime() => ReadRejoin(ReadRejoin(
            BepInEx.Bootstrap.Chainloader.PluginInfos["BugfixesAndQoL_Serp"].Instance, "runtime"), "MultiplayerAivSyncUi");

        private static unsafe void VerifyRejoinedAivs()
        {
            var bytes = (byte[])ReadRejoin(ReadRejoin(AivRuntime(), "missionManifest"), "payload");
            Runner.Require(bytes != null, "missing approved AIV list");
            if (approvedAivHash != null)
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    Runner.Require(approvedAivHash == BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""),
                        "AIV manifest changed between attempts");
            }
            var decoder = GameSteps.FindType("BugfixesAndQoL.MultiplayerAivSyncProtocol")
                .GetMethod("Decode", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var manifest = decoder.Invoke(null, new object[] { bytes });
            var slots = (IEnumerable)ReadRejoin(manifest, "Slots");
            var selected = slots.Cast<object>().Single(s => (int)ReadRejoin(s, "PlayerId") == coopAivSlot + 1);
            var files = ((IEnumerable)ReadRejoin(selected, "Candidates")).Cast<object>().ToArray();
            Runner.Require(files.Length == 2, "expected both AIV files");
            for (int i = 0; i < files.Length; i++)
            {
                var expected = (short[])ReadRejoin(files[i], "Data");
                Runner.Require(GameAIVManagerAPI.Instance.TryGetImportedAIVVariant(coopAivSlot, i, out short* native) &&
                    native != null && new ReadOnlySpan<short>(native, expected.Length).SequenceEqual(expected),
                    "AIV import mismatch in variant " + i);
                AcceptLog.Info("REJOIN verified variant=" + i + " checksum=" + ReadRejoin(files[i], "Checksum") +
                    " words=" + expected.Length);
            }
        }
    }
}
