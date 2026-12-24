using System;
using System.Globalization;
using System.Threading;
using APIShared;
using APIShared.GameModes;
using APIShared.Multiplayer;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using BepInEx.Logging;
using SHCDESE.API.LowLevel;

namespace BugfixesAndQoL.TrappedUnitRescue
{
    // Hosted by the existing BQoL bootstrap. Published brokers retain this normal
    // managed object after Unity destroys the early plugin component.
    internal sealed partial class TrappedUnitRescueFeature
    {
        private const WorldMutationSource MultiplayerSources = WorldMutationSource.AivBuildStep |
            WorldMutationSource.BuildStructure | WorldMutationSource.HumanWall | WorldMutationSource.AiWall |
            WorldMutationSource.MoatDig | WorldMutationSource.MoatFill | WorldMutationSource.BuildingRemoval |
            WorldMutationSource.WallRemoval;
        private const string GroundAgreementFeature = "trapped-unit-rescue-v2";
        private const string MountedAgreementFeature = "trapped-unit-mounted-v1";
        private static TrappedUnitRescueFeature processOwner;
        private static bool agreedGround, agreedMounted;
        private readonly string ownerGuid;
        private readonly ManualLogSource log;
        private readonly Func<bool> configuredEnable;
        private readonly Func<bool> configuredFixesCorrections;
        private MissionContext current;
        private long boundSession;
        private int attempted,ready,civilianRemovalTick;
        private bool resyncRegistered, multiplayerConfigured, multiplayerFixesCorrections;
        private NativeRelocation native;
        private RescueRuntime runtime;
        private GeneralRescueObserver generalObserver;
        private WorkerRecoveryService workers;
        private IdleEscapeOwner idleEscapes;
        private NativeIdleEscapeWorld idleEscapeWorld;
        private FixesIntegration fixes;
        private RescueOrderObserver orders;

        internal TrappedUnitRescueFeature(string ownerGuid,ManualLogSource log,Func<bool> configuredEnable,
            Func<bool> configuredFixesCorrections)
        {
            if(string.IsNullOrWhiteSpace(ownerGuid))throw new ArgumentException("A stable owner GUID is required.",nameof(ownerGuid));
            this.ownerGuid=ownerGuid;this.log=log??throw new ArgumentNullException(nameof(log));
            this.configuredEnable=configuredEnable??throw new ArgumentNullException(nameof(configuredEnable));
            this.configuredFixesCorrections=configuredFixesCorrections??throw new ArgumentNullException(nameof(configuredFixesCorrections));
        }
        internal bool Ready=>Volatile.Read(ref ready)!=0;
        internal bool Active=>Ready && generalObserver?.IsActive==true;
        internal GeneralRescueObserver GeneralObserver=>generalObserver;
        internal RescueRuntime Runtime=>runtime;
        internal WorkerRecoveryService Recovery=>workers;

