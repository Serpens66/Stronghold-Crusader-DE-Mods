using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Savegames;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string StableSaveObserver = "cyclades-stable-save";
        private const string StableSettingsModel = "BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings";
        private const string StableAccessSetting = "AllowAiStablesWithoutAccess";
        private const int RestoredStableSampleTicks = 240;
        private static StableSaveEvidence saveEvidence;

        internal static void RegisterStableAccessSaveChecks()
        {
            Runner.Register("StableSave.Arm", ArmStableSave);
            Runner.Register("StableSave.WaitRule", WaitStableSaveRule);
            Runner.Register("StableSave.ExpectSource", ExpectStableSaveSource);
            Runner.Register("StableSave.ExpectRestored", ExpectStableSaveRestored);
            Runner.Register("StableSave.ExpectRebuilt", ExpectStableSaveRebuilt);
        }

        private static IEnumerable<Wait> ArmStableSave(Step step)
        {
            int player = 0;
            yield return new Until("published Cyclades stall fixture", () => StableLobbySetup(out player));
            HuntSteps.Engine();
            var rebuild = step.Arg(0, "") == "rebuild" ? new StableRebuildEvidence(player) : null;
            rebuild?.Register();
            var evidence = new StableSaveEvidence(player, rebuild);
            Runner.Require(MultiplayerSavePreparation.TryRegisterObserver(UiAcceptancePlugin.Guid, StableSaveObserver,
                evidence.OnPreparation, out string preparationError, replayCurrent: false), preparationError);
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, StableSaveObserver,
                evidence.OnTick, out string tickError), tickError);
            saveEvidence = evidence;
        }

        private static IEnumerable<Wait> WaitStableSaveRule(Step step)
        {
            string value = step.Arg(0);
            Runner.Require(bool.TryParse(value, out bool expected), "expected true or false for the saved stable rule");
            object model = GameSteps.ResolveStatic(StableSettingsModel);
            var rule = model.GetType().GetProperty(StableAccessSetting);
            Runner.Require(rule?.PropertyType == typeof(bool) && rule.CanRead, "the stable access setting is unavailable");
            yield return new Until($"effective stable access rule is {expected}", () => (bool)rule.GetValue(model) == expected);
            AcceptLog.Info($"AI_STABLE_SAVE_RULE value={expected} phase={step.Arg(1)}");
        }

        private static IEnumerable<Wait> ExpectStableSaveSource(Step step)
        {
            var evidence = saveEvidence ?? throw new StepFailure("the original stall observer was not armed");
            yield return new Until("the alive original stall before saving", () => evidence.SourceReady || evidence.Failed);
            evidence.Check();
        }

        private static IEnumerable<Wait> ExpectStableSaveRestored(Step step)
        {
            var evidence = saveEvidence ?? throw new StepFailure("the restored stall observer was not armed");
            yield return new Until("the same alive stall after the authenticated save load and 240 ticks", () => evidence.Restored || evidence.Failed);
            evidence.Check();
        }

        private static IEnumerable<Wait> ExpectStableSaveRebuilt(Step step)
        {
            var evidence = saveEvidence?.Rebuild ?? throw new StepFailure("the stall rebuild observer was not armed");
            yield return new Until("terminal stall loss and a surviving paid replacement", () => evidence.Done);
            evidence.Check();
        }

        private sealed unsafe class StableSaveEvidence
        {
            private readonly int player;
            private uint originalGlobal;
            private long originalSession;
            private string originalDigest;
            private MultiplayerSavePreparationSnapshot nativePreparation;
            private string fault;
            private bool restored;

            internal StableSaveEvidence(int player, StableRebuildEvidence rebuild)
            {
                this.player = player;
                Rebuild = rebuild;
            }
            internal StableRebuildEvidence Rebuild { get; }
            internal bool SourceReady => Volatile.Read(ref originalGlobal) != 0;
            internal bool Restored => Volatile.Read(ref restored);
            internal bool Failed => Volatile.Read(ref fault) != null;
            internal void Check() => Runner.Require(!Failed, Volatile.Read(ref fault));

            internal void OnPreparation(MultiplayerSavePreparationSnapshot snapshot)
            {
                if (snapshot.Phase != MultiplayerSavePreparationPhase.NativeLoading) return;
                string save = Path.GetFileNameWithoutExtension(snapshot.SaveName);
                if (snapshot.HumanPeers.Count != 2 || !string.Equals(save, "SerpAcceptance-" + AcceptLog.RunId, StringComparison.OrdinalIgnoreCase))
                {
                    Volatile.Write(ref fault, "the native preparation did not confirm both humans and this run's MP save");
                    return;
                }
                Volatile.Write(ref nativePreparation, snapshot);
                AcceptLog.Info($"AI_STABLE_SAVE_PREPARATION token={snapshot.OperationId} save={save} peers={snapshot.HumanPeers.Count}");
            }

            internal void OnTick(int tick)
            {
                if (Failed) return;
                if (Restored)
                {
                    Rebuild?.OnTick(tick);
                    return;
                }
                var mission = UiAcceptancePlugin.Missions.Current;
                if (mission == null || Interlocked.Read(ref UiAcceptancePlugin.AnchorSession) != mission.SessionId) return;
                int anchor = Volatile.Read(ref UiAcceptancePlugin.AnchorTick);
                int sampleElapsed = mission.IsSave ? RestoredStableSampleTicks : StableSampleTicks;
                if (!SimulationClock.TryGetElapsedTicks(anchor, tick, out int elapsed) || elapsed != sampleElapsed ||
                    !mission.IsSave && SourceReady) return;
                try
                {
                    Runner.Require(mission.Mode.IsRealMultiplayer, "the stable save check requires genuine multiplayer");
                    lock (HuntSteps.Engine()) Record(mission, anchor, tick);
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private void Record(MissionContext mission, int anchor, int tick)
            {
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(StableX, StableY);
                int id = tiles.GetTileBuildingId(tile);
                Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* stable, out _) && stable != null &&
                    stable->r_AliveState == AliveState.IsAlive && stable->r_GlobalId != 0 && stable->r_PlayerIdOwner == player &&
                    stable->r_BuildingType == eStructs.STRUCT_STABLES && stable->r_TilePositionXBegin == StableX &&
                    stable->r_TilePositionYBegin == StableY, "the observed tile does not hold the alive fixture stall");
                string digest = ReadAdmittedStableDigest(mission.SessionId);
                if (!mission.IsSave)
                {
                    Runner.Require(string.Equals(Path.GetFileName(mission.FilePath), StableMap, StringComparison.OrdinalIgnoreCase),
                        "the original stall is outside the fixed Cyclades map");
                    originalSession = mission.SessionId;
                    originalDigest = digest;
                    Volatile.Write(ref originalGlobal, stable->r_GlobalId);
                    AcceptLog.Info($"AI_STABLE_SAVE_SOURCE tick={tick} ai={player} tile={tile} global={originalGlobal} digest={digest}");
                    return;
                }

                var preparation = Volatile.Read(ref nativePreparation);
                Runner.Require(SourceReady && preparation != null && mission.SessionId != originalSession &&
                    stable->r_GlobalId == originalGlobal && digest == originalDigest,
                    "the restored save did not retain the original stall and its confirmed access rules");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={mission.SessionId} tick={tick} label=cyclades-stable-save " +
                    $"archiveTick={anchor} token={preparation.OperationId} ai={player} tile={tile} global={originalGlobal} digest={digest}");
                Rebuild?.Bind(mission.SessionId, anchor, tile, id, originalGlobal, digest);
                Volatile.Write(ref restored, true);
            }

            private static string ReadAdmittedStableDigest(long session)
            {
                var agreement = GameSteps.Read(typeof(SimulationAgreement), null, "world", BindingFlags.Static);
                Runner.Require(agreement != null, "there is no production simulation agreement");
                var type = agreement.GetType();
                var selection = GameSteps.Read(type, agreement, "AiBuildingAccess", BindingFlags.Instance);
                Runner.Require((long)GameSteps.Read(type, agreement, "Session", BindingFlags.Instance) == session && selection != null &&
                    (bool)GameSteps.Read(type, agreement, "AiBuildingAccessEnabled", BindingFlags.Instance),
                    "the current simulation did not admit its saved stall access rule");
                var selectionType = selection.GetType();
                var low = (ulong)GameSteps.Read(selectionType, selection, "Low", BindingFlags.Instance);
                var high = (ulong)GameSteps.Read(selectionType, selection, "High", BindingFlags.Instance);
                string digest = (string)GameSteps.Read(selectionType, selection, "Digest", BindingFlags.Instance);
                Runner.Require(high == 0 && low == 1UL << (int)eStructs.STRUCT_STABLES && !string.IsNullOrEmpty(digest),
                    "the admitted building-type list is not the fixed stall-only rule");
                return digest;
            }
        }
    }
}
