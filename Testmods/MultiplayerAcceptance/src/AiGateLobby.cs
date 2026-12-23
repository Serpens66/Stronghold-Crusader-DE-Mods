using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using APIShared.Multiplayer;
using APIShared.Simulation;
using CrusaderDE;
using R3;
using RedBird.Core.Memory;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        internal static IEnumerable<Wait> ConfigureAiGateCapture(Step step)
        {
            yield return new Until("host lobby with two humans", () => LobbyReady() &&
                Lobby.currentLobby.isHost && HumanMembers() == 2);
            var room = Lobby.currentLobby;
            Runner.Require(room.CountAIPlayers() == 0, "AI gate fixture needs an empty AI roster");
            const int stockSaladin = (int)AILords.SK_SALADIN - 1;
            Lobby.SkirmishAIAddClick(stockSaladin.ToString(CultureInfo.InvariantCulture));
            yield return new Until("stock Saladin joined", () => room.CountAIPlayers() == 1);
            Runner.Require(Lobby.AIVs[2]?.lordType == stockSaladin, "Saladin must occupy the third player slot");
            Lobby.AIVs[2].rotation = -101;
            AutoSendDeliverySteps.AllyHumansAgainstAi();

            Lobby.ButtonClicked("Setup");
            yield return new Delay(250);
            var draft = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPTEMPsetupData", BindingFlags.Instance);
            Runner.Require(draft != null && MainViewModel.Instance.Show_MPPeacetime, "the test needs advanced lobby options");
            if (draft.advopt_pre_build != 0) Lobby.ButtonClicked("Settings_PreBuild");
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_Peacetime_Slider.Value = 0;
            draft.advanced_skirmish_options = 1;
            draft.autosave = 0;
            Lobby.ButtonClicked("ApplySettings");
            var committed = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPsetupData", BindingFlags.Instance);
            Runner.Require(committed?.advopt_pre_build == 0 && committed.peacetime == 0 && committed.autosave == 0,
                "the lobby did not retain the fixture start settings");
        }
    }

}
