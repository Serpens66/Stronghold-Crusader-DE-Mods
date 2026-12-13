using APIShared.Pathfinding;
using Pathfinding.UnitCommands;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using R3;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.Engine
{
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        private bool simulationTickRegistered;
        private FastPlayerMoveDelegate originalFastPlayerMove;
        private FastChoreDelegate originalFastTargetChore;
        private FastAppendDelegate originalFastAppend;
        private FastCommandQueue fastCommands = new FastCommandQueue();
        private readonly List<Delegate> fastCommandDelegates = new List<Delegate>();
        private HookTransaction fastCommandHooks;
        private IDisposable fastLoadSubscription, anchorMoveSubscription, anchorUnitMoveSubscription;
        private bool fastSchedulerInitialized, fastDispatching, fastLoadReady, fastSaveLoading;
        private int fastPlayerActionDepth, fastRoundRobin;
        private bool commandBoundaryFailed;
        private int? fastLastTick;
        private IntPtr fastChoreMode;
        private byte[] fastLoadedCommands;
        private FireRouteRules fireRules;
        private PlagueRouteRules plagueRules;
        private long fastQueuedCommands, fastExecutedCommands, fastCommandRetries;

        private sealed class FastPendingSearch : IDisposable
        {
            internal FastFieldLease Ground, Friendly;
            public void Dispose() { Ground?.Dispose(); Friendly?.Dispose(); Ground = Friendly = null; }
        }

        private void InstallFastCommandRuntime(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            // 196100 is a real 89-byte function, not the E8 call at 10CAE.
            // Entry span: sub rsp,48; movsxd rax,edx; lea r11,[TribeManager] (14 bytes).
            // Original six Win64 arguments retain their signed int bits on replay.
            ValidateExactBytes(memory, 0x196100, new byte[] {
                0x48,0x83,0xEC,0x48,0x48,0x63,0xC2,0x4C,0x8D,0x1D,0x12,0x06,0xB3,0x07 }, "Fast player move entry");
            originalFastPlayerMove = Marshal.GetDelegateForFunctionPointer<FastPlayerMoveDelegate>((IntPtr)(libraryBase + 0x196100));
            // APIShared already validated and owns the waypoint entry.
            originalFastAppend = runtime.ContinueQueueAppend;
            HookTransaction pending = null;
            bool registered = false;
            try
            {
                var originals = runtime.InstallTraversalCommandHooks(memory, libraryBase,
                    CaptureFastPlayerMove, ObserveFastTargetChore, AppendAfterFastPendingMove);
                originalFastPlayerMove = originals.Move;
                originalFastTargetChore = originals.Target;
                originalFastAppend = originals.Append;
                fastChoreMode = (IntPtr)(libraryBase + 0x85F8FEC);
                fastCommands.Removed += ReleaseFastPendingSearch;
                TribeCommandDispatchBoundary.BindMovement(CancelFastPlayerTarget);
                // Rooted by the Extender's process-lived event; the handler idles until the core is ready.
                anchorMoveSubscription = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(OnAnchorMoveHere);
                // Which group members Vanilla re-plans (196280) inside a group move.
                anchorUnitMoveSubscription = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(ObserveAnchorUnitMove);
                fastLoadSubscription = Shared.MissionEvents.SaveLoading.Subscribe(args =>
                {
                    if (args.IsBeforeInitialization)
                    { fastSaveLoading = true; fastCommands.Clear(); fastLoadedCommands = null; fastLoadReady = false; loadedCases = null; }
                    else
                    {
                        fastSaveLoading = false; fastLoadReady = !args.IsBeforeInitialization;
                        if (!fastLoadReady) fastLoadedCommands = null;
                    }
                });
                registered = ModSaveDataAPI.Instance.RegisterModDataHandler("Pathfinding_Serp",
                    context => context.IsSaveFile ? CaptureFastSave() : null,
                    (bytes, context) => { if (context.IsSaveFile) fastLoadedCommands = (byte[])bytes.Clone(); });
                if (!registered) throw new InvalidOperationException("Fast save handler already registered.");
                if (!simulationTickRegistered)
                {
                    if (!APIShared.Simulation.SimulationTickEvents.TryRegister(EngineHost.PluginGuid, "movement-scheduler", ProcessFastCommands, out string tickReason, 600))
                        throw new InvalidOperationException("Native simulation ticks unavailable: " + tickReason);
                    simulationTickRegistered = true;
                }
                RegisterMovementCaseSave();
                fastCommandHooks = pending;
                fastSchedulerInitialized = true;
            }
            catch
            {
                // Only a failed initialization candidate reaches this rollback.

                if (registered) ModSaveDataAPI.Instance.UnregisterModDataHandler("Pathfinding_Serp");
                fastLoadSubscription?.Dispose(); anchorMoveSubscription?.Dispose(); anchorUnitMoveSubscription?.Dispose();
                fastCommands.Removed -= ReleaseFastPendingSearch;
                // Native hooks belong to APIShared and survive failed provider initialization.
                throw;
            }
        }

        // DEVDIAG in-game check of Forbidden tile rules (option Diagnostics.RuleProbeTicks): after that
        // many simulation ticks of a map, a three-tile band across the map (x 399..401, every row except
        // the gap 380..420) is forbidden for all players. Published single routes are then counted for
        // forbidden tiles (expected 0) and for passing the band (AnchorRouting.CountRuleProbeRoute).
        private APIShared.Pathfinding.RouteTileRuleSet ruleProbe;
        private int ruleProbeElapsed;
        [System.Diagnostics.Conditional("SERP_DEVDIAG")]
        private void ProbeRouteRules()
        {
            if (settings.RuleProbeTicks <= 0 || ruleProbeElapsed > settings.RuleProbeTicks || ++ruleProbeElapsed <= settings.RuleProbeTicks) return;
            if (ruleProbe == null && !APIShared.Pathfinding.RouteTileRules.TryRegister(EngineHost.PluginGuid, "devdiag-probe", out ruleProbe, out string reason))
            { Shared.DebugLogHelper.LogError(log, "Pathfinding rule probe unavailable: " + reason); return; }
            long started = System.Diagnostics.Stopwatch.GetTimestamp(); int tiles = 0;
            for (int y = 0; y < MapWidth; y++)
            {
                if (y >= 380 && y <= 420) continue;
                for (int x = 399; x <= 401; x++)
                    if (ruleProbe.Set(x, y, APIShared.Pathfinding.RouteTileEffect.Forbidden)) tiles++;
            }
            Shared.DebugLogHelper.LogInfo(log, $"Pathfinding rule probe set: forbiddenTiles={tiles} ms={AnchorMs(System.Diagnostics.Stopwatch.GetTimestamp() - started)}.");
        }

        // DEVDIAG in-game timing of full cursor topology builds (option Diagnostics.TopologyProbeTicks):
        // after that many ticks of a map, every player's topology is rebuilt once with the table-based
        // build (kept) and once with the per-tile path (discarded); one deliberate lag in DEVDIAG runs.
        private int topologyProbeElapsed;
        [System.Diagnostics.Conditional("SERP_DEVDIAG")]
        private void ProbeCursorTopology()
        {
            if (settings.TopologyProbeTicks <= 0 || topologyProbeElapsed > settings.TopologyProbeTicks || ++topologyProbeElapsed <= settings.TopologyProbeTicks) return;
            for (int player = 1; player <= 8; player++)
            {
                runtime.cursorTopologies.Remove(player);
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                CursorTopology kept = EnsureCursorTopology(player);
                long table = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                runtime.cursorTopologies.Remove(player);
                var perTile = EnsureCursorTopology(player, false);
                started = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int tile = 0; tile < NativeTileCount; tile++) UpdateCursorBoundary(perTile, player, tile);
                long slow = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                runtime.cursorTopologies[player] = kept;
                bool Same(Dictionary<int, long[]> x, Dictionary<int, long[]> y)
                {
                    if (x.Count != y.Count) return false;
                    foreach (KeyValuePair<int, long[]> e in x)
                    {
                        if (!y.TryGetValue(e.Key, out long[] o) || o.Length != e.Value.Length) return false;
                        for (int i = 0; i < o.Length; i++) if (o[i] != e.Value[i]) return false;
                    }
                    return true;
                }
                Shared.DebugLogHelper.LogInfo(log, $"Pathfinding topology probe: player={player} tableMs={AnchorMs(table)} perTileMs={AnchorMs(slow)} " +
                    $"boundaries={kept.Boundaries.Count}/{perTile.Boundaries.Count} same={Same(kept.Boundaries, perTile.Boundaries)}.");
            }
        }

        // DEVDIAG in-game check of route cost rules (option Diagnostics.MoatCostProbeTicks): a
        // RouteSearchEvents observer, registered once, makes moat edges 50 times as expensive as ground
        // edges from that many ticks of a map on; the anchor breakdown's moatRoutes and costRules
        // counters show whether group moves stop crossing moats.
        private int moatCostProbeElapsed; private bool moatCostProbeActive, moatCostProbeRegistered;
        [System.Diagnostics.Conditional("SERP_DEVDIAG")]
        private void ProbeMoatCost()
        {
            if (settings.MoatCostProbeTicks <= 0 || moatCostProbeActive || ++moatCostProbeElapsed <= settings.MoatCostProbeTicks) return;
            if (!moatCostProbeRegistered)
            {
                moatCostProbeRegistered = APIShared.Pathfinding.RouteSearchEvents.TryRegister(EngineHost.PluginGuid, "devdiag-moat-cost",
                    e => { if (moatCostProbeActive) e.MoatEdgeCost = Math.Min(e.Context.MaximumEdgeCost, e.GroundEdgeCost * 50); }, null, out string reason);
                if (!moatCostProbeRegistered) { Shared.DebugLogHelper.LogError(log, "Pathfinding moat cost probe unavailable: " + reason); return; }
            }
            moatCostProbeActive = true;
            Shared.DebugLogHelper.LogInfo(log, "Pathfinding moat cost probe active: moat edges cost 50 ground edges.");
        }

        private bool fireRulesActive, plagueRulesActive;

        // A new mission's frozen values; the map has not started loading yet. Rule sets, hooks and subscriptions
        // stay registered for the process, only their activity and policies follow the mission.
        internal void ApplyMissionOptions(EngineOptions next)
        {
            settings = next;
            ApplyHazardOptions();
        }

        private void ApplyHazardOptions()
        {
            bool core = enabled && settings.EnablePathfindingCore && anchorAvailable;
            fireRulesActive = core && settings.AvoidFire && fireRules != null;
            // Re-plan 3 steps before the hazard; the detour rule is shared, the wait time is each hazard's own (40 ticks per second).
            RouteReplanPolicy firePolicy = fireRulesActive
                ? new RouteReplanPolicy(3, settings.FireDetourPercent, settings.FireDetourMinTiles, settings.FireWaitSeconds * 40) : null;
            fireRules?.SetPolicy(firePolicy);
            if (!fireRulesActive) fireRules?.Reset();
            fireAbortPolicy = fireEscapePolicy = firePolicy;
            fireEscapeActive = fireRulesActive && settings.EscapeFire;
            fireReturnTicks = settings.FireReturnSeconds * 40;
            plagueRulesActive = core && settings.AvoidPlague && plagueRules != null;
            RouteReplanPolicy plaguePolicy = plagueRulesActive
                ? new RouteReplanPolicy(3, settings.FireDetourPercent, settings.FireDetourMinTiles, settings.PlagueWaitSeconds * 40) : null;
            plagueRules?.SetPolicy(plaguePolicy);
            if (!plagueRulesActive) plagueRules?.Reset();
            plagueAbortPolicy = plagueEscapePolicy = plaguePolicy;
            plagueEscapeActive = plagueRulesActive && settings.EscapePlague;
            plagueEscapeRaised = settings.EscapePlagueRaised;
            plagueReturnTicks = settings.PlagueReturnSeconds * 40;
        }

        // After InitializeAnchor; anchor mode only: the core is the engine that reads the fire rules.
        private void RegisterFireRouteRules(ReadOnlySpan<byte> memory, ulong moduleBase)
        {
            if (!anchorAvailable || fireRules != null) return;
            var fire = new FireRouteRules(fireTiles);
            // Fail-closed for this feature only: without validated effect anchors no rule is registered.
            if (fire.TryBind(memory, moduleBase, log, out string reason) && fire.TryRegister(EngineHost.PluginGuid, null, out reason))
            {
                fireRules = fire;
                Shared.DebugLogHelper.LogInfo(log, $"Pathfinding fire route rules registered; replanning={settings.AnchorSingleMoves} escape={settings.EscapeFire} " +
                    $"waitSeconds={settings.FireWaitSeconds} returnSeconds={settings.FireReturnSeconds} detour={settings.FireDetourPercent}%/{settings.FireDetourMinTiles}.");
            }
            else Shared.DebugLogHelper.LogError(log, "Pathfinding fire route rules unavailable: " + reason);
        }

        // After RegisterFireRouteRules; anchor mode only, like fire. The plague rules read the same effect
        // records (bound here when AvoidFire is off) and decide damage with the native terrain layers.
        private void RegisterPlagueRouteRules(ReadOnlySpan<byte> memory, ulong moduleBase)
        {
            if (!anchorAvailable || plagueRules != null) return;
            var binder = fireRules ?? new FireRouteRules(new HazardTileSet());
            string reason = null;
            if (binder.Effects == null && !binder.TryBind(memory, moduleBase, log, out reason))
            { Shared.DebugLogHelper.LogError(log, "Pathfinding plague route rules unavailable: " + reason); return; }
            var model = new PlagueDamageModel(new PlagueRouteRules.NativeTerrain(runtime.tileFlags, runtime.nativeHeightLayer, runtime.nativeBuildingLayer));
            var plague = new PlagueRouteRules(plagueTiles, plagueNear, model, APIShared.ApiShared.ForMod(EngineHost.PluginGuid));
            plague.Bind(binder.Effects);
            if (!plague.TryRegister(EngineHost.PluginGuid, null, out reason))
            { Shared.DebugLogHelper.LogError(log, "Pathfinding plague route rules unavailable: " + reason); return; }
            plagueRules = plague; plagueModel = model;
            Shared.DebugLogHelper.LogInfo(log, $"Pathfinding plague route rules registered; replanning={settings.AnchorSingleMoves} escape={settings.EscapePlague} " +
                $"escapeRaised={settings.EscapePlagueRaised} waitSeconds={settings.PlagueWaitSeconds} returnSeconds={settings.PlagueReturnSeconds} " +
                "heightPolicy=APIShared (Vanilla while no owner enables a surface).");
        }

        // Open movement cases (MovementCaseSave) in their own versioned record beside the Fast queue's raw
        // entry. Registered last and once: the registration lives for the process and cannot be rolled
        // back, so its callbacks idle until the scheduler is initialized. Without it (another registration
        // took the identifier) the cases are not saved, as before: logged, the runtime stays published.
        // Simulation relevant: every peer must load the same cases, so APIShared compares the record
        // before a multiplayer save loads.
        private bool caseSaveRegistered;
        private void RegisterMovementCaseSave()
        {
            if (caseSaveRegistered) return;
            var registration = new APIShared.Savegames.VersionedSaveDataRegistration(EngineHost.PluginGuid, CaseSaveIdentifier,
                CaseRecordVersion, CaseRecordMinimumReader, CaseEntries,
                writer => { if (!fastSchedulerInitialized) return false; CaptureMovementCases(writer.Write); return true; },
                ObserveMovementCaseLoad) { SimulationRelevant = true };
            caseSaveRegistered = APIShared.Savegames.VersionedSaveData.TryRegister(registration, out _, out string reason);
            if (!caseSaveRegistered) Shared.DebugLogHelper.LogError(log, "Pathfinding movement cases are not saved: " + reason);
        }

        // Once at the end of every archive load, before its first simulation tick (ProcessFastCommands applies it).
        private void ObserveMovementCaseLoad(APIShared.Savegames.VersionedSaveLoad load)
        {
            var status = load.Status;
            StageMovementCases(status == APIShared.Savegames.VersionedSaveLoadStatus.Restored ? load.Entries : null);
            DiagMovementCaseLoad(load.RecordVersion, loadedCases);
            if (status != APIShared.Savegames.VersionedSaveLoadStatus.Restored && status != APIShared.Savegames.VersionedSaveLoadStatus.NoRecord &&
                status != APIShared.Savegames.VersionedSaveLoadStatus.OutOfScope)
                Shared.DebugLogHelper.LogWarning(log, $"Pathfinding saved movement cases not used ({status}): {load.Detail}");
        }

        private void ReleaseFastPendingSearch(FastPendingCommand command)
        { (command.SearchState as IDisposable)?.Dispose(); command.SearchState = null; }

        private byte[] CaptureFastSave()
        {
            if (fastLoadReady && fastLoadedCommands != null)
            {
                // Saving a paused, just-loaded game may precede its first simulation tick.
                var staged = new FastCommandQueue(); staged.Load(fastLoadedCommands); return staged.Save();
            }
            return fastCommands.Save();
        }

        private List<FastUnitIdentity> CaptureFastMembers(int tribeId, bool groundAttackOnly = false,
            TribeIssueOrderWithTargetEventArgs attack = null)
        {
            var result = new List<FastUnitIdentity>();
            if (!runtime.TryCaptureOrderedActiveGroupUnits(runtime.nativeTribeManager, tribeId, out int[] ids)) return result;
            foreach (int id in ids)
                if (APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId != 0 &&
                    (!groundAttackOnly || NativeGroundAttackAdmission.CanReceive(in *unit)) &&
                    (attack == null || !runtime.HasProvedAttackUnitExclusion(attack, id, unit->r_GlobalId)))
                    result.Add(new FastUnitIdentity(id, unit->r_GlobalId));
            result.Sort(); return result;
        }

        private bool TryGetFastMember(FastUnitIdentity identity, int player, out GameUnit* unit)
        {
            return APIShared.UnitAccess.TryGetById(identity.Id, out unit, out _) && unit != null &&
                unit->r_GlobalId == identity.Global && APIShared.UnitAccess.IsReallyAlive(unit) &&
                unit->r_ControllableForPlayerId == player;
        }

        private void CaptureFastPlayerMove(IntPtr manager, int tribeId, int x, int y, int patrol, int flags)
        {
            try { if (TryCaptureFastPlayerMove(tribeId, x, y, patrol, flags)) return; }
            catch (Exception ex) { fastCaptureCounts[12]++; runtime.TryLogDiagnosticFailure("fast-capture", ex); }
            // An ordinary player move (not queued, no patrol): the replan watch may repeat it; a queued one it
            // never repeats (ObserveTribeOrder).
            int previous = playerMoveTribe, previousQueued = playerQueuedTribe;
            if (patrol == 0)
            {
                if (QueueNativeContract.TryDecodeQueuedMoveType(flags, out _)) playerQueuedTribe = tribeId;
                else playerMoveTribe = tribeId;
            }
            // No catch around Original: a failing native invocation must never be replayed.
            try { originalFastPlayerMove(manager, tribeId, x, y, patrol, flags); }
            finally { playerMoveTribe = previous; playerQueuedTribe = previousQueued; }
        }

        private bool RejectFastCapture(int reason) { fastCaptureCounts[reason]++; return false; }

        private bool TryCaptureFastPlayerMove(int tribeId, int x, int y, int patrol, int flags)
        {
            // Support metric (fast-performance line): calls, captures and the first failing condition.
            fastCaptureCounts[0]++;
            if (!Enabled || !runtime.TraversalEnabled || !fastSchedulerInitialized || fastDispatching)
                return RejectFastCapture(2);
            // Anchor mode serves group moves synchronously at 11B520 (OnAnchorMoveHere); no deferral.
            if (anchorAvailable) return RejectFastCapture(11);
            if (QueueNativeContract.TryDecodeQueuedMoveType(flags, out _))
                return RejectFastCapture(3);
            if ((uint)x >= MapWidth || (uint)y >= MapWidth)
                return RejectFastCapture(4);
            if (!GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_AliveState != AliveState.IsAlive)
                return RejectFastCapture(5);
            if (!GamePlayerManagerAPI.Instance.IsPlayerIdValid(tribe->r_PlayerIdOwner) ||
                GamePlayerManagerAPI.Instance.IsAIPlayer(tribe->r_PlayerIdOwner))
                return RejectFastCapture(6);
            List<FastUnitIdentity> members = CaptureFastMembers(tribeId);
            if (members.Count == 0) return RejectFastCapture(7);
            fastCommands.Supersede(members);
            bool ordinary = patrol == 0;
            int target = GameTileManagerAPI.Instance.GetTileId(x, y);
            bool needsSearch = false, capable = false;
            foreach (FastUnitIdentity member in members)
            {
                if (!TryGetFastMember(member, tribe->r_PlayerIdOwner, out GameUnit* unit) || !runtime.CanDigMoat(unit)) continue;
                capable = true;
                GetNativeMovementStart(unit, out int sx, out int sy);
                if ((uint)sx >= MapWidth || (uint)sy >= MapWidth ||
                    !IsSamePositiveGroundRegion(GameTileManagerAPI.Instance.GetTileId(sx, sy), target)) needsSearch = true;
            }
            if (!ordinary) return RejectFastCapture(8);
            if (!capable) return RejectFastCapture(9);
            if (!needsSearch) return RejectFastCapture(10);
            fastCaptureCounts[1]++;
            fastCommands.Enqueue(tribe->r_PlayerIdOwner, tribeId, tribe->r_GlobalId,
                x, y, patrol, flags, CaptureCurrentGameTick(), members);
            fastQueuedCommands++;
            return true;
        }

        private void ObserveFastTargetChore()
        {
            bool execute = fastChoreMode != IntPtr.Zero && Marshal.ReadInt32(fastChoreMode) == 0;
            if (execute) fastPlayerActionDepth++;
            try { originalFastTargetChore(); }
            finally { if (execute) fastPlayerActionDepth--; }
        }

        private void CancelFastPlayerTarget(TribeIssueOrderWithTargetEventArgs args)
        {
            // Only the final accepted target order replaces the move, never a queued/vetoed Pre.
            if (args.Phase == EventHookPhase.Pre && anchorAvailable && Environment.CurrentManagedThreadId == anchorSimThread)
            {
                try { ObserveTribeOrder(args.TribeId, false, 0, 0, 0, false, TribeMoveType.NoChange); }
                catch (Exception ex) { runtime.TryLogDiagnosticFailure("replan-order", ex); }
            }
            if (!fastSchedulerInitialized || fastDispatching || fastPlayerActionDepth == 0 || args.Phase != EventHookPhase.Pre) return;
            try
            {
                var members = CaptureFastMembers(args.TribeId, args.AICommand == TribeAICommand.AttackTilePosition,
                    args.AICommand == TribeAICommand.AttackUnit ? args : null);
                fastCommands.Supersede(members);
                foreach (var member in members) fastUnitDistributions.Remove(member);
            }
            catch (Exception ex) { runtime.TryLogDiagnosticFailure("fast-replacement", ex); }
        }

        private void AppendAfterFastPendingMove(IntPtr manager, int tribeId, ushort x, ushort y, int index, short mode)
        {
            try { if (TryHoldFastWaypoint(tribeId, x, y, index, mode)) return; }
            catch (Exception ex) { runtime.TryLogDiagnosticFailure("fast-waypoint-capture", ex); }
            originalFastAppend(manager, tribeId, x, y, index, mode);
        }

        private bool TryHoldFastWaypoint(int tribeId, ushort x, ushort y, int index, short mode)
        {
            // 8C5F0 increments the separate input counter when staging the click,
            // independently of 11B520 execution. Preserve all decoded slot arguments.
            if (!fastDispatching && fastSchedulerInitialized && (uint)index < 10 && x < MapWidth && y < MapWidth &&
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null)
            {
                var members = CaptureFastMembers(tribeId);
                if (fastCommands.HasPredecessor(members))
                {
                    fastCommands.AppendWaypoint(tribe->r_PlayerIdOwner, tribeId, tribe->r_GlobalId,
                        x, y, index, mode, CaptureCurrentGameTick(), members);
                    return true;
                }
            }
            return false;
        }

        private void ProcessFastCommands(int tick)
        {
            if (!fastSchedulerInitialized || fastDispatching || fastSaveLoading || movementRepairing || tick == fastLastTick) return;
            if (!TribeCommandDispatchBoundary.IsAvailable)
            {
                // A later IL rebuild lost the acceptance boundary. Stop automatic
                // outputs on the simulation thread; never replay unobserved old orders.
                if (commandBoundaryFailed) return;
                commandBoundaryFailed = true;
                enabled = false;
                fastCommands.Clear();
                fastUnitDistributions.Clear();
                ResetReplanWatch();
                ResetFireEscapes();
                return;
            }
            fastLastTick = tick;
            try
            {
                if (fastLoadReady && fastLoadedCommands != null)
                {
                    byte[] staged = fastLoadedCommands; fastLoadedCommands = null; fastLoadReady = false;
                    fastCommands.Load(staged);
                }
                // Saved movement cases before this tick's replan watch and escape tick read them.
                if (loadedCases != null) ApplyLoadedMovementCases();
                if ((tick & 63) == 0 && fastUnitDistributions.Count != 0)
                    foreach (var identity in new List<FastUnitIdentity>(fastUnitDistributions.Keys))
                        if (!TryGetFastMember(identity, fastUnitDistributions[identity].Player, out _))
                            fastUnitDistributions.Remove(identity);
                if (runtime.TraversalEnabled) PrebuildCursorTopologies();
                // Anchor mode prepares masks and computes queued tasks even without new commands.
                if (runtime.EngineEnabled)
                {
                    // Tick-based and from simulation state only, so every peer requests alike.
                    if (AnchorPlayerScanDue(tick)) RequestAnchorMasksForPlayers(ScanAnchorPlayers());
                    AnchorTick(tick);
                    ReplanTick(tick);
                    // After AnchorTick: this tick's fire changes are read at the next tick, also on a
                    // new map, where AnchorTick starts following the journal from its current end.
                    if (fireRulesActive) fireRules?.Tick(tick);
                    if (plagueRulesActive && plagueRules != null) { plagueRules.Tick(tick); plagueCloudCount = plagueRules.Clouds; plaguePolicyActive = plagueRules.PolicyActive; }
                    FireEscapeTick(tick);
                    ProbeRouteRules();
                    ProbeMoatCost();
                    ProbeCursorTopology();
                }
                if (fastCommands.Commands.Count == 0) return;
                if (!runtime.TraversalEnabled)
                {
                    foreach (FastPendingCommand command in new List<FastPendingCommand>(fastCommands.Commands))
                        if (!fastCommands.HasPredecessor(command.Members, command.Sequence)) DispatchFastCommand(command);
                    return;
                }
                RefreshFastRouting(GetFastRouting(false));
                int budget = 8192;
                var active = new List<FastPendingCommand>();
                const int capacity = 4;
                foreach (FastPendingCommand command in fastCommands.Commands)
                { active.Add(command); if (active.Count == capacity) break; }
                int idle = 0;
                while (budget > 0 && active.Count != 0 && idle < active.Count)
                {
                    int index = fastRoundRobin % active.Count;
                    fastRoundRobin = (index + 1) % active.Count;
                    FastPendingCommand command = active[index]; int before = budget;
                    int slice = Math.Min(1024, budget), sliceBefore = slice;
                    bool ready = AdvanceFastCommand(command, ref slice);
                    budget -= sliceBefore - slice;
                    if (ready)
                    {
                        DispatchFastCommand(command); active.RemoveAt(index); idle = 0;
                    }
                    else if (budget == before) idle++; else idle = 0;
                }
            }
            catch (Exception ex) { fastCommandRetries++; runtime.TryLogDiagnosticFailure("fast-scheduler-retry", ex); }
            finally { if ((tick & 255) == 0) LogAndResetFastMoatMetrics(); }
        }

        private bool AdvanceFastCommand(FastPendingCommand command, ref int budget)
        {
            command.Members.RemoveAll(member => !TryGetFastMember(member, command.Player, out _));
            if (command.Members.Count == 0) { fastCommands.Remove(command); return true; }
            if (command.IsWaypoint) return !fastCommands.HasPredecessor(command.Members, command.Sequence);
            var search = command.SearchState as FastPendingSearch;
            if (search == null) command.SearchState = search = new FastPendingSearch();
            FastRoutingState state = GetFastRouting(false);
            RefreshFastRouting(state);
            int target = command.Y * MapWidth + command.X;
            bool pending = false;
            foreach (FastUnitIdentity member in command.Members)
            {
                if (!TryGetFastMember(member, command.Player, out GameUnit* unit) || !runtime.CanDigMoat(unit)) continue;
                GetNativeMovementStart(unit, out int x, out int y);
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int start = y * MapWidth + x;
                search.Ground = search.Ground ?? state.Pool.Acquire(new FastFieldKey(command.Player, target, true));
                FastRouteStatus ground = search.Ground?.Field.Status(start, int.MaxValue) ?? FastRouteStatus.Pending;
                if (ground == FastRouteStatus.Pending)
                {
                    long before = search.Ground?.Field.Work ?? 0;
                    ground = AdvanceFastField(search.Ground, start, Math.Min(1024, budget), int.MaxValue);
                    budget -= (int)((search.Ground?.Field.Work ?? 0) - before);
                }
                if (ground == FastRouteStatus.Pending) { pending = true; break; }
                if (ground == FastRouteStatus.Found) continue;
                search.Friendly = search.Friendly ?? state.Pool.Acquire(new FastFieldKey(command.Player, target, false));
                FastRouteStatus friendly = search.Friendly?.Field.Status(start) ?? FastRouteStatus.Pending;
                if (friendly == FastRouteStatus.Pending)
                {
                    long before = search.Friendly?.Field.Work ?? 0;
                    friendly = AdvanceFastField(search.Friendly, start, Math.Min(1024, budget));
                    budget -= (int)((search.Friendly?.Field.Work ?? 0) - before);
                }
                if (friendly == FastRouteStatus.Pending) { pending = true; break; }
            }
            return !pending;
        }

        // Anchor mode (AnchorRouting.cs): Pre/Post of the Extender's 11B520 event. Group moves of
        // human and AI players with a complete mask get tasks, computed at the first unit query.
        private void OnAnchorMoveHere(TribeIssueOrderMoveHereEventArgs args)
        {
            if (!anchorAvailable) return;
            try
            {
                if (args.Phase != EventHookPhase.Pre)
                {
                    EndAnchorFrame(args.TribeId);
                    if (anchorEndedUnreached != 0) LogAnchorUnreached();
                    return;
                }
                // A command-boundary veto (including Forbidden targets) still reaches this
                // later subscriber, but the Extender emits no Post. Preserve the prior order
                // and any enclosing frame instead of opening an unfinishable child frame.
                if (args.SkipOriginalFunction) return;
                // The replan watch repeats only a tribe's last observed order (simulation thread only).
                if (Environment.CurrentManagedThreadId == anchorSimThread)
                    ObserveTribeOrder(args.TribeId, true, args.TileX, args.TileY, args.IsPatrolPath, args.IsNewOrder, args.MoveType,
                        QueueNativeContract.TryDecodeQueuedMoveType((int)args.MoveType, out _));
                // A skipped original raises no Post; other threads (UI probes) keep Vanilla.
                AnchorTaskSpec digger = null, ground = null; int[] memberIds = null;
                var surfaceSpecs = new AnchorTaskSpec[6];
                if (!args.SkipOriginalFunction && runtime.EngineEnabled &&
                    Environment.CurrentManagedThreadId == anchorSimThread)
                {
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    TryCaptureAnchorMoveSpecs(args.TribeId, args.TileX, args.TileY, out digger, out ground, out memberIds, surfaceSpecs);
                    long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                    if (digger != null || ground != null) { anchorPreTicks += elapsed; anchorPreMaxTicks = Math.Max(anchorPreMaxTicks, elapsed); }
                }
                BeginAnchorFrame(args.TribeId, 0, 0, memberIds, digger, ground, surfaceSpecs);
            }
            catch (Exception ex) { runtime.TryLogDiagnosticFailure("anchor-move", ex); }
        }

        private void ObserveAnchorUnitMove(UnitMoveHereEventArgs args)
        {
            if (args.Phase == EventHookPhase.Pre) MarkAnchorUnit(args.UnitId);
            else ObserveReplanMove(args);
        }

        // Members a group move never re-planned keep their previous order; bounded per map.
        private void LogAnchorUnreached()
        {
            int unreached = anchorEndedUnreached; anchorEndedUnreached = 0;
            if (anchorUnreachedLogs >= 40 || !Shared.DebugLogHelper.DiagnosticsEnabled) return;
            anchorUnreachedLogs++;
            var sample = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(unreached, anchorUnreachedSample.Length); i++)
            {
                int id = anchorUnreachedSample[i];
                sample.Append(' ').Append(id);
                if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) { sample.Append(":missing"); continue; }
                sample.Append(':').Append(unit->r_UnitChimp).Append('@').Append(unit->r_CurrentTilePositionX).Append(',')
                    .Append(unit->r_CurrentTilePositionY).Append("/tribe=").Append(unit->r_TribeId)
                    .Append("/player=").Append(unit->r_ControllableForPlayerId).Append("/alive=").Append((int)unit->r_AliveState);
            }
            Shared.DebugLogHelper.LogInfo(log, $"Pathfinding anchor-move-unreached tribe={anchorEndedTribe} members={anchorEndedMembers} " +
                $"unreached={unreached} sample=[{sample.ToString().Trim()}].");
        }

        // Bit p is set when player p controls at least one living unit.
        // Cursor topologies of all players with units, built one player per tick on the first ticks of a
        // map (load catch-up, before the mission is ready to play) instead of on first use in play: a first
        // build took 121-139 ms in 4 of 79 stress runs (user decision 30.10.2026: build at map start).
        // Later region generation changes still rebuild on use (table build, reused graphs). Built from
        // simulation state on the simulation thread, like the lazy build, so peers keep equal topologies.
        private int cursorPrebuildEpoch = int.MinValue, cursorPrebuildMask;
        private void PrebuildCursorTopologies()
        {
            if (cursorPrebuildEpoch != runtime.mapEpoch) { cursorPrebuildEpoch = runtime.mapEpoch; cursorPrebuildMask = ScanAnchorPlayers(); }
            if (cursorPrebuildMask == 0 || runtime.nativePathManager == IntPtr.Zero) return;
            int player = 1;
            while ((cursorPrebuildMask & (1 << player)) == 0) player++;
            cursorPrebuildMask &= ~(1 << player);
            EnsureCursorTopology(player);
        }

        private int ScanAnchorPlayers()
        {
            int mask = 0, alive = 0;
            foreach (int id in APIShared.UnitAccess.GetAllReallyAliveUnits())
                if (APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null)
                {
                    alive++;
                    int player = unit->r_ControllableForPlayerId;
                    if (player >= 1 && player <= 8) mask |= 1 << player;
                }
            // Load of the scenario, for the anchor breakdown (largest scan of the window).
            anchorAliveUnits = Math.Max(anchorAliveUnits, alive);
            return mask;
        }

        // One task per terrain/cost policy and effective surface class. Starts of different
        // movement capabilities never share a field, including the early group-single queries.
        private void TryCaptureAnchorMoveSpecs(int tribeId, int x, int y, out AnchorTaskSpec digger,
            out AnchorTaskSpec ground, out int[] memberIds, AnchorTaskSpec[] surfaceSpecs = null)
        {
            digger = ground = null; memberIds = null;
            if ((uint)x >= MapWidth || (uint)y >= MapWidth ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_AliveState != AliveState.IsAlive) return;
            int player = tribe->r_PlayerIdOwner;
            if (!GamePlayerManagerAPI.Instance.IsPlayerIdValid(player)) return;
            bool ai = GamePlayerManagerAPI.Instance.IsAIPlayer(player);
            RequestAnchorMask(player);
            if (!AnchorReady(player)) { anchorMaskPendingMoves++; return; }
            List<FastUnitIdentity> members = CaptureFastMembers(tribeId);
            memberIds = new int[members.Count];
            var starts = new List<int>[6];
            var groundCosts = new long[3]; var moatCosts = new long[3];
            for (int i = 0; i < members.Count; i++)
            {
                FastUnitIdentity member = members[i]; memberIds[i] = member.Id;
                if (!TryGetFastMember(member, player, out GameUnit* unit)) continue;
                GetNativeMovementStart(unit, out int sx, out int sy);
                if ((uint)sx >= MapWidth || (uint)sy >= MapWidth) continue;
                int native = sy * MapWidth + sx, cx = unit->r_CurrentTilePositionX, cy = unit->r_CurrentTilePositionY;
                int current = (uint)cx < MapWidth && (uint)cy < MapWidth ? cy * MapWidth + cx : native;
                RouteSurfaceClass surface = runtime.ResolveMovementSurface(unit);
                int groundSlot = SurfaceSlot(true, surface), weightedSlot = SurfaceSlot(false, surface);
                List<int> dry = starts[groundSlot] ?? (starts[groundSlot] = new List<int>());
                dry.Add(native); if (current != native) dry.Add(current);
                if (!AnchorDigger(unit)) continue;
                List<int> wet = starts[weightedSlot] ?? (starts[weightedSlot] = new List<int>());
                wet.Add(native); if (current != native) wet.Add(current);
                if (groundCosts[(int)surface] == 0 && runtime.TryCaptureWeightedMovementCostProfile(unit, out WeightedMovementCostProfile profile, out _))
                { groundCosts[(int)surface] = profile.GetEdgeFixedCost(false); moatCosts[(int)surface] = profile.GetEdgeFixedCost(true); }
            }
            bool any = false;
            for (int slot = 0; slot < starts.Length; slot++)
            {
                if (starts[slot] == null || starts[slot].Count == 0) continue;
                RouteSurfaceClass surface = (RouteSurfaceClass)(slot / 2); bool dry = (slot & 1) != 0;
                long cost = dry ? 1 : groundCosts[(int)surface];
                if (cost <= 0) continue;
                var spec = new AnchorTaskSpec { Player = player, Anchor = y * MapWidth + x,
                    Ground = cost, Moat = dry ? 0 : moatCosts[(int)surface], Starts = starts[slot].ToArray(), Surface = surface };
                if (surfaceSpecs != null) surfaceSpecs[slot] = spec;
                if (slot == 0) digger = spec; else if (slot == 1) ground = spec;
                any = true;
            }
            if (any) { if (ai) anchorAiMoves++; else anchorHumanMoves++; }
        }

        private bool DispatchFastCommand(FastPendingCommand command)
        {
            // Validate again before rebinding units. The delayed command may predate a new rule.
            if (!command.IsWaypoint && runtime.EngineEnabled &&
                RouteTileRules.GetEffect(command.X, command.Y, command.Player, out _) == RouteTileEffect.Forbidden)
            {
                fastCommands.Remove(command);
                return true;
            }
            command.Members.RemoveAll(member => !TryGetFastMember(member, command.Player, out _));
            if (command.Members.Count == 0) { fastCommands.Remove(command); return true; }
            var groups = new SortedDictionary<int, List<FastUnitIdentity>>();
            foreach (FastUnitIdentity member in command.Members)
            {
                if (!TryGetFastMember(member, command.Player, out GameUnit* unit)) continue;
                int tribe = unit->r_TribeId;
                if (!groups.TryGetValue(tribe, out var list)) groups.Add(tribe, list = new List<FastUnitIdentity>());
                list.Add(member);
            }
            bool previous = fastDispatching; fastDispatching = true;
            try
            {
                foreach (var group in groups)
                {
                    NativeWaypointQueueSnapshot inheritedQueue = null;
                    if (command.IsWaypoint && !TryCaptureNativeWaypointQueue(group.Key, command.Player, out inheritedQueue))
                    { fastCommandRetries++; return false; }
                    if (!TryBindFastDispatchGroup(command.Player, group.Key, group.Value, out int tribe))
                    { fastCommandRetries++; return false; }
                    if (command.IsWaypoint)
                    {
                        if (tribe != group.Key) RestoreNativeWaypointQueue(tribe, inheritedQueue);
                        originalFastAppend(runtime.nativeTribeManager, tribe, (ushort)command.X, (ushort)command.Y, command.MoveFlags, (short)command.Patrol);
                    }
                    else runtime.DispatchPlayerMove((IntPtr)runtime.nativeUnitManager, tribe, command.X, command.Y, command.Patrol, command.MoveFlags);
                    foreach (FastUnitIdentity member in group.Value) command.Members.Remove(member);
                }
                fastMaximumQueueWaitTicks = Math.Max(fastMaximumQueueWaitTicks,
                    Math.Max(0L, (long)CaptureCurrentGameTick() - command.EnqueuedTick));
                fastCommands.Remove(command); fastExecutedCommands++; return true;
            }
            finally { fastDispatching = previous; }
        }

        private bool TryBindFastDispatchGroup(int player, int originalId, List<FastUnitIdentity> members, out int tribeId)
        {
            tribeId = originalId;
            var tribes = GameTribeManagerAPI.Instance;
            GameTribe* original = null;
            if (originalId > 0 && (!tribes.TryGetTribeById(originalId, out original) || original == null ||
                original->r_AliveState != AliveState.IsAlive || original->r_PlayerIdOwner != player)) return false;
            var before = new List<FastGroupMemberSnapshot>();
            foreach (var member in members)
            {
                if (!TryGetFastMember(member, player, out GameUnit* unit) || unit->r_TribeId != originalId ||
                    (originalId > 0 && !FastGroupContains(originalId, member.Id))) return false;
                before.Add(new FastGroupMemberSnapshot { Identity = member, Leader = unit->r_TribeLeaderUnitId,
                    Ordinal = unit->UnknownAIFlag, GroupGlobal = unit->N000000AF });
            }
            if (original != null && original->r_UnitsInGroup == members.Count) return true;
            ushort previousLeader = original == null ? (ushort)0 : original->r_LeaderUnitId;
            uint previousGlobal = original == null ? 0 : original->r_GlobalId;
            long created = tribes.Create(player, false);
            if (created <= 0 || created >= MaximumTribeCount) return false;
            int destination = (int)created;
            bool committed = false;
            try
            {
                if (!tribes.TryGetTribeById(destination, out GameTribe* candidate) || candidate == null ||
                    candidate->r_AliveState != AliveState.IsAlive || candidate->r_PlayerIdOwner != player || candidate->r_UnitsInGroup != 0)
                    return false;
                if (originalId > 0) tribes.SetStance(destination, tribes.GetStance(originalId));
                foreach (FastUnitIdentity member in members)
                {
                    if (!TryGetFastMember(member, player, out GameUnit* unit) || unit->r_TribeId != originalId ||
                        (originalId > 0 && (!tribes.UnassignUnit(originalId, member.Id) ||
                         !TryGetFastMember(member, player, out unit) || unit->r_TribeId != 0 || FastGroupContains(originalId, member.Id))) ||
                        !tribes.AssignUnit(destination, member.Id) || !TryGetFastMember(member, player, out unit) ||
                        unit->r_TribeId != destination || !FastGroupContains(destination, member.Id)) return false;
                }
                committed = true; tribeId = destination; return true;
            }
            finally
            {
                if (!committed)
                {
                    bool restored = true;
                    foreach (var snapshot in before)
                    {
                        try
                        {
                            if (!TryGetFastMember(snapshot.Identity, player, out GameUnit* unit)) { restored = false; continue; }
                            if (unit->r_TribeId == destination) tribes.UnassignUnit(destination, snapshot.Identity.Id);
                            if (unit->r_TribeId == 0 && originalId > 0) tribes.AssignUnit(originalId, snapshot.Identity.Id);
                            if (unit->r_TribeId != originalId || (originalId > 0 && !FastGroupContains(originalId, snapshot.Identity.Id)))
                            { restored = false; continue; }
                            // Restore the additional 11D370 writes, not only the membership ID.
                            unit->r_TribeLeaderUnitId = snapshot.Leader;
                            unit->UnknownAIFlag = snapshot.Ordinal; unit->N000000AF = snapshot.GroupGlobal;
                        }
                        catch (Exception ex) { restored = false; runtime.TryLogDiagnosticFailure("fast-group-rollback", ex); }
                    }
                    if (restored && originalId > 0 && tribes.TryGetTribeById(originalId, out original) && original != null &&
                        original->r_GlobalId == previousGlobal)
                    {
                        original->r_LeaderUnitId = previousLeader;
                        foreach (var member in CaptureFastMembers(originalId))
                            if (TryGetFastMember(member, player, out GameUnit* unit)) unit->r_TribeLeaderUnitId = previousLeader;
                    }
                    // A partially restored group is retained along with its pending command.
                    if (tribes.TryGetTribeById(destination, out GameTribe* remaining) && remaining != null && remaining->r_UnitsInGroup == 0)
                        tribes.DeleteTribeSafe(destination);
                }
            }
        }

        private struct FastGroupMemberSnapshot
        {
            internal FastUnitIdentity Identity;
            internal ushort Leader, Ordinal;
            internal uint GroupGlobal;
        }

        private bool FastGroupContains(int tribeId, int unitId)
        {
            if (tribeId <= 0 || tribeId >= MaximumTribeCount || unitId <= 0 || unitId > 10000) return false;
            ushort bits = *(ushort*)((byte*)runtime.nativeTribeManager + tribeId * TribeRecordSize + 0x60 + (unitId >> 4) * 2);
            return (bits & (1 << (unitId & 15))) != 0;
        }

        private sealed class NativeWaypointQueueSnapshot
        {
            internal short Mode, Index, Count, Timer;
            internal readonly ushort[] Coordinates = new ushort[20];
        }

        private bool TryCaptureNativeWaypointQueue(int tribeId, int player, out NativeWaypointQueueSnapshot snapshot)
        {
            snapshot = null;
            if (tribeId <= 0 || tribeId >= MaximumTribeCount ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_PlayerIdOwner != player || tribe->r_AliveState != AliveState.IsAlive) return false;
            byte* record = (byte*)runtime.nativeTribeManager + tribeId * TribeRecordSize;
            short count = *(short*)(record + 0x5DE), index = *(short*)(record + 0x5DC);
            if (count < 0 || count > 10 || index < 0 || index >= 10) return false;
            snapshot = new NativeWaypointQueueSnapshot { Count = count, Index = index,
                Mode = *(short*)(record + 0x582), Timer = *(short*)(record + 0x56) };
            for (int i = 0; i < count * 2; i++) snapshot.Coordinates[i] = *(ushort*)(record + 0x5B4 + i * 2);
            return true;
        }

        private void RestoreNativeWaypointQueue(int tribeId, NativeWaypointQueueSnapshot snapshot)
        {
            // 11C3A0 writes exact coordinates/count/mode; 11A980 advances the
            // signed 16-bit index only after its 16-bit timer and arrival test.
            for (int i = 0; i < snapshot.Count; i++)
                originalFastAppend(runtime.nativeTribeManager, tribeId, snapshot.Coordinates[i * 2],
                    snapshot.Coordinates[i * 2 + 1], i, snapshot.Mode);
            byte* record = (byte*)runtime.nativeTribeManager + tribeId * TribeRecordSize;
            *(short*)(record + 0x5DC) = snapshot.Index;
            *(short*)(record + 0x56) = snapshot.Timer;
        }

        private void ResetFastCommandMap()
        {
            movementRepairing = false;
            fastCommands.Clear(); fastLastTick = null; fastRoundRobin = 0;
            fireRules?.Reset(); plagueRules?.Reset();
            ruleProbe?.ClearAll(); ruleProbeElapsed = 0; moatCostProbeElapsed = 0; moatCostProbeActive = false;
            ResetAnchorMap();
            ResetFastTraversalCaches();
            // A load's own resets keep what it staged; any other map change drops it.
            if (!fastSaveLoading) { fastLoadedCommands = null; fastLoadReady = false; loadedCases = null; }
        }

    }
}
