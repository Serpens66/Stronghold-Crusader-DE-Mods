using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SHCDESE.API;
using SHCDESE.Interop;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static IEnumerable<Wait> CandidateSnapshot(Step step)
        {
            RequireCursorLayout();
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission != null && !mission.IsEditor && !mission.Mode.IsRealMultiplayer,
                "candidate-cache observation needs a local skirmish");
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            int observer = owner, hostile = enemy;
            Runner.Require(image != IntPtr.Zero && observer >= 1 && observer <= 8 &&
                hostile >= 1 && hostile <= 8 && hostile != observer, "candidate-cache fixture not initialized");
            int actor = 0;
            uint global = 0;
            string error = null;
            bool listed = false, removalRequested = false, deadListed = false, removed = false;
            var time = GameTimeManagerAPI.Instance;
            Action<int> sample = tick =>
            {
                lock (WorldActions.Engine())
                {
                    if (removed || error != null || FrameworkPlugin.Missions.Current?.SessionId != mission.SessionId) return;
                    try
                    {
                        int phase = Marshal.ReadInt32(image, 0x3A0FA28);
                        int count = Marshal.ReadInt32(image, 0x379CE58 + observer * 0x583C);
                        if (phase < 0 || phase > 199 || count < 0 || count > 9999)
                            throw new InvalidOperationException($"unexpected phase/count {phase}/{count}");
                        bool cached = ReadCandidateGlobal(image, observer, count, actor) == global;
                        bool alive = IsRegressionActorAlive(actor, global);
                        string transition = null;
                        if (!removalRequested && !listed && alive && cached) { listed = true; transition = "listed"; }
                        if (removalRequested && !alive && cached && !deadListed) { deadListed = true; transition = "dead-still-listed"; }
                        if (removalRequested && !alive && !cached) { removed = true; transition = "removed"; }
                        if (transition != null)
                            AcceptLog.Info($"PATHFINDING_CANDIDATE_SNAPSHOT state={transition} tick={tick} phase={phase} " +
                                $"owner={observer} count={count} target={actor}/{global} staleObserved={deadListed}");
                    }
                    catch (Exception failure) { error = failure.Message; }
                }
            };
            bool Ready(Func<bool> done)
            {
                lock (WorldActions.Engine())
                {
                    Runner.Require(FrameworkPlugin.Missions.Current?.SessionId == mission.SessionId,
                        "candidate-cache mission ended during the observation");
                    Runner.Require(error == null, "candidate-cache read failed: " + error);
                    return done();
                }
            }
            try
            {
                lock (WorldActions.Engine())
                {
                    var pool = GroupStartPool("dry");
                    Runner.Require(pool.Count > 0, "candidate-cache fixture needs a free dry tile");
                    actor = SpawnRegressionActor(hostile, pool[0], eChimps.CHIMP_TYPE_SWORDSMAN);
                    global = ReadRegressionActorIdentity(actor);
                    time.OnTick += sample;
                }
                yield return new Until("live exact target enters the hostile snapshot", () => Ready(() => listed));
                lock (WorldActions.Engine())
                {
                    Runner.Require(IsRegressionActorAlive(actor, global), "target disappeared before fixture removal");
                    removalRequested = true;
                    RemoveRegressionActor(actor, global);
                }
                yield return new Until("dead exact target leaves the counted snapshot", () => Ready(() => removed));
                lock (WorldActions.Engine())
                    AcceptLog.Info($"PATHFINDING_CANDIDATE_RESULT target={actor}/{global} staleObserved={deadListed} scope=producer-only");
            }
            finally
            {
                lock (WorldActions.Engine())
                {
                    time.OnTick -= sample;
                    if (actor > 0 && global != 0 && FrameworkPlugin.Missions.Current?.SessionId == mission.SessionId)
                        RemoveRegressionActor(actor, global);
                }
            }
        }

        // The audited producer writes IDs in ascending order. Bytes outside the counted prefix
        // are old storage and must never establish membership.
        private static uint ReadCandidateGlobal(IntPtr image, int player, int count, int actor)
        {
            int ids = 0x38C19E8 + player * 20000;
            int globals = 0x38ED908 + player * 40000;
            int low = 0, high = count - 1;
            while (low <= high)
            {
                int middle = low + (high - low) / 2;
                int id = Marshal.ReadInt16(image, ids + middle * 2);
                if (id == actor) return unchecked((uint)Marshal.ReadInt32(image, globals + middle * 4));
                if (id < actor) low = middle + 1;
                else high = middle - 1;
            }
            return 0;
        }
    }
}