        internal static void RegisterAgreement()
        {
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, GroundAgreementFeature, false,
                () => Volatile.Read(ref processOwner)?.MultiplayerGroundReady == true,
                enabled => Volatile.Write(ref agreedGround, enabled));
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, MountedAgreementFeature, false,
                () => Volatile.Read(ref processOwner)?.resyncRegistered == true && MountedScannerEarlyProvider.MultiplayerReady,
                enabled => Volatile.Write(ref agreedMounted, enabled));
        }

        private bool MultiplayerGroundSourcesReady => Ready && resyncRegistered && fixes.Ready &&
            (WorldMutationEvents.AvailableSources & MultiplayerSources) == MultiplayerSources;
        private bool MultiplayerGroundReady => MultiplayerGroundSourcesReady && native.RelocationAvailable && MultiplayerResyncData.CheckIntegrity();

        // APIShared owns the shared relocation entry independently of the Lord
        // policy. This consumer installs no relocation hook.
        internal void Initialize(CrusaderLibraryLoadContext context)
        {
            if(Interlocked.Exchange(ref attempted,1)!=0)return;
            if(Interlocked.CompareExchange(ref processOwner,this,null)!=null)
            {ReportError("UNAVAILABLE another process-lifetime rescue host already owns initialization");return;}
            try
            {
                if(context==null)throw new ArgumentNullException(nameof(context));
                resyncRegistered=RegisterResyncState(out string resyncReason);
                if(!resyncRegistered)Report("Multiplayer rescue unavailable: "+resyncReason);
#if SERP_DEVDIAG
                RescueCaptureDiagnostics.Initialize();
#endif
                native=NativeRelocation.Create(ownerGuid);
                fixes=new FixesIntegration(ownerGuid,log,native, OwnsWallPre);
                fixes.Initialize(context);
                if(!fixes.Ready)throw new InvalidOperationException("Relevant Fixes compatibility contracts are unavailable.");
                runtime=new RescueRuntime(native,()=>Ready && GroundEnabled(Volatile.Read(ref current)) && generalObserver?.IsActive==true,Report);
                generalObserver=new GeneralRescueObserver(runtime,SetSuppression,Report);
                runtime.CanRemoveCivilian=()=>Ready && Volatile.Read(ref civilianRemovalTick)!=0 && generalObserver.IsRecovering;
                generalObserver.ReplanIntents=new NativeRescueReplanIntentWorld(runtime,new NativeWorkerResumeWorld(native));
                generalObserver.ReplanOwnerGuid=ownerGuid;
                generalObserver.OwnReplanScope=()=>Ready && (workers?.Supervisor.IsExecutingNativeCall==true ||
                    generalObserver.IsRecovering || idleEscapes?.IsExecutingNativeCall==true);
                workers=new WorkerRecoveryService(native,()=>generalObserver.IsRecovering || idleEscapes?.IsExecutingNativeCall==true,Report);
                idleEscapeWorld=new NativeIdleEscapeWorld(native,ownerGuid,IdleEscapeAuthority,native.TryReissue);
                idleEscapes=new IdleEscapeOwner(idleEscapeWorld);
                runtime.Workers=workers.Supervisor;runtime.WorkerTick=()=>workers.TickValue;runtime.WorkerReady=()=>Ready && workers.Ready;
                runtime.IdleEscapes=idleEscapes;
                runtime.CreateIdleEscapeRequest=(before,target)=>Ready && WorldMutationEvents.TryGetCurrentWorld(out long session,out long generation)?
                    new IdleEscapeRequest(session,generation,generalObserver.GetOrderSerial(before.Id),before,target,true):null;
                generalObserver.WorldMutated=workers.MarkWorldMutation;
                workers.CapturePending=generalObserver.TryCapturePending;workers.RestorePending=generalObserver.StagePending;
                workers.CaptureGeometry=generalObserver.TryCaptureGeometry;workers.RestoreGeometry=generalObserver.StageGeometry;

                if(!UnitMoveEvents.TryRegister(ownerGuid,"idle-escape-source-phase",idleEscapeWorld,out string idleReason,
                    enabled:()=>Ready && idleEscapeWorld.IsArmed))throw new InvalidOperationException("Idle source observation: "+idleReason);
                if(!WorldMutationEvents.TryRegister(ownerGuid,"rescue-world-mutations",generalObserver,out string mutationReason,
                    enabled:()=>Ready && generalObserver.IsActive))
                    throw new InvalidOperationException("World mutation observation: "+mutationReason);
                if(!SimulationTickEvents.TryRegister(ownerGuid,"rescue-candidates",RecoveryTick,out string tickReason))
                    throw new InvalidOperationException("Recovery tick: "+tickReason);
                orders=new RescueOrderObserver(ownerGuid,()=>workers.Supervisor.IsExecutingNativeCall || generalObserver.IsRecovering || idleEscapes.IsExecutingNativeCall,
                    id=>{idleEscapes.Release(id);generalObserver.ObserveOrder(id,true);if(workers.Ready)workers.Supervisor.ObserveOrderPre(id);},
                    (id,result)=>{try{if(workers.Ready)workers.Supervisor.ObserveOrderPost(id,workers.TickValue,result);}
                        finally{generalObserver.EndExternalOrder(id);}},
                    id=>generalObserver.IsInterestedInOrder(id) || idleEscapes.Contains(id) ||
                        workers.Ready && workers.Supervisor.Ledger.TryGetOwnedByUnit(id,out _),
                    id=>{try{if(workers.Ready)workers.Supervisor.ObserveOrderAborted(id,workers.TickValue);}
                        finally{generalObserver.EndExternalOrder(id);}});
                if(!UnitMoveEvents.TryRegister(ownerGuid,"rescue-order-identity",orders,out string orderReason,
                    enabled:()=>Ready && (generalObserver.HasEvidence || idleEscapes.Count!=0 || workers.Ready && workers.Supervisor.Ledger.Count!=0)))
                    throw new InvalidOperationException("Order identity observation: "+orderReason);
                if(!UnitMoveEvents.TryRegister(ownerGuid,"rescue-replan-proof",generalObserver,out string replanReason,order:100,
                    enabled:()=>Ready && generalObserver.HasEvidence))throw new InvalidOperationException("Replan observation: "+replanReason);
                // Last fallible registration: failed partial initialization must not leave
                // a live atomic save participant behind a permanently inactive host.
                if(!workers.Register(ownerGuid,out string saveReason))throw new InvalidOperationException("Rescue persistence: "+saveReason);
                Volatile.Write(ref ready,1);
                Report("READY event-driven rescue registered; activation awaits host session/settings");
            }
            catch(Exception error)
            {
                Volatile.Write(ref ready,0);fixes?.SetWorkerGuardEnabled(false);generalObserver?.SetSession(0);idleEscapes?.Clear();
                ReportError("UNAVAILABLE "+error);
                // Published registrations/hooks remain rooted and logically inactive.
            }
        }

        internal void BeginSession(MissionContext context)
        {
            if(context==null || context.SessionId<=0)throw new ArgumentException("A current mission is required.",nameof(context));
            if (Volatile.Read(ref current)?.SessionId != context.SessionId)
            {
                Volatile.Write(ref multiplayerConfigured, context.Mode.IsRealMultiplayer && Configured());
                Volatile.Write(ref multiplayerFixesCorrections, context.Mode.IsRealMultiplayer && configuredFixesCorrections());
            }
            Volatile.Write(ref current,context);
            if (boundSession != context.SessionId)
            {
                MountedScannerEarlyProvider.RecheckPublishedContracts();
                if (Ready) fixes.RecheckPublishedHooks();
                if (!ValidateAgreedContracts(context)) return;
            }
            RefreshMountedCorrection(context);
            if(!Ready)return;
            if(boundSession==context.SessionId){RefreshSession();return;}
            idleEscapes.Clear();
            RefreshSession();
            workers.BeginSession(context.SessionId,KnownMode(context));
            boundSession=context.SessionId;
        }
        internal void EndSession()
        {
            MountedScannerEarlyProvider.SetEnabled(false);
            Volatile.Write(ref current,null);boundSession=0;
            Volatile.Write(ref multiplayerConfigured,false);
            Volatile.Write(ref multiplayerFixesCorrections,false);
            frozenResync=null;resyncCommitted=false;
            fixes?.SetWorkerGuardEnabled(false);idleEscapes?.Clear();generalObserver?.SetSession(0);generalObserver?.ClearPending();workers?.EndSession();
            Volatile.Write(ref civilianRemovalTick,0);
        }
        internal void ApplySettings()
        {
            var mission=Volatile.Read(ref current);
            if(Ready && mission!=null && boundSession!=mission.SessionId){BeginSession(mission);return;}
            RefreshMountedCorrection(mission);
            if(Ready)RefreshSession();
        }
        private bool Configured()
        {
            try{return configuredEnable();}
            catch(Exception error){ReportError("SETTINGS_UNAVAILABLE "+error);return false;}
        }
        private static bool KnownMode(MissionContext mission)=>mission!=null && RescueRuntime.AllowsRecovery(mission.Mode);
        private bool SessionConfigured(MissionContext mission) => mission.Mode.IsRealMultiplayer
            ? Volatile.Read(ref multiplayerConfigured) && !MultiplayerResyncEvents.IsInProgress : Configured();
        private bool GroundEnabled(MissionContext mission) => KnownMode(mission) && SessionConfigured(mission) &&
            (!mission.Mode.IsRealMultiplayer || Volatile.Read(ref agreedGround));
        private bool ValidateAgreedContracts(MissionContext mission)
        {
            if (!mission.Mode.IsRealMultiplayer) return true;
            bool groundUnavailable = Volatile.Read(ref agreedGround) && !MultiplayerGroundReady;
            if (groundUnavailable || MultiplayerMountedAgreed() && !MountedScannerEarlyProvider.MultiplayerReady)
            {
                ReportMultiplayerFault(groundUnavailable ? GroundAgreementFeature : MountedAgreementFeature,
                    "start-contract-unavailable");
                return false;
            }
            return true;
        }
        private void ReportMultiplayerFault(string featureId, string causeCode, long? tick = null)
        {
            MountedScannerEarlyProvider.SetEnabled(false);
            SimulationAgreement.ReportFault(ownerGuid, featureId, causeCode,
                "An agreed trapped-unit rescue contract was lost.", tick: tick);
        }

        private void RefreshSession()
        {
            var mission=Volatile.Read(ref current);
            bool enabled=Ready && GroundEnabled(mission) && fixes.Ready;
            fixes?.SetWorkerGuardEnabled(false);
            if(!enabled)idleEscapes?.Clear();
            generalObserver?.SetSession(enabled?mission.SessionId:0);
        }
        private void RefreshMountedCorrection(MissionContext mission)
        {
            bool configured = KnownMode(mission) && SessionConfigured(mission);
            if (mission?.Mode.IsRealMultiplayer == true)
            {
                MountedScannerEarlyProvider.SetEnabled(configured && MultiplayerMountedAgreed());
                return;
            }
            MountedScannerEarlyProvider.ApplyMissionSetting(configured && configuredFixesCorrections(), log);
        }

        private bool MultiplayerMountedAgreed() => Volatile.Read(ref multiplayerConfigured) &&
            Volatile.Read(ref multiplayerFixesCorrections) && Volatile.Read(ref agreedMounted);

        // Fixes' R3 Pre handler runs before APIShared observes the effective native wall write.
        // Full recovery has the same simulation authority in every admitted mode;
        // multiplayer additionally requires the agreed full-state repair provider.
        private bool OwnsWallPre()
        {
            if (!Active || (WorldMutationEvents.AvailableSources & WorldMutationSource.AiWall) == 0)
                return false;
            var mission = Volatile.Read(ref current);
            return GroundEnabled(mission) &&
                WorldMutationEvents.TryGetCurrentWorld(out long session, out _) && session == mission.SessionId;
        }

        private bool IdleEscapeAuthority(IdleEscapeRequest request)
        {
            var mission=Volatile.Read(ref current);
            return Ready && request!=null && GroundEnabled(mission) && mission.SessionId==request.Session &&
                generalObserver.IsActive && WorldMutationEvents.TryGetCurrentWorld(out long session,out long generation) &&
                session==request.Session && generation==request.Generation && generalObserver.GetOrderSerial(request.Before.Id)==request.OrderSerial;
        }
        private void SetSuppression(bool enabled)
        {
            if(!enabled){fixes?.SetWorkerGuardEnabled(false);return;}
            var mission=Volatile.Read(ref current);
            if(!Ready || !generalObserver.IsActive || !fixes.Ready || !GroundEnabled(mission) ||
                !WorldMutationEvents.TryGetCurrentWorld(out long session,out _) || session!=mission.SessionId)
                throw new InvalidOperationException("Rescue suppression requires the active owned admitted session.");
            fixes.SetWorkerGuardEnabled(true);
        }
        private void RecoveryTick(int tick)
        {
            var mission = Volatile.Read(ref current);
            if (mission?.Mode.IsRealMultiplayer == true)
            {
                if (Volatile.Read(ref agreedGround))
                {
                    if (!MultiplayerGroundSourcesReady)
                    {
                        ReportMultiplayerFault(GroundAgreementFeature, "runtime-sources-unavailable", tick);
                        return;
                    }
                    if (generalObserver.PendingCount != 0 && !native.RelocationAvailable)
                    {
                        ReportMultiplayerFault(GroundAgreementFeature, "pending-relocation-unavailable", tick);
                        return;
                    }
                }
                if (MultiplayerMountedAgreed() && !MountedScannerEarlyProvider.HasQualifiedCorrection)
                {
                    ReportMultiplayerFault(MountedAgreementFeature, "runtime-correction-unavailable", tick);
                    return;
                }
            }
            if(!Ready || generalObserver.HasOpenExternalCalls)return;
            generalObserver.ExpireInactivePending();
            bool enabled=GroundEnabled(mission);
            if(!enabled)
            {
                // OFF retains legacy ownership records, but performs no cleanup or native action.
                fixes.SetWorkerGuardEnabled(false);idleEscapes.Clear();return;
            }
            if((generalObserver.PendingCount==0 && workers.Supervisor.Ledger.Count==0 && idleEscapes.Count==0) ||
                !workers.AdmitTick(tick))return;
            if(!UnitMoveEvents.IsAvailable)idleEscapes.Clear();
            workers.AdvanceLegacyTick(tick); // Historical owned civilian barriers:32visits/4writes; enabled admitted sessions only.
#if SERP_DEVDIAG
            long diagnosticStarted=0;
            Shared.DevDiag.BeginBatch();Shared.DevDiag.Start(ref diagnosticStarted);
            try
            {
#endif
                Volatile.Write(ref civilianRemovalTick,1);
                try{generalObserver.Tick(tick);}
                finally{Volatile.Write(ref civilianRemovalTick,0);}
                long completed=idleEscapes.CompletedCount;
                idleEscapes.Advance(unchecked((uint)workers.TickValue)); // Existing eight-receipt budget.
                if(idleEscapes.CompletedCount!=completed)Report("IDLE_ESCAPE_ARRIVED count="+(idleEscapes.CompletedCount-completed));
                if(workers.Supervisor.Ledger.Count==0 || !workers.Ready || !enabled || !Active)return;
                SetSuppression(true);
#if SERP_DEVDIAG
                long supervisorStarted=0;Shared.DevDiag.Start(ref supervisorStarted);
#endif
                try{workers.Supervisor.Tick(workers.TickValue,32,4);}
                finally
                {
#if SERP_DEVDIAG
                    Shared.DevDiag.StopSpike(ref supervisorStarted,"rescue.tick.supervisor",2000);
#endif
                    SetSuppression(false);
                }
#if SERP_DEVDIAG
            }
            finally
            {
                Shared.DevDiag.StopSpike(ref diagnosticStarted,"rescue.tick.total.inclusive",2000);
                Shared.DevDiag.EndBatch();
            }
#endif
        }
        private void Report(string message)
        {
            try{log.LogInfo("["+DateTime.Now.ToString("HH:mm:ss.fff",CultureInfo.InvariantCulture)+"] TRAPPED_UNIT_RESCUE "+message);}catch{}
        }
        private void ReportError(string message)
        {
            try{log.LogError("["+DateTime.Now.ToString("HH:mm:ss.fff",CultureInfo.InvariantCulture)+"] TRAPPED_UNIT_RESCUE "+message);}catch{}
        }
    }
}
