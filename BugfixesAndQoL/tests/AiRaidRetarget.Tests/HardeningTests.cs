using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using BepInEx.Logging;
using BugfixesAndQoL;
using SHCDESE.Interop.Enums;
using APIShared.Units.AiMilitary;

internal static class HardeningTests
{
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type Runtime = typeof(AiRaidRetargetFixRuntime);
    private static int assertions;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); assertions++; }
    private static object Get(object runtime, string name) => Runtime.GetField(name, Instance).GetValue(runtime);
    private static void Set(object runtime, string name, object value) => Runtime.GetField(name, Instance).SetValue(runtime, value);
    private static object Call(object runtime, string name, params object[] args) =>
        Runtime.GetMethod(name, Instance).Invoke(runtime, args);
    private static AiRaidRetargetFixRuntime Create(out List<string> lines)
    {
        var logger = new ManualLogSource("Raid hardening tests");
        var received = new List<string>(); logger.LogEvent += (sender, args) => received.Add(args.Data.ToString());
        lines = received;
        var runtime = new AiRaidRetargetFixRuntime(logger);
        ((RaidActivationState)Get(runtime, "activation")).Available = true;
        runtime.SetEnabled(true);
        return runtime;
    }
    private static void Start(AiRaidRetargetFixRuntime runtime) =>
        runtime.OnSessionStarted(new Shared.GameplaySessionStartedContext { SessionId = 100, IsReplay = true });
    private static void Complete(AiRaidRetargetFixRuntime runtime) =>
        Call(runtime, "CompleteInitialization", new object[] { null });

    private static MeleeAttackPointObservation Observation(long session = 100, int tribe = 10,
        uint tribeGlobal = 7, int building = 119, uint buildingGlobal = 6450,
        TribeAICommand command = TribeAICommand.AttackBuilding, MeleeAttackPointResult result = MeleeAttackPointResult.NoAttackPoint)
    {
        var constructor = typeof(MeleeAttackPointObservation).GetConstructors(Instance)[0];
        return (MeleeAttackPointObservation)constructor.Invoke(new object[] {
            1L, session, command, tribe, tribeGlobal, building, buildingGlobal, result, null });
    }

    private static object GroupKey(int player, int role, uint global = 7) =>
        Activator.CreateInstance(Runtime.GetNestedType("RaidGroupKey", BindingFlags.NonPublic), Instance, null,
            new object[] { player, role, player * 10 + role, global }, null);

    internal static void Run()
    {
        TestInitialization();
        TestFallbackOutcome();
        TestExpiry();
        TestWaitingCallbacks();
        Console.WriteLine("PASS: " + assertions + " raid hardening assertions (publication, shared observations, expiration and waiting callbacks).");
    }
    private static void TestInitialization()
    {
        var runtime = Create(out _); Start(runtime);
        Check(!(bool)Get(runtime, "initialized") && !(bool)Get(runtime, "active"), "Cached start must not activate unpublished runtime");
        Check(((RaidActivationState)Get(runtime, "activation")).SessionAllowed, "Cached start retains session permission for commit");
        Call(runtime, "FailInitialization"); Start(runtime);
        Check(!(bool)Get(runtime, "active") && !((RaidActivationState)Get(runtime, "activation")).Available, "Failed registration stays inactive on later start");
        ((RaidActivationState)Get(runtime, "activation")).Available = true;
        Complete(runtime);
        Check((bool)Get(runtime, "initialized") && (bool)Get(runtime, "active"), "Successful commit activates cached session");
        var disabled = Create(out _); Start(disabled); disabled.SetEnabled(false); Complete(disabled);
        Check(!(bool)Get(disabled, "active"), "Disable during registration respected at commit");
        disabled.SetEnabled(true); Check((bool)Get(disabled, "active"), "Reenable after commit works");
        disabled.OnSessionEnded(); Check(!(bool)Get(disabled, "active"), "End gates published runtime");
    }
    private static void TestFallbackOutcome()
    {
        var runtime = Create(out _); Start(runtime); Complete(runtime);
        var key = GroupKey(1, 0);
        Set(runtime, "fallbackGroup", key);
        Set(runtime, "fallbackBuildingId", 119);
        Set(runtime, "fallbackBuildingGlobalId", 6450u);

        void Capture(object group, MeleeAttackPointObservation observation) =>
            Call(runtime, "CaptureFallbackOutcome", group, observation);

        Capture(GroupKey(1, 0, 8), Observation(tribeGlobal: 8));
        Capture(GroupKey(2, 0), Observation(tribe: 20));
        Capture(GroupKey(1, 1), Observation(tribe: 11));
        Capture(key, Observation(buildingGlobal: 6451));
        Capture(key, Observation(building: 120));
        Capture(key, Observation(command: TribeAICommand.ForceAttackBuilding));
        Check((int)Get(runtime, "fallbackObservationCount") == 0 &&
            (MeleeAttackPointResult)Get(runtime, "fallbackResult") == MeleeAttackPointResult.Unknown,
            "Different orders or reused group and building identities cannot confirm this fallback");

        Capture(key, Observation());
        Check((int)Get(runtime, "fallbackObservationCount") == 1 &&
            (MeleeAttackPointResult)Get(runtime, "fallbackResult") == MeleeAttackPointResult.NoAttackPoint,
            "Exactly one matched negative result may advance the retry");
        Capture(key, Observation(result: MeleeAttackPointResult.AttackPoint));
        Check((int)Get(runtime, "fallbackObservationCount") == 2 &&
            (MeleeAttackPointResult)Get(runtime, "fallbackResult") == MeleeAttackPointResult.Unknown,
            "More than one effective matching invocation makes the fallback unproven");
        runtime.SetEnabled(false);
        Check((int)Get(runtime, "fallbackObservationCount") == 0 &&
            (MeleeAttackPointResult)Get(runtime, "fallbackResult") == MeleeAttackPointResult.Unknown,
            "Disable invalidates fallback evidence");
    }

    private static void TestExpiry()
    {
        var runtime = Create(out _); Start(runtime); Complete(runtime); var key = GroupKey(1, 0);
        Set(runtime, "lastTick", 0); Call(runtime, "RememberRejectedTarget", key, 119, 6450u);
        Set(runtime, "lastTick", 299);
        Check((bool)Call(runtime, "IsRejectedTarget", key, 119, 6450u), "Reject active until tick 299");
        Check(!(bool)Call(runtime, "IsRejectedTarget", key, 119, 6451u), "Recycled building ID not rejected");
        Check(!(bool)Call(runtime, "IsRejectedTarget", GroupKey(1, 0, 8), 119, 6450u), "Recycled group ID not rejected");
        Set(runtime, "lastTick", 300);
        Check(!(bool)Call(runtime, "IsRejectedTarget", key, 119, 6450u), "Tick 300 expiry exact");
        Call(runtime, "PruneExpiredRejectedTargets");
        Check(((IDictionary)Get(runtime, "rejectedRaidTargets")).Count == 0, "Expired last entry removes group map");
        Set(runtime, "lastTick", 301); Call(runtime, "RememberRejectedTarget", key, 119, 6450u);
        Call(runtime, "PruneExpiredRejectedTargets");
        Check(Convert.ToInt32(Get(runtime, "nextRejectionCleanupTick")) == 500, "Cleanup not repeated before 200-tick interval");
        int maximum = 0;
        for (int tick = 1000; tick <= 21000; tick += 50)
        {
            Set(runtime, "lastTick", tick);
            for (int player = 1; player <= 8; player++) for (int role = 0; role < 6; role++)
                Call(runtime, "RememberRejectedTarget", GroupKey(player, role), tick / 50 % 100 + 1, (uint)tick);
            Call(runtime, "PruneExpiredRejectedTargets");
            int retained = 0; foreach (IDictionary values in ((IDictionary)Get(runtime, "rejectedRaidTargets")).Values) retained += values.Count;
            maximum = Math.Max(maximum, retained);
        }
        Check(maximum <= 480, "Long stream with eight players / six roles bounds retained expired identities");
        Set(runtime, "lastTick", int.MaxValue - 100); Call(runtime, "RememberRejectedTarget", key, 119, 6450u);
        Set(runtime, "lastTick", unchecked(int.MaxValue + 199));
        Check((bool)Call(runtime, "IsRejectedTarget", key, 119, 6450u), "Native rejection window retains wrapped tick 299");
        Set(runtime, "lastTick", unchecked(int.MaxValue + 200));
        Check(!(bool)Call(runtime, "IsRejectedTarget", key, 119, 6450u), "Native rejection window expires at wrapped tick 300");
        runtime.OnSessionEnded(); Start(runtime); runtime.OnTick(5); // Session retirement resets identities, independently of numeric tick values.
        Check(((IDictionary)Get(runtime, "rejectedRaidTargets")).Count == 0 && (int)Get(runtime, "lastTick") == 5, "Mission replacement clears identities and restarts cleanup");
        Check(Convert.ToInt32(Get(runtime, "nextRejectionCleanupTick")) == 205, "Cleanup schedule reset after mission replacement");
        Check(!GroupKey(1, 0).Equals(GroupKey(1, 1)) && !GroupKey(1, 0).Equals(GroupKey(2, 0)), "Player/role independently identify groups");
    }
    private static void TestWaitingCallbacks()
    {
        var runtime = Create(out var lines); Start(runtime); Complete(runtime);
        runtime.OnAttackPointObserved(Observation(session: 99, tribe: -1));
        Check((int)Get(runtime, "attackCommandCount") == 0 && lines.Count == 0,
            "A late observation from another mission cannot alter raid state");
        object gate = Get(runtime, "attackCaptureLock"); Exception error = null;
        var thread = new Thread(() => {
            try { runtime.OnAttackPointObserved(Observation(tribe: -1)); }
            catch (Exception ex) { error = ex; }
        });
        Monitor.Enter(gate);
        try
        {
            thread.Start();
            Check(SpinWait.SpinUntil(() => (thread.ThreadState & ThreadState.WaitSleepJoin) != 0, 2000), "Callback waits at runtime lock");
            runtime.SetEnabled(false);
        }
        finally { Monitor.Exit(gate); }
        Check(thread.Join(2000) && error == null && lines.Count == 0,
            "Disabled waiting callback neither evaluates native data nor logs stale warning");
        Check(((IDictionary)Get(runtime, "pendingRaidRetries")).Count == 0,
            "Disabled callback cannot recreate a retry");
    }
}
