using System;
using System.Reflection;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.EventAPI;
using R3;
using System.Threading;

namespace InGameTestFramework
{
    internal static class CalendarChecks
    {
        private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        // Passive observers for a single bounded interval. Dispose on step timeout as well.
        internal static IEnumerable<Wait> WorkloadMinute(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext != null &&
                !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "expected local mission");
            int goods = 0, melee = 0, shots = 0, production = 0;
            int first = Volatile.Read(ref FrameworkPlugin.Ticks);
            // These production and death notifications only have a Pre phase. The store
            // Post event reports the request, not the native result. Count them separately.
            void Produced(EventHookPhase phase)
            {
                if (phase == EventHookPhase.Pre) Interlocked.Increment(ref production);
            }
            using (UnitR3EventHooks.OnBrewerProduceAle.Observable.Subscribe(e => Produced(e.Phase)))
            using (UnitR3EventHooks.OnBlacksmithProduce.Observable.Subscribe(e => Produced(e.Phase)))
            using (UnitR3EventHooks.OnArmourerProduce.Observable.Subscribe(e => Produced(e.Phase)))
            using (UnitR3EventHooks.OnTannerProduce.Observable.Subscribe(e => Produced(e.Phase)))
            using (BuildingR3EventHooks.OnGoodsyardAddGood.Observable.Subscribe(e =>
            {
                if (e.Phase == EventHookPhase.Post && e.Add && e.AddAmount > 0)
                    Interlocked.Increment(ref goods);
            }))
            using (UnitR3EventHooks.OnUnitKilledByMelee.Observable.Subscribe(e =>
            {
                if (e.Phase == EventHookPhase.Pre) Interlocked.Increment(ref melee);
            }))
            using (UnitR3EventHooks.OnUnitKilledByProjectile.Observable.Subscribe(e =>
            {
                if (e.Phase == EventHookPhase.Pre) Interlocked.Increment(ref shots);
            }))
                yield return new Delay(60000);
            int elapsed = Volatile.Read(ref FrameworkPlugin.Ticks) - first;
            AcceptLog.Info($"WORKLOAD {step.Id} ticks={elapsed} storageCalls={goods} production={production} melee={melee} projectile={shots}");
            Runner.Require(elapsed > 0, "simulation stalled");
        }

        private static int originalMonth, savedDue;
        private static ulong savedRandom;
        private static int controlMonth, controlDue;
        private static ulong controlRandom, controlRandom1;

        internal static IEnumerable<Wait> ObserveCalendar(Step step)
        {
            var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos["RandomEvents_Serp"].Instance;
            object runtime = plugin.GetType().GetField("runtime", AnyMember).GetValue(plugin);
            var type = runtime.GetType();
            int last = -1, first = -1, initialDue = -1;
            string phase = step.Arg(1);
            bool replay = phase == "replay";
            bool reload = phase == "reload" || replay;
            if (phase == "fresh") controlMonth = -1;
            bool observer = phase == "spectator";
            bool stalled = false;
            ulong initialRandom = 0;
            yield return new Until("calendar advances", () =>
            {
                lock (WorldActions.Engine())
                {
                    object state = type.GetField("state", AnyMember).GetValue(runtime);
                    if (state == null) return false;
                    var clock = GameTimeManagerAPI.Instance;
                    int now = checked((int)(clock.GetCurrentYear() * 12 + clock.GetCurrentMonth()));
                    if (now == last) return false;
                    last = now;
                    var fields = state.GetType();
                    int start = (int)fields.GetField("StartAbsoluteMonth").GetValue(state);
                    int due = (int)fields.GetField("NextDueAbsoluteMonth").GetValue(state);
                    ulong random = (ulong)fields.GetField("PrngState0").GetValue(state);
                    var targets = (int[])type.GetMethod("GetLivingEventTargetPlayerIds", AnyMember).Invoke(runtime, null);
                    var roster = (int[])type.Assembly.GetType("Shared.ActivePlayerHelper").GetMethod("GetActivePlayerIds", AnyMember).Invoke(null, null);
                    AcceptLog.Info($"EVENT_CALENDAR tick={FrameworkPlugin.Ticks} month={now} start={start} due={due} rng={random} roster={string.Join(",", roster)} targets={string.Join(",", targets)}");
                    if (now > due + 1) stalled = true;
                    if (first < 0)
                    {
                        first = now;
                        initialRandom = random;
                        if (phase == "legacy")
                            Runner.Require(start == step.Int(2) && due == step.Int(3), "legacy state was reset or resumed off cadence");
                        if (observer)
                            Runner.Require(targets.Length == 0, "spectator test needs no eligible targets");
                        initialDue = due;
                        if (reload)
                            Runner.Require(originalMonth == start && savedDue == due && savedRandom == random, "event state changed across load");
                        else if (phase != "control") originalMonth = start;
                    }
                    if (now - first < step.Int(0)) return false;
                    if (phase == "control")
                    {
                        // Compare one month after a due date. At the boundary the frame may
                        // observe the month before the event dispatcher has run.
                        Runner.Require(now == start + 13 && due == start + 15, "unexpected final control date");
                        controlMonth = now;
                        controlDue = due;
                        controlRandom = random;
                        controlRandom1 = (ulong)fields.GetField("PrngState1").GetValue(state);
                    }
                    else if (replay)
                    {
                        Runner.Require(now == controlMonth && due == controlDue && random == controlRandom &&
                            (ulong)fields.GetField("PrngState1").GetValue(state) == controlRandom1,
                            "calendar or random sequence differs from the uninterrupted run");
                    }
                    else
                    {
                        savedDue = due;
                        savedRandom = random;
                    }
                    Runner.Require(!stalled && due > initialDue && due >= now - 1, "event schedule stalled");
                    if (observer) Runner.Require(random == initialRandom, "empty rounds consumed random numbers");
                    if (phase == "fresh") Runner.Require(random != initialRandom, "no random draws for human player");
                    return true;
                }
            });
        }
    }
}
