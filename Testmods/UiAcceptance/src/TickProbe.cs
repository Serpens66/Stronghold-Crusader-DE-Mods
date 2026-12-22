using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using SHCDESE.API;

namespace UiAcceptance
{
    // Registered only by explicit local scenarios. A second session must receive
    // fresh ticks without firing the action scheduled for the first session.
    internal static class TickProbe
    {
        private static long first, observed;
        private static int previous, count, repeats, actions, stale;
        private static bool armed;
        private static readonly object Gate = new object();
        private static readonly List<string> lifecycle = new List<string>();

        private static void Record(string kind, MissionLifecycleNotification note)
        {
            lock (Gate)
            {
                if (note.IsReplay) kind = "replay";
                lifecycle.Add(kind + "/" + note.Context.SessionId);
                AcceptLog.Info($"TICK_LIFECYCLE {kind} session={note.Context.SessionId} phase={note.Phase}");
            }
        }

        public static void CheckRetired()
        {
            long second = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            Runner.Require(armed && second != first && UiAcceptancePlugin.Missions.Current == null &&
                Interlocked.Read(ref UiAcceptancePlugin.EndedSession) == second, "second mission did not retire");
            lock (Gate)
            {
                string actual = string.Join(",", lifecycle);
                Runner.Require(actual == $"replay/{first},end/{first},start/{second},end/{second}",
                    "unexpected lifecycle sequence " + actual);
            }
        }

        internal static void Arm()
        {
            Runner.Require(!armed && UiAcceptancePlugin.LastContext != null &&
                !UiAcceptancePlugin.LastContext.Mode.IsRealMultiplayer &&
                GamePlayerManagerAPI.Instance.IsLocalPaused(), "arm during a paused local game");
            first = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            Runner.Require(first > 0 && SimulationTickEvents.TryGetCurrentTick(out _), "no current clock");
            Runner.Require(UiAcceptancePlugin.Missions.TryRegisterObserver("acceptance.late",
                n => Record("start", n), n => Record("end", n), null, out var diagnostic), "late mission registration failed: " + diagnostic);
            lock (Gate) Runner.Require(lifecycle.Count == 1 && lifecycle[0] == "replay/" + first,
                "late registration did not replay the current mission exactly once");
            armed = true;
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid,
                "acceptance.clock", Observe, out string error), error);
        }

        private static void Observe(int tick)
        {
            // The simulation can run while Unity is still notifying start observers.
            // Compare the published mission to the local observer without requiring
            // this plugin to have received its start notification first.
            long session = UiAcceptancePlugin.Missions.Current?.SessionId ?? 0;
            long local = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            if (session == 0 || session == Interlocked.Read(ref UiAcceptancePlugin.EndedSession)) stale++;
            if (session != local && session != observed)
                AcceptLog.Info($"TICK_PUBLICATION current={session} local={local} tick={tick}");
            if (session != observed)
            {
                observed = session;
                count = 0;
            }
            else if (unchecked(tick - previous) <= 0) repeats++;
            previous = tick;
            if (++count == 5 && session == first) actions++;
        }

        internal static IEnumerable<Wait> Check(Step step)
        {
            bool second = step.Arg(0) == "next";
            bool initial = step.Arg(0) == "initial";
            Runner.Require(initial || second || step.Arg(0) == "first", "unknown tick stage");
            Runner.Require(armed && GamePlayerManagerAPI.Instance.IsLocalPaused(), "tick check needs pause");
            long session = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            Runner.Require((session != first) == second, "unexpected clock session");
            Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int start), "no clock at pause");
            int before = Volatile.Read(ref count);
            yield return new Delay(600);
            Runner.Require(GamePlayerManagerAPI.Instance.IsLocalPaused() &&
                SimulationTickEvents.TryGetCurrentTick(out int end) && end == start &&
                Volatile.Read(ref count) == before, "tick advanced while paused");
            AcceptLog.Info($"TICK_PROBE session={session} tick={start} calls={before} duplicates={repeats} stale={stale} actions={actions}");
            Runner.Require(repeats == 0 && stale == 0 && actions == (initial ? 0 : 1), "wrong tick delivery");
            if (initial) Runner.Require(before == 0, "late observer received a replay");
            else Runner.Require(observed == session && before >= 5, "new ticks missing");
        }
    }
}
