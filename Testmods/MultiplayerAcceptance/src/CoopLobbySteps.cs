using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using APIShared.GameModes;
using CrusaderDE;
using SHCDESE.API;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private static int coopAivSlot = -1;

        private static void RegisterCoop()
        {
            Runner.Register("Coop.HostAndCustomize", HostAndCustomizeCoop);
            Runner.Register("Coop.SelectAivCandidates", SelectCoopAivCandidates);
            Runner.Register("Coop.ExpectSetup", ExpectCoopSetup);
            Runner.Register("Coop.ExpectMission", ExpectCoopMission);
            Runner.Register("Coop.ReturnLobby", ReturnCoopLobby);
            Runner.Register("Coop.ExpectReload", s => GameSteps.Do(() =>
            {
                var ctx = FrameworkPlugin.LastContext;
                Runner.Require(ctx?.IsSave == true && ctx.Mode.Kind == GameModeKind.CoopTrail &&
                    ctx.Mode.IsRealMultiplayer && ctx.Mode.RealNetworkGameMembers == 2 &&
                    ctx.Mode.CustomizedMissionId == s.Int(0), "expected restored Coop Trail mission " + s.Int(0));
                AcceptLog.Info("COOP_RELOAD map=" + ctx.MapName + " " + ctx.Mode.ToDiagnosticString());
            }));
            Runner.Register("Coop.WaitPartnerLeft", _ => new Wait[] {
                new Until("departed partner no longer in the host lobby", () =>
                    Lobby?.currentLobby == null || Lobby.currentLobby.isHost && HumanMembers() == 1)
            });
            Runner.Register("Coop.HostExtendedData", HostExtendedDataCoop);
            Runner.Register("Coop.RejectStart", RejectCoopStart);
            Runner.Register("Coop.Rejoin", RejoinCoop);
            Runner.Register("Coop.ExpectNoLaunch", ExpectNoCoopLaunch);
            Runner.Register("Coop.WaitPackageReady", WaitPackageReady);
            Runner.Register("Coop.ExpectExtendedDataMission", ExpectExtendedDataCoopMission);
            RegisterCoopContinuation();
        }

        private static IEnumerable<Wait> ReturnCoopLobby(Step step)
        {
            yield return new Until("host returned to the native Coop lobby", () =>
                FRONT_Multiplayer.coopGame && Lobby?.currentLobby?.isHost == true &&
                (MainViewModel.Instance.Show_CoopHostInvitePane || MainViewModel.Instance.Show_CoopHostJoinedPane));
            AcceptLog.Info("MP_HOST lobby=" + Lobby.currentLobby.id.m_SteamID + " run=" + AcceptLog.RunId);
        }

        private static IEnumerable<Wait> HostAndCustomizeCoop(Step step)
        {
            yield return new Until("main menu", GameSteps.MenuReady);
            foreach (Wait wait in OpenAndCustomizeCoop(MainViewModel.Instance, step.Int(0))) yield return wait;
        }

        private static IEnumerable<Wait> OpenAndCustomizeCoop(MainViewModel view, int mission)
        {
            view.ButtonMainMenuFunction("Coops");
            view.ButtonMainMenuFunction("Coop");
            yield return new Until("private Coop host lobby", () => FRONT_Multiplayer.coopGame &&
                Lobby?.currentLobby?.isHost == true && view.Show_CoopHostInvitePane);
            AcceptLog.Info("MP_HOST lobby=" + Lobby.currentLobby.id.m_SteamID + " run=" + AcceptLog.RunId);
            yield return new Until("two humans in the Coop lobby", () => Lobby?.currentLobby?.isHost == true &&
                view.Show_CoopHostJoinedPane && HumanMembers() == 2);
            view.TrailCampaignMenuCommandFunction(mission.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Noesis.FrameworkElement customize = null;
            yield return new Until("Coop Customize button", () =>
                (customize = GameXAMLManagerAPI.Instance.FindGlobalElement("SharedTrailCustomize"))?.IsVisible == true);
            foreach (Wait wait in InputSteps.ClickElement(customize, "SharedTrailCustomize")) yield return wait;
            yield return new Until("customized Coop setup", () => LobbyReady() && view.Show_MultiplayerSetup);
        }

        private static int FirstCoopAiSlot()
        {
            return Lobby.currentLobby.members.Where(member => member != null && !member.dummyToBeKicked && !IsHuman(member))
                .Select(member => Lobby.currentLobby.getThisPlayerFromSteamID(member.GetSteamID()) - 1)
                .Where(slot => slot >= 0 && slot < Lobby.AIVs.Length).DefaultIfEmpty(-1).Min();
        }

        private static FRONT_Multiplayer.MPAIVInfo ReadCoopAivSelection(int slot, ref string lastEncoded,
            FRONT_Multiplayer.MPAIVInfo previous)
        {
            var lobby = Lobby.currentLobby;
            if (lobby.isHost) return Lobby.AIVs[slot];

            // The client receives the primary candidate in Steam lobby data. Its frontend AIV
            // array contains the mission defaults and does not represent that transmitted choice.
            var encoded = GameSteps.Read(typeof(Platform_Multiplayer.MPLobby), lobby,
                "AIVDataPlayer" + (slot + 1), BindingFlags.Instance) as string ?? string.Empty;
            if (string.Equals(lastEncoded, encoded, StringComparison.Ordinal)) return previous;
            var received = new FRONT_Multiplayer.MPAIVInfo();
            received.decode(encoded);
            lastEncoded = encoded;
            return received;
        }

        private static IEnumerable<Wait> SelectCoopAivCandidates(Step step)
        {
            int count = step.Int(0);
            Runner.Require(LobbyReady() && Lobby.currentLobby.isHost && FRONT_Multiplayer.coopGame,
                "AIV selection requires the customized Coop host lobby.");
            int slot = FirstCoopAiSlot();
            Runner.Require(slot >= 0, "The Coop mission has no existing AI slot.");
            var info = Lobby.AIVs[slot];
            FRONT_Multiplayer_AISettings.Show(slot + 1, info, true);
            yield return new Until("AIV settings", () => MainViewModel.Instance.Show_MPAISettings);
            var dialog = FRONT_Multiplayer_AISettings.Instance;
            dialog.ButtonClicked("User");
            dialog.ButtonClicked("Clear_Selected");
            var list = dialog.FindName("AIVList") as Noesis.ListView;
            Runner.Require(list != null, "The AIV picker is unavailable.");
            var candidates = list.Items.Cast<object>().OfType<FileRow>()
                .Where(row => row.aiv?.data?.Length > 0 && !row.aiv.builtIn && !row.aiv.workshop)
                .OrderBy(row => row.aiv.AIVName, StringComparer.Ordinal).ThenBy(row => row.aiv.checksum)
                .GroupBy(row => row.aiv.checksum).Take(count).Select(rows => rows.First().aiv).ToArray();
            Runner.Require(candidates.Length == count, "The first Coop AI does not have enough distinct local AIV files.");
            foreach (var candidate in candidates)
            {
                list.SelectedItem = list.Items.Cast<object>().OfType<FileRow>()
                    .Single(row => row.aiv?.checksum == candidate.checksum);
                dialog.ButtonClicked("Add_Selected");
            }
            Runner.Require(info.aivs.Select(aiv => aiv.checksum).SequenceEqual(candidates.Select(aiv => aiv.checksum)),
                "The AIV picker did not retain the selected candidates in order.");
            AcceptLog.Info("COOP_SELECTED_AIVS slot=" + (slot + 1) + " lordType=" + info.lordType +
                " files=" + string.Join(" | ", candidates.Select(aiv => aiv.AIVName + "=" + aiv.checksum)));
            dialog.ButtonClicked("Back");
        }

        private static IEnumerable<Wait> ExpectCoopSetup(Step step)
        {
            int minimum = step.Int(0);
            int mission = step.Int(1);
            FRONT_Multiplayer.MPAIVInfo selected = null;
            string lastEncoded = null;
            var nextCheck = DateTime.MinValue;
            yield return new Until("matching Coop mission, Lord and settings", () =>
            {
                if (DateTime.UtcNow < nextCheck) return false;
                nextCheck = DateTime.UtcNow.AddMilliseconds(250);
                if (!LobbyReady() || !FRONT_Multiplayer.coopGame || Lobby.currentLobby.coopTrailID != 0 ||
                    Lobby.currentLobby.coopSelectedMission != mission || Lobby.AIVs == null)
                    return false;
                var setup = GameSteps.Read(typeof(FRONT_Multiplayer), Lobby, "MPsetupData", BindingFlags.Instance)
                    as EngineInterface.MultiplayerSetupData;
                if (setup?.allow_autotrading != 0) return false;
                coopAivSlot = FirstCoopAiSlot();
                if (coopAivSlot < 0) return false;
                selected = ReadCoopAivSelection(coopAivSlot, ref lastEncoded, selected);
                return selected != null && !selected.builtIn && !selected.community && !selected.historical && selected.aivs.Count >= minimum;
            });
            AcceptLog.Info("COOP_SETUP trail=1 mission=" + mission + " autoTrade=off slot=" + (coopAivSlot + 1) +
                " lordType=" + selected.lordType + " primaryAiv=" + selected.aivs[0].checksum + " candidates=" + selected.aivs.Count);
        }

        private static IEnumerable<Wait> ExpectCoopMission(Step step)
        {
            int mission = step.Int(0);
            int minimum = step.Int(1);
            var context = FrameworkPlugin.LastContext;
            Runner.Require(context != null && context.Mode.Kind == GameModeKind.CoopTrail &&
                context.Mode.IsRealMultiplayer && context.Mode.RealNetworkGameMembers == 2 &&
                context.Mode.CustomizedMissionId == mission && !context.IsSave,
                "Expected exactly two human players in the selected customized Coop mission.");
            Runner.Require(coopAivSlot >= 0, "The test Lord's lobby slot was not verified.");
            int count = GameAIVManagerAPI.Instance.GetImportedAIVVariantCount(coopAivSlot);
            Runner.Require(count >= minimum, "Expected at least " + minimum + " imported AIV candidates, observed " + count);
            AcceptLog.Info("COOP_MISSION mission=" + mission + " map=" + context.MapName + " slot=" + (coopAivSlot + 1) +
                " importedCandidates=" + count + " mode=" + context.Mode.ToDiagnosticString());
            yield break;
        }
    }
}
