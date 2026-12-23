using APIShared;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        internal static void RegisterSpearmanProvenanceSteps()
        {
            Runner.Register("PathfindingBaseline.SpearmanProvenance", TraceSpearmanProvenance);
        }

        // Diagnostic capture, not an assertion that the historical Run013 defect is reproducible.
        // The Extender's AI-state event observes proposed stores in cloned type logic only. It
        // does not expose a native instruction/caller and does not cover every generic writer.
        private sealed class SpearmanProvenance
        {
            internal int Id, TickSamples, AiEvents, DeleteEvents;
            internal uint Global;
            internal long Session;
            internal bool FirstObserved110, Proposed110, IdentityLost, Overflow;
            internal string Error;
            internal readonly List<string> Records = new List<string>();

            internal void Add(string record)
            {
                if (Records.Count < 8192) Records.Add(record);
                else Overflow = true;
            }
        }

        // args: observation ticks (default 1600), require observed AI110 (default false).
        // A no-hit run is explicitly NOT_REPRODUCED; a successful step means capture completed.
        private static IEnumerable<Wait> TraceSpearmanProvenance(Step step)
        {
            RequireLocalEditor();
            RequireCursorLayout();
            int duration = int.Parse(step.Arg(0, "1600"), CultureInfo.InvariantCulture);
            bool require110 = bool.Parse(step.Arg(1, "false"));
            Runner.Require(duration >= 40 && duration <= 6000, "observation must be 40..6000 simulation ticks");
            // +0xABE is a signed retry short in the native manager view. GameUnit begins at
            // +0x65C, therefore it is the high short of the exposed UInt32 at typed +0x460.
            Runner.Require(Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.N000000DF)).ToInt32() == 0x460,
                "the audited GameUnit retry container layout changed");
            var trace = new SpearmanProvenance { Session = Interlocked.Read(ref FrameworkPlugin.StartedSession) };
            var start = (X: GameTileManagerAPI.MAX_WIDTH / 2, Y: GameTileManagerAPI.MAX_HEIGHT / 2);
            var destination = (X: start.X + 6, Y: start.Y);
            Action<int> onTick = _ => CaptureSpearmanProvenance(trace, "tick");
            IDisposable ai = null, deletion = null;
            int firstTick = 0;
            try
            {
                ai = UnitR3EventHooks.OnUnitAIStateChange.Observable.Subscribe(args =>
                {
                    if (args.UnitId != trace.Id || args.Phase != EventHookPhase.Pre) return;
                    CaptureSpearmanProvenance(trace, "proposed-store=" + args.State, args.State);
                });
                deletion = UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(args =>
                {
                    if (args.UnitId != trace.Id || args.Phase != EventHookPhase.Pre) return;
                    CaptureSpearmanProvenance(trace, "delete-pre");
                });
                lock (WorldActions.Engine())
                {
                    var tiles = GameTileManagerAPI.Instance;
                    Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                    int height = tiles.GetTileHeight(tiles.GetTileId(start.X, start.Y));
                    int region = RegressionRegion(start);
                    Runner.Require(region > 0, "the blank editor start has no path component");
                    for (int x = start.X; x <= destination.X; x++)
                        Runner.Require(tiles.IsTileInsideMapBounds(x, start.Y) && IsFreeGround(x, start.Y) &&
                            tiles.GetTileHeight(tiles.GetTileId(x, start.Y)) == height && RegressionRegion((x, start.Y)) == region,
                            "the editor control corridor is not free, level and connected");
                    int player = WorldActions.Local();
                    Runner.Require(GamePlayerManagerAPI.Instance.IsPlayerIdValid(player), "editor has no valid active player");
                    // Spawn and first snapshot share the engine gate: no simulation tick can
                    // initialize/delete/reuse this slot between allocation and identity binding.
                    trace.Id = SpawnRegressionActor(player, start, eChimps.CHIMP_TYPE_SPEARMAN);
                    trace.Global = ReadRegressionActorIdentity(trace.Id);
                    CaptureSpearmanProvenance(trace, "allocated-before-first-tick");
                    GameTimeManagerAPI.Instance.OnTick += onTick;
                    firstTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                }
                yield return new Until("the same Spearman leaves NeedsInit", () =>
                {
                    CheckSpearmanTrace(trace);
                    Runner.Require(!trace.IdentityLost, "fixture identity was lost before completed initialization; inspect allocation/deletion trace");
                    lock (WorldActions.Engine()) return IsRegressionActorAlive(trace.Id, trace.Global);
                });
                lock (WorldActions.Engine())
                {
                    CaptureSpearmanProvenance(trace, "before-first-move");
                    MoveRegressionActor(trace.Id, destination);
                    CaptureSpearmanProvenance(trace, "after-first-move");
                }
                yield return new Until("bounded Spearman provenance window", () =>
                {
                    CheckSpearmanTrace(trace);
                    return Volatile.Read(ref FrameworkPlugin.Ticks) - firstTick >= duration || trace.IdentityLost;
                });
                CaptureSpearmanProvenance(trace, "window-end");
                CheckSpearmanTrace(trace);
                Runner.Require(!trace.Overflow, "provenance buffer overflow: capture incomplete");
                Runner.Require(trace.TickSamples > 0, "no simulation tick reached the observer");
                AcceptLog.Info($"PATHFINDING_SPEARMAN_OUTCOME id={trace.Id}/{trace.Global} session={trace.Session} " +
                    $"observed110={trace.FirstObserved110} proposed110={trace.Proposed110} deleted={trace.DeleteEvents} " +
                    $"ticks={trace.TickSamples} stateEvents={trace.AiEvents} identityLost={trace.IdentityLost} " +
                    $"reproduction={(trace.FirstObserved110 ? "OBSERVED" : "NOT_REPRODUCED")} nativeWriter=UNKNOWN historicalCause=UNKNOWN " +
                    "scope=capture-only; absence-of-observation-is-not-absence-of-transition");
                Runner.Require(!require110 || trace.FirstObserved110,
                    "NOT_REPRODUCED: capture completed but no AI110 observed; this is not a product failure");
            }
            finally
            {
                // Scoped observers are detached even after timeout/fixture failure. No native
                // hook is added or removed; the plugin's process-lived driver is untouched.
                lock (WorldActions.Engine())
                {
                    GameTimeManagerAPI.Instance.OnTick -= onTick;
                    ai?.Dispose();
                    deletion?.Dispose();
                }
                foreach (string record in trace.Records) AcceptLog.Info("PATHFINDING_SPEARMAN_TRACE " + record);
                lock (WorldActions.Engine())
                {
                    if (trace.Id > 0 && trace.Global != 0 &&
                        trace.Session == Interlocked.Read(ref FrameworkPlugin.StartedSession) &&
                        trace.Session != Interlocked.Read(ref FrameworkPlugin.EndedSession))
                        RemoveRegressionActor(trace.Id, trace.Global);
                }
            }
        }

        private static void CheckSpearmanTrace(SpearmanProvenance trace)
        {
            Runner.Require(trace.Session == Interlocked.Read(ref FrameworkPlugin.StartedSession) &&
                trace.Session != Interlocked.Read(ref FrameworkPlugin.EndedSession), "mission changed during provenance capture");
            Runner.Require(trace.Error == null, "provenance observer failed: " + trace.Error);
        }

        private static unsafe void CaptureSpearmanProvenance(SpearmanProvenance trace, string phase, int proposedState = -1)
        {
            // Never propagate an observer exception through a native callback.
            try
            {
                lock (WorldActions.Engine())
                {
                    if (trace.Id == 0 || trace.IdentityLost ||
                        trace.Session != Interlocked.Read(ref FrameworkPlugin.StartedSession) ||
                        trace.Session == Interlocked.Read(ref FrameworkPlugin.EndedSession)) return;
                    if (!UnitAccess.TryGetById(trace.Id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != trace.Global)
                    {
                        trace.IdentityLost = true;
                        trace.Add($"phase={phase} expected={trace.Id}/{trace.Global} identity-lost; no attribution to replacement occupant");
                        return;
                    }
                    if (proposedState >= 0)
                    {
                        trace.AiEvents++;
                        if (proposedState == 110) trace.Proposed110 = true;
                    }
                    if (phase == "delete-pre") trace.DeleteEvents++;
                    if (phase == "tick") trace.TickSamples++;
                    bool first110 = unit->r_AIState == 110 && !trace.FirstObserved110;
                    trace.FirstObserved110 |= first110;
                    // Every tick is retained, including the last pre-tick before a store. Avoid
                    // interpreting a Pre-store proposal as the state already committed in memory.
                    var tiles = GameTileManagerAPI.Instance;
                    int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                    int tile = tiles.IsTileInsideMapBounds(x, y) ? tiles.GetTileId(x, y) : -1;
                    var pcl = tiles.GetPathConnectionLayer();
                    int region = tile >= 0 && tile < pcl.Length ? pcl[tile] : -1;
                    int tick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                    short retry = unchecked((short)(unit->N000000DF >> 16));
                    uint tribeGlobal = 0;
                    if (unit->r_TribeId > 0 && GameTribeManagerAPI.Instance.TryGetTribeById(unit->r_TribeId, out GameTribe* tribe) && tribe != null)
                        tribeGlobal = tribe->r_GlobalId;
                    trace.Add($"phase={phase} firstObserved110={first110} id={trace.Id}/{trace.Global} tick={tick} " +
                        $"created={unit->r_CreationTickStamp} age={unchecked((uint)tick - unit->r_CreationTickStamp)} " +
                        $"type={unit->r_UnitChimp} owner={unit->r_ControllableForPlayerId} life={unit->r_AliveState} " +
                        $"ai={unit->r_AIState} resume={unit->r_ResumeAIState} retry={retry} selectable={unit->r_SelectionAllowed} " +
                        $"killed={unit->r_IsKilledByProjectile} hp={unit->r_CurrentHealth}/{unit->r_MaxHealth} " +
                        $"tile=({x},{y}) packed={tile} pcl={region} height={unit->r_HeightElevation} " +
                        $"terrain={(tile >= 0 ? tiles.GetTilePropertyFlag(tile).ToString() : "outside")} " +
                        $"order={unit->r_AI_LastIssuedTribeCommand} tribe={unit->r_TribeId}/{tribeGlobal} role={unit->r_AITribeRole} " +
                        $"target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2}) " +
                        $"route={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength} flags={unit->r_PathPlanStateBitFlags} " +
                        "nativeCaller=UNAVAILABLE");
                }
            }
            catch (Exception error) { trace.Error = error.ToString(); }
        }
    }
}
