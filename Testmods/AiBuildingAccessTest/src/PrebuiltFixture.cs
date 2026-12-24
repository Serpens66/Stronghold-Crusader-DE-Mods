using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Automation;
using CrusaderDE;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Path = System.IO.Path;

namespace AiBuildingAccessTest
{
    internal sealed partial class Fixture
    {
        private const string PrebuiltMap = "Cyclades.map";
        private const string PrebuiltMapSha = "DEE5414D79B251BE36CD0B511185177B30BE18891C51FB5BE5EBBF0E24166A56";
        private const string PrebuiltAivName = "DoNothing - Cyclades stable access fixture";
        private const int PrebuiltKeepSlot = 3;
        private const int PrebuiltOwner = 2;
        private const int PrebuiltKeepX = 442, PrebuiltKeepY = 447;
        private const int PrebuiltStableX = 467, PrebuiltStableY = 437;
        private const int FixedUnrotatedSelector = 100;
        private const short StableFrameOffset = 6668;
        private int startupCalls;

        private IEnumerable<AutomationWait> StartCyclades(AutomationRun run)
        {
            yield return AutomationWait.Until("ready frontend before Cyclades fixture", () =>
                run.CurrentMission == null && MainViewModel.viewModelLoaded &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
            string profile = Path.GetDirectoryName(ConfigSettings.GetSavesPath().TrimEnd(Path.DirectorySeparatorChar));
            VerifyFixtureFile(Path.Combine(profile, "CustomLords", FreshLord, FreshLord + ".lordjson"), FreshLordSha);
            VerifyFixtureFile(Path.Combine(profile, "CustomLords", FreshLord, FreshLord + ".aivjson"), FreshAivSha);

            MainViewModel.Instance.ButtonMainMenuFunction("Custom");
            yield return AutomationWait.Until("local skirmish map list", () => MainViewModel.Instance.FRONTMultiplayer?.currentLobby != null &&
                MainViewModel.Instance.FRONTMultiplayer.FindName("MapList") is ListView list && list.ItemsSource != null);
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var room = lobby.currentLobby;
            Require(FRONT_Multiplayer.skirmishGame && !FRONT_Multiplayer.coopGame && room.isHost && room.members.Count == 1,
                "The Cyclades fixture requires the local host alone.");
            var maps = (ListView)lobby.FindName("MapList");
            var map = ((IEnumerable)maps.ItemsSource).OfType<FileRow>().Single(row =>
                string.Equals(Path.GetFileName(row.fileHeader?.filePath), PrebuiltMap, StringComparison.OrdinalIgnoreCase));
            string mapPath = Path.GetFullPath(map.fileHeader.filePath);
            VerifyFixtureFile(mapPath, PrebuiltMapSha);
            maps.SelectedItem = map;
            var selected = typeof(FRONT_Multiplayer).GetField("selectedMPHeader", PrivateInstance);
            Require(selected?.FieldType == typeof(FileHeader), "Selected map metadata unavailable.");
            yield return AutomationWait.Until("Cyclades selected", () =>
                string.Equals((selected.GetValue(lobby) as FileHeader)?.filePath, map.fileHeader.filePath, StringComparison.OrdinalIgnoreCase));

            lobby.SkirmishAIAddClick("98");
            yield return AutomationWait.Until("DoNothing picker", () =>
                lobby.FindName("CustomLordList") is ListView list && list.ItemsSource != null);
            var lords = (ListView)lobby.FindName("CustomLordList");
            lords.SelectedItem = ((IEnumerable)lords.ItemsSource).OfType<FileRow>().Single(row =>
                row.lord?.lordName == FreshLord && !row.lord.workshop);
            lobby.ButtonClicked("AddCustomLord");
            yield return AutomationWait.Until("DoNothing added to Cyclades fixture", () =>
                room.members.Count == 2 && room.members[1].customLordName == FreshLord);
            Require(room.getThisPlayerFromSteamID(room.members[1].id.m_SteamID) == PrebuiltOwner,
                "DoNothing must occupy one-based player ID 2.");

            var setupField = typeof(FRONT_Multiplayer).GetField("MPsetupData", PrivateInstance);
            var update = typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", PrivateInstance, null, new[] { typeof(bool) }, null);
            Require(setupField?.FieldType == typeof(EngineInterface.MultiplayerSetupData) && update?.ReturnType == typeof(void),
                "Skirmish setup metadata unavailable.");
            var setup = (EngineInterface.MultiplayerSetupData)setupField.GetValue(lobby);
            int[] slots = setup.start_keep_location_order;
            Require(slots != null && slots.Length > PrebuiltKeepSlot && GameData.Instance.Keep_Locations[PrebuiltKeepSlot, 0] >= 0,
                "Cyclades does not expose the expected AI keep slot.");
            for (int i = 0; i < slots.Length; ++i) slots[i] = -10;
            slots[0] = 0;
            slots[PrebuiltKeepSlot] = PrebuiltOwner - 1;
            int completedCastles = prebuilt ? 1 : 0;
            setup.advopt_pre_build = completedCastles;
            setup.advanced_skirmish_options = 1;
            setup.peacetime = 60;
            setup.starting_gamespeed = 40;
            setup.autosave = 0;
            update.Invoke(lobby, new object[] { false });
            Require(ReferenceEquals(lobby.currentLobby, room) && setup.start_keep_location_order[0] == 0 &&
                setup.start_keep_location_order[PrebuiltKeepSlot] == PrebuiltOwner - 1 &&
                setup.advopt_pre_build == completedCastles && setup.advanced_skirmish_options == 1,
                "The lobby did not retain the fixed Cyclades setup.");

            var info = lobby.AIVs[PrebuiltOwner - 1];
            Require(info != null && !info.builtIn && !info.community && !info.historical &&
                info.lordConfig != null && info.aivs.Count == 1,
                "The loaded DoNothing plan is not the expected single local AIV.");
            var originalAivs = info.aivs;
            int originalRotation = info.rotation;
            var fixtureAiv = prebuilt ? CreatePrebuiltAiv(originalAivs[0]) : originalAivs[0];
            // StartSkirmishGame writes preferredAIVs[i] = -1 - AIVs[i].rotation immediately
            // before encoding setup. Native selector 100 fixes variant 0 and native rotation 0.
            info.rotation = -1 - FixedUnrotatedSelector;
            if (prebuilt) info.aivs = new List<CustomisationFileManager.CustomAIV> { fixtureAiv };
            playerId = PrebuiltOwner;
            targetX = PrebuiltStableX;
            targetY = PrebuiltStableY;
            keepX = PrebuiltKeepX;
            keepY = PrebuiltKeepY;
            if (prebuilt) Volatile.Write(ref armed, 1);
            Info($"CYCLADES_LOBBY map={mapPath} aiSlot={PrebuiltKeepSlot} player={playerId} selector={FixedUnrotatedSelector} " +
                $"aiv={fixtureAiv.checksum:X16} completedCastles={completedCastles}");
            try
            {
                lobby.ButtonClicked("Play");
                yield return AutomationWait.Until("new local Cyclades mission", () => run.CurrentMission != null &&
                    !run.CurrentMission.IsSave && run.CurrentMission.Mode.IsSingleplayerSkirmish &&
                    !string.IsNullOrEmpty(run.CurrentMission.FilePath) &&
                    string.Equals(Path.GetFullPath(run.CurrentMission.FilePath), mapPath, StringComparison.OrdinalIgnoreCase));
                var launched = MainViewModel.Instance.HUDIngameMenu.restartSkirmishMapInfo?.MPsetupData;
                Require(launched != null && launched.advopt_pre_build == completedCastles &&
                    launched.preferredAIVs[PrebuiltOwner - 1] == FixedUnrotatedSelector,
                    "The encoded startup did not retain the Cyclades fixture options.");
            }
            finally
            {
                Stop();
                info.aivs = originalAivs;
                info.rotation = originalRotation;
            }
        }

        private static CustomisationFileManager.CustomAIV CreatePrebuiltAiv(CustomisationFileManager.CustomAIV original)
        {
            // Preserve the known DoNothing startup plan and insert the single-tile stall before its misc section.
            // The importer flips raster Y, so raw (68,66) is world (+25,-10) from raw Keep (43,56).
            short[] source = original.data;
            int frameCountIndex = 2 + source[1];
            int frameCount = source[frameCountIndex];
            int next = frameCountIndex + 1;
            for (int i = 0; i < frameCount; ++i)
            {
                short mapper = source[next++];
                next += mapper < 0 ? 1 + source[next] : 1;
            }
            var data = new short[source.Length + 2];
            Array.Copy(source, data, next);
            data[frameCountIndex] = checked((short)(frameCount + 1));
            data[next] = (short)eMappers.MAPPER_STABLES;
            data[next + 1] = StableFrameOffset;
            Array.Copy(source, next, data, next + 2, source.Length - next);
            return new CustomisationFileManager.CustomAIV
            {
                lordType = original.lordType,
                AIVName = PrebuiltAivName,
                data = data,
                checksum = ((ulong)EngineInterface.crc(Encoding.UTF8.GetBytes(PrebuiltAivName)) << 32) | EngineInterface.crc(data)
            };
        }

        private unsafe IAivBuildStepInvocation TryBeginPrebuilt(AivBuildStepContext context)
        {
            if (Volatile.Read(ref armed) == 0 || context.FreeOrForced != 1) return null;
            int seen = Interlocked.Increment(ref startupCalls);
            if (seen <= 16)
                Info($"PREBUILD_FRAME player={context.PlayerId} frame={context.FrameIndex} restricted={context.RestrictedMode} {DescribePrebuildFrame(context.PlayerId, context.FrameIndex)}");
            if (context.PlayerId != playerId || context.RestrictedMode != 0) return null;
            try
            {
                var aiv = GameAIVManagerAPI.Instance;
                if (!aiv.TryGetVillageSlotByPlayerId(playerId, out int villageSlot) ||
                    !aiv.TryGetBuildStep(villageSlot, context.FrameIndex, out AivBuildStep* frame) ||
                    frame == null || frame->BuildingType != eMappers.MAPPER_STABLES)
                    return null;
                Require(aiv.TryGetVillageByPlayerId(playerId, out AivVillageState* village) && village != null,
                    "The completed-castle AIV village was unavailable.");
                Require(village->SelectedVariantIndex == 0 && village->Rotation == AivRotation.South &&
                    frame->State == AivBuildStepState.Pending && frame->RebuildDelay == 0,
                    "Unexpected start AIV selection, rotation or stall frame state.");
                frameIndex = context.FrameIndex;
                int tile = CheckFootprint(*frame);
                var players = GamePlayerManagerAPI.Instance;
                Require(players.TryGetPlayerResourcesById(playerId, out GamePlayerResources* resources) && resources != null,
                    "Prebuilt DoNothing has no player resources.");
                ReadDisconnectedRoute(tile, out int source, out int target);
                return new Attempt(this, tile, source, target, players.GetPlayerGold(playerId), ReadPlanks());
            }
            catch (Exception error)
            {
                Finish(new Attempt(this, 0, 0, 0, 0, 0) { Error = error.Message });
                return null;
            }
        }

        private static unsafe string DescribePrebuildFrame(int owner, int index)
        {
            var aiv = GameAIVManagerAPI.Instance;
            if (!aiv.TryGetVillageByPlayerId(owner, out AivVillageState* village) || village == null ||
                !aiv.TryGetVillageSlotByPlayerId(owner, out int slot) ||
                !aiv.TryGetBuildStep(slot, index, out AivBuildStep* frame) || frame == null)
                return "village or frame unavailable";
            return $"slot={slot} variant={village->SelectedVariantIndex} rotation={village->Rotation} layout={village->LayoutSelectionState} " +
                $"maximumFrame={village->MaximumBuildStep} keep=({village->KeepX},{village->KeepY}) " +
                $"mapper={frame->BuildingType} state={frame->State} mapAnchor={frame->MapTileIdOrBufferIndex}";
        }

        private unsafe int ReadCycladesKeepComponent()
        {
            var players = GamePlayerManagerAPI.Instance;
            int keepId = players.GetPlayerKeepId(playerId);
            if (!BuildingAccess.TryGetById(keepId, out GameBuilding* keep, out _))
                throw new InvalidOperationException($"No Cyclades keep resolved for player {playerId}. Building ID was {keepId}.");
            Require(keep->r_TilePositionXBegin == keepX && keep->r_TilePositionYBegin == keepY,
                $"Cyclades keep is at ({keep->r_TilePositionXBegin},{keep->r_TilePositionYBegin}), expected ({keepX},{keepY}).");
            if (!players.TryGetPlayerResourcesById(playerId, out GamePlayerResources* resources) || resources == null)
                throw new InvalidOperationException("The Cyclades player has no keep access reference.");
            return GamePathingManagerAPI.Instance.GetPathComponentIdByTileId((int)resources->r_KeepTileId);
        }

        private IEnumerable<AutomationWait> VerifyPrebuilt(AutomationRun run)
        {
            Attempt attempt = Volatile.Read(ref result);
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            yield return WaitForFreshGameplay(run);
            if (attempt == null)
            {
                foreach (AutomationWait wait in run.SetPause(mission, true)) yield return wait;
                string details = run.InSimulation(mission, () =>
                    string.Join(" | ", Enumerable.Range(0, 10).Select(index => DescribePrebuildFrame(playerId, index))));
                throw new InvalidOperationException($"No completed-castle stall attempt recorded. Startup frames observed={startupCalls}. {details}.");
            }
            Require(attempt.Error == null, attempt.Error);
            Require(attempt.Succeeded == enabled, "Unexpected completed-castle outcome: " + attempt);
            Info($"PREBUILD enabled={enabled} {attempt}");
            foreach (AutomationWait wait in VerifySurvivalAndProduction(run, attempt)) yield return wait;
            Info($"VERDICT enabled={enabled} completedCastles=true frame={frameIndex} buildingGlobal={attempt.BuildingGlobal}");
        }
    }
}
