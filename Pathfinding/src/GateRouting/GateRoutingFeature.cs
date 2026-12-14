using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using UnityEngine;
using APIShared;
namespace Pathfinding.GateRouting
{
    // TEMP_GATE_MIGRATION_DIAGNOSTICS: local diagnostic options; never synchronized gameplay settings.
    internal static class GateRoutingFeature
    {
        private static bool simulationTickRegistered;
        private static APIShared.Presentation.IUiFrameWorkRegistration deferredWork;
        private static PathfindingViewModel settings;
        private static ManualLogSource log;
        private static EnemyGatePathfindingRuntime runtime;
        private static CrusaderLibraryLoadContext context;
        private static bool initialized, configured, map, editor, active, attempted;
#if SERP_DEVDIAG
        private static bool detailed, macemen;
#else
        private const bool detailed = false, macemen = false;
#endif
        private static long rulesVersion;
        private static bool ownRule;
        private static readonly object StateGate=new object();
        internal static bool IsActive => System.Threading.Volatile.Read(ref active);
        private static int frame=-1;
        private static readonly List<IDisposable> subscriptions=new List<IDisposable>();
        private readonly struct AccessMemo
        {
            internal AccessMemo(uint global,int owner,int capturer,bool baseline,bool blocked,long version)
            {Global=global;Owner=owner;Capturer=capturer;Baseline=baseline;Blocked=blocked;Version=version;}
            internal readonly uint Global;internal readonly int Owner,Capturer;internal readonly bool Baseline,Blocked;internal readonly long Version;
        }
        private static readonly Dictionary<long,AccessMemo> accessMemo=new Dictionary<long,AccessMemo>();
        private static long ruleErrorCount;
        private static readonly HashSet<string> ruleErrors=new HashSet<string>(StringComparer.Ordinal);
        internal static void Configure(ManualLogSource logger,ConfigFile config,PathfindingViewModel options)
        {
            if(configured)return;configured=true;log=logger;settings=options;
            if (!ApiShared.ForMod(PathfindingPlugin.PluginGuid).Ui.TryRegisterBeforeRender(
                "gate-routing-deferred", Deferred, out deferredWork, out string schedulingReason, 100))
                throw new InvalidOperationException("Gate deferred scheduling unavailable: " + schedulingReason);
#if SERP_DEVDIAG
            detailed=GateDiagnosticConfiguration.Read(config,ex=>Shared.DebugLogHelper.LogError(log,"Gate diagnostic config migration failed; diagnosis is disabled for this process and will be retried: "+ex));
            if(GateDiagnosticConfiguration.BuildAvailable)
            {
                try { macemen=config.Bind("GateMigrationDiagnostics","MacemenDiagnostics",false,"TEMP_MACEMEN_GATE_DIAGNOSTICS: optional compact command diagnosis; restart required.").Value; }
                catch(Exception ex) { macemen=false;Shared.DebugLogHelper.LogError(log,"Gate command diagnostic config failed; command diagnosis is disabled: "+ex); }
            }
            // Saved legacy switches cannot opt this mod into diagnostic work by themselves, and
            // the diagnosis itself is compiled only into DEVDIAG builds.
            detailed &= Shared.DebugLogHelper.DiagnosticsEnabled && GateDiagnosticConfiguration.BuildAvailable;
            macemen &= Shared.DebugLogHelper.DiagnosticsEnabled && GateDiagnosticConfiguration.BuildAvailable;
#endif
            subscriptions.Add(Shared.GameplaySessionLifecycle.SubscribeStarted(log,c=>{map=true;editor=c.IsEditor;Refresh();}));
            subscriptions.Add(Shared.MissionEvents.Ended.Subscribe(_=>{map=false;Refresh();}));
            subscriptions.Add(BuildingR3EventHooks.OnBuildingCapture.Observable.Subscribe(a=>{if(active)runtime?.ObserveBuildingCapture(a);}));
#if SERP_DEVDIAG
            if(detailed||macemen) {
                subscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(a=>{if(active)runtime?.ObserveTargetOrder(a);}));
                subscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(a=>{if(active)runtime?.ObserveTribeMove(a);}));
                subscriptions.Add(UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(a=>{if(active)runtime?.ObserveUnitMove(a);}));
            }
#endif
            settings.SettingChanged+=Changed;
        }
        internal static void Initialize(CrusaderLibraryLoadContext library,bool compatible)
        {
            if(initialized)return;initialized=true;
            if(!compatible) {Shared.DebugLogHelper.LogError(log,"Gate routing inactive: unsupported native layout");return;}
            var owner=UnitCommands.UnitCommandPathAPI.Runtime;
            if(owner==null||owner.disposed||owner.pathBuilderDetour?.Committed!=true||
                owner.attackApproachFloodBuilderDetour?.Committed!=true||owner.buildingApproachBuilderDetour?.Committed!=true||
                owner.buildingCandidateConsumerDetour?.Committed!=true||owner.cursorMoveStagerDetour?.Committed!=true||
                !owner.SharedRegionPairReachabilityReady)
            {Shared.DebugLogHelper.LogError(log,"Gate routing inactive: required existing search-hook owner is incomplete");return;}
            context=library;
            // Native gate hooks install here, not in the first map tick (~0.3-0.5 s freeze there).
            // User decision 2026-10-20: a longer game start is preferred over map-start lags.
            // Always, also with the fix off and no foreign rules: this LibraryLoaded run is the startup
            // patch window (no thread suspension; RedBird's first suspending patch can deadlock), and a
            // later enable or a host-synchronized setting must never patch during a game. Inactive, the
            // published hooks follow Vanilla (mapActive/active gates); RefreshCore only switches logically.
            lock(StateGate) EnsureRuntime();
            if (!simulationTickRegistered)
            {
                if (!APIShared.Simulation.SimulationTickEvents.TryRegister(PathfindingPlugin.PluginGuid, "gate-topology", Tick, out string tickReason, 400))
                    throw new InvalidOperationException("Native simulation ticks unavailable: " + tickReason);
                simulationTickRegistered = true;
            }
            Refresh();
        }
        private static void Changed(string name)
        {
            if(name==nameof(PathfindingViewModel.EnableMod)||name==nameof(PathfindingViewModel.EnableEnemyGatePathfindingFix))Refresh();
        }
        // Gate policies change pathfinding on every peer: in games they refresh in the
        // simulation tick (deterministic on all peers). The map editor has no simulation
        // and no peers, so it keeps the render-frame schedule there.
        private static void Tick(int tick)
        {
            lock(StateGate) { RefreshCore();UpdateDeferredDemand();if(active){runtime?.OnGameTick();if(!editor)runtime?.ProcessGatePolicies(tick);} }
        }
        private static void Deferred()
        {
            int current=Time.frameCount;if(current==frame)return;frame=current;
            lock(StateGate)
            {
                RefreshCore();
                if(!active)return;
                if(editor){runtime?.OnGameTick();runtime?.ProcessGatePolicies(current);}
                runtime?.ProcessDeferredDiagnostics();
            }
        }
        private static void Refresh()
        {
            lock(StateGate)
            {
                RefreshCore();
                UpdateDeferredDemand();
                deferredWork?.Request();
            }
        }
        private static void UpdateDeferredDemand()
        {
            // Normal builds also flush native callback errors here. Keep that drain frame-bound
            // while active; gameplay policies themselves remain in Tick outside the editor.
            deferredWork?.SetContinuous(map && (editor || active || detailed || macemen));
        }
        private static void RefreshCore()
        {
            if(settings==null)return;
            bool nextOwn=settings.EnableMod&&settings.EnableEnemyGatePathfindingFix;
            long nextVersion=GateAccessRules.Version;
            bool wanted=map&&(nextOwn||GateAccessRules.HasRegistrations)&&context!=null;
            if(active&&(!wanted||nextOwn!=ownRule||nextVersion!=rulesVersion)) {active=false;runtime.EndMap("Gate setting/rule/map transition");if(ruleErrorCount!=0)Shared.DebugLogHelper.LogError(log,"Gate contribution failures: count="+ruleErrorCount+",causes="+ruleErrors.Count);active=false;}
            ownRule=nextOwn;rulesVersion=nextVersion;
            if(!wanted||active)return;
            EnsureRuntime();
            if(runtime==null)return;
            ruleErrors.Clear();ruleErrorCount=0;accessMemo.Clear();runtime.BeginMap(editor);active=true;
#if SERP_DEVDIAG
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogInfo(log,"TEMP_GATE_MIGRATION_DIAGNOSTICS provider=Pathfinding; nativeOwner=APIShared; hostFix="+ownRule+"; DetailedDiagnostics="+detailed+"; MacemenDiagnostics="+macemen+"; accessRulesVersion="+rulesVersion);
#endif
        }
        // Caller holds StateGate. One attempt per process; a failure leaves Vanilla and other features active.
        private static void EnsureRuntime()
        {
            if(runtime!=null||attempted||context==null)return;
            attempted=true;
            try {
                var candidate=new EnemyGatePathfindingRuntime(log,detailed,macemen);
                candidate.InitializeNative(context,true);runtime=candidate;
            }catch(Exception ex){Shared.DebugLogHelper.LogError(log,"Gate routing initialization failed; unrelated mainmod features remain active: "+ex);}
        }
        internal static ReadOnlySpan<int> SlotlessBridgeGateIds =>
            IsActive ? runtime.SlotlessBridgeGateIds : ReadOnlySpan<int>.Empty;

        internal static bool TryGetGroundPortalPlayers(int gate, uint global, int owner, int capturer,
            out ushort allowed, bool requireRouteMask = false)
        {
            allowed = 0;
            return IsActive && runtime.TryGetGroundPortalPlayers(gate, global, owner, capturer, out allowed, requireRouteMask);
        }

        internal static bool IsBlocked(int player,int gate,uint global,int owner,int capturer,bool defaultBlocked)
        {
            bool allowed=!ownRule||!defaultBlocked;
            if(gate<=0||global==0||player<1||player>8)return !allowed;
            long key=((long)gate<<4)|unchecked((uint)player);long revision=GateAccessRules.Version;
            if(accessMemo.TryGetValue(key,out AccessMemo prior)&&prior.Global==global&&prior.Owner==owner&&prior.Capturer==capturer&&prior.Baseline==allowed&&prior.Version==revision)return prior.Blocked;
            bool blocked=!GateAccessRules.Evaluate(new GateAccessQuery(player,gate,global,owner,capturer,allowed),ReportRuleError);
            if(revision!=GateAccessRules.Version)throw new InvalidOperationException("Gate rules invalidated during snapshot evaluation");
            accessMemo[key]=new AccessMemo(global,owner,capturer,allowed,blocked,revision);return blocked;
        }
        private static void ReportRuleError(string owner,string id,Exception ex)
        {
            ruleErrorCount++;
            string key=owner+"/"+id+"/"+ex.GetType().FullName;
            if(ruleErrors.Add(key))Shared.DebugLogHelper.LogError(log,"Gate access contribution ignored: "+key+"; "+ex.Message);
        }
    }
}
