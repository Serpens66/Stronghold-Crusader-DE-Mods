using System;
using System.Collections.Generic;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Simulation;
using CrusaderDE;

namespace UiAcceptance
{
    // One four-byte divergence among 135 MiB of matching state, then a second
    // repair where every large record differs. No writes to the native world.
    internal static class LargeRepairProbe
    {
        private const int Size = 15 * 1024 * 1024;
        private static bool client, leave;
        private static int token, starts, commits, prepared, finished, phase, completedTick;
        private static volatile string failure;
        private static volatile bool done;
        private static byte[] payload;

        internal static void Install(bool isClient, bool exit)
        {
            client = isClient;
            leave = exit;
            Runner.Register("Paired.LargeRepair", Verify);
            SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += _ => Register();
        }

        private static void Register()
        {
            payload = new byte[Size];
            byte[] Token() => BitConverter.GetBytes(token);
            if (!MultiplayerResync.TryRegister(UiAcceptancePlugin.Guid, "large-token", 1, 4, Token,
                bytes => BitConverter.ToInt32(bytes.ToArray(), 0), v => token = v, out string reason,
                started: () => { starts++; prepared = 0; }, completed: Completed,
                checkpoint: Token, automatic: true))
            { failure = reason; return; }
            for (int i = 0; i < 9; i++)
            {
                if (!MultiplayerResync.TryRegister(UiAcceptancePlugin.Guid, "large-" + i, 1, Size,
                    () => payload, Prepare, Commit, out reason, captureAtStart: i < 5))
                { failure = reason; return; }
            }
            if (!SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "large-tick", Tick, out reason))
                failure = reason;
        }

        private static int Prepare(ReadOnlyMemory<byte> data)
        {
            if (data.Length != Size || data.Span[0] != 0 || data.Span[Size - 1] != 0)
                throw new InvalidOperationException("Bad large record");
            return ++prepared;
        }

        private static void Commit(int ordinal)
        {
            if (prepared != 9 || ordinal != commits % 9 + 1) failure = "partial publication";
            payload[0] = payload[Size - 1] = 0;
            commits++;
        }

        private static void Completed()
        {
            finished++;
            if (leave || token != 0 || commits != 9 * finished || starts != finished ||
                !SimulationTickEvents.TryGetCurrentTick(out completedTick)) failure = "unexpected repair completion";
            AcceptLog.Info($"LARGE_DONE repair={finished} tick={completedTick} commits={commits} token={token}");
        }

        private static void Tick(int tick)
        {
            if (done || failure != null || UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            if (phase == 0 && tick >= 450 || phase == 1 && finished == 1 && tick - completedTick >= 850)
            {
                phase++;
                if (client)
                {
                    token = phase;
                    if (leave || phase == 2) payload[0] = payload[Size - 1] = 1;
                }
                AcceptLog.Info($"LARGE_BEGIN phase={phase} tick={tick} token={token} data={payload[0]}");
            }
            if (finished == 2 && tick - completedTick >= 850) done = true;
            if (starts > 2 || tick > 5000 && !done) failure = "incorrect repair count";
        }

        private static IEnumerable<Wait> Verify(Step step)
        {
            long logStart = AcceptLog.Position;
            var view = MainViewModel.Instance;
            yield return new Until("live mod progress", () => failure != null || done ||
                (MultiplayerResyncEvents.IsInProgress && view.Show_HUD_MPResync &&
                view.MP_ResyncInfo?.StartsWith("Mods ", StringComparison.Ordinal) == true));
            Runner.Require(failure == null && !done, failure ?? "progress missing");
            AcceptLog.Info($"LARGE_PROGRESS info={view.MP_ResyncInfo} commits={commits}");
            Runner.Require(commits == (leave ? 0 : 9), "premature commit");
            // The client can see its requested total before the first host
            // window. Leave only after both sides have transferred payload.
            if (client && leave)
                yield return new Until("at least two MiB received", () =>
                    view.MP_ResyncInfo?.StartsWith("Mods ", StringComparison.Ordinal) == true &&
                    !view.MP_ResyncInfo.Contains(" 0 /") && !view.MP_ResyncInfo.Contains(" 1 /"));
            if (client || !leave)
            {
                view.HUDmain.InGameOptions(null, null);
                yield return new Until("ESC menu during transfer", () => view.Show_HUD_IngameMenu);
                view.ButtonIngameMenuCommand.Execute("6");
                yield return new Until("quit confirmation", GameSteps.ConfirmationVisible);
                Runner.Require(MultiplayerResyncEvents.IsInProgress, "repair ended before confirmation");
                AcceptLog.Info($"LARGE_ESC confirmed={leave} commits={commits}");
                view.ButtonConfirmationCommand.Execute(leave ? "1" : "2");
                if (!leave)
                {
                    yield return new Until("confirmation dismissed", () => !GameSteps.ConfirmationVisible());
                    if (view.Show_HUD_IngameMenu) view.ButtonIngameMenuCommand.Execute("8");
                }
            }
            if (leave)
            {
                yield return new Until("mission closed after client quit", () =>
                    Interlocked.Read(ref UiAcceptancePlugin.EndedSession) > 0 &&
                    UiAcceptancePlugin.Missions.Current == null && FatControler.currentScene == Enums.SceneIDS.FrontEnd);
                if (!client)
                {
                    var errors = AcceptLog.Errors(logStart);
                    const string reason = "The native host or repair roster changed.";
                    Runner.Require(errors.Count == 2 && errors.TrueForAll(e => e.StartsWith("APIShared: ", StringComparison.Ordinal) &&
                        e.EndsWith(reason, StringComparison.Ordinal)) &&
                        errors.Exists(e => e.Contains("SIMULATION_FAULT_ORIGIN") && e.Contains("reasonCode=roster-changed")) &&
                        errors.Exists(e => e.Contains("WORKER_PRODUCTION_WORLD_BLOCKED: Multiplayer resync data:")),
                        "expected exactly the roster fault and terminal world block");
                }
                Runner.Require(commits == 0 && finished == 0 && starts == 1, "aborted repair published");
                AcceptLog.Info($"LARGE_EXIT commits={commits} repairs={finished} scene={FatControler.currentScene}");
                yield break;
            }
            yield return new Until("large repair and stable continuation", () => done || failure != null);
            Runner.Require(done && failure == null && finished == 2 && token == 0, failure ?? "large repair failed");
        }
    }
}
