using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding
{
    // Local display filter for Vanilla's persistent target marker after Stop (StopMarkerSuppressionModel). The Stop and
    // later orders are observed on the simulation thread on every peer, but only this peer's drawing reads the result;
    // no simulation state is written. The overlay 0x1222A0 runs from the input phase of DLL_RunTick on the same thread.
    internal sealed unsafe class StopMarkerSuppression
    {
        private readonly object sync = new object();
        // Members of an accepted Stop: global id and the marker tile Stop left in +0x2D8/+0x2DA.
        private readonly Dictionary<int, (uint Global, int X, int Y)> stops = new Dictionary<int, (uint, int, int)>();
        private readonly List<int> members = new List<int>(64);
        private readonly List<StopMarkerMember> views = new List<StopMarkerMember>(64);
        private readonly HashSet<int> suppressed = new HashSet<int>();
        private readonly Func<bool> enabled;
        private int passThread;
        private static StopMarkerSuppression instance;

        internal StopMarkerSuppression(Func<bool> enabled)
        {
            this.enabled = enabled;
            instance = this;
        }

        internal void OnTargetOrder(TribeIssueOrderWithTargetEventArgs args)
        {
            if (args.Phase != EventHookPhase.Post || args.SkipOriginalFunction) return;
            if (args.AICommand == TribeAICommand.UnitStop) RecordStop(args.TribeId);
            else Forget(args.TribeId);
        }

        internal void OnMoveOrder(TribeIssueOrderMoveHereEventArgs args)
        {
            if (args.Phase == EventHookPhase.Post && !args.SkipOriginalFunction) Forget(args.TribeId);
        }

        private void RecordStop(int tribeId)
        {
            lock (sync)
            {
                if (!ReadMembers(tribeId)) return;
                foreach (int id in members)
                    if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit))
                        stops[id] = (unit->r_GlobalId, unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY);
            }
        }

        private void Forget(int tribeId)
        {
            lock (sync)
            {
                if (stops.Count == 0 || !ReadMembers(tribeId)) return;
                foreach (int id in members) stops.Remove(id);
            }
        }

        private bool ReadMembers(int tribeId)
        {
            members.Clear();
            // GetUnits logs an error for a missing tribe; check first.
            return tribeId > 0 && GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null &&
                GameTribeManagerAPI.Instance.GetUnits(tribeId, members);
        }

        // Before Vanilla draws one tribe's overlay: the marker tiles whose every drawing member is stale.
        internal void BeginPass(int tribeId)
        {
            lock (sync)
            {
                suppressed.Clear();
                passThread = 0;
                if (stops.Count == 0 || !enabled() || !ReadMembers(tribeId)) return;
                views.Clear();
                int local = PlayerPerspectiveAPI.GetRawNativeViewPlayerId();
                var tiles = GameTileManagerAPI.Instance;
                foreach (int id in members)
                {
                    if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit)) continue;
                    bool stopped = stops.TryGetValue(id, out var stop);
                    if (stopped && (stop.Global != unit->r_GlobalId ||
                        stop.X != unit->r_AttackMoveToTargetTileX || stop.Y != unit->r_AttackMoveToTargetTileY))
                    {
                        // Another command wrote the marker (or the slot was reused): the Stop no longer applies.
                        stops.Remove(id);
                        stopped = false;
                    }
                    int x = unit->r_AttackMoveToTargetTileX, y = unit->r_AttackMoveToTargetTileY;
                    if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                    views.Add(Read(unit, tiles.GetTileId(x, y), local, stopped, stop.X, stop.Y));
                }
                StopMarkerSuppressionModel.CollectSuppressedTiles(views, suppressed);
                if (suppressed.Count != 0) passThread = Thread.CurrentThread.ManagedThreadId;
            }
        }

        internal void EndPass()
        {
            lock (sync) { suppressed.Clear(); passThread = 0; }
        }

        internal bool ShouldSuppress(int category, int spriteId, int layer, int verticalOffset, int tileId, int flags)
        {
            if (passThread == 0 || passThread != Thread.CurrentThread.ManagedThreadId ||
                !LargeMoveTargetOverflowModel.IsVanillaMoveTargetMarker(category, spriteId, layer, verticalOffset, flags))
                return false;
            lock (sync) return suppressed.Contains(tileId);
        }

        private static StopMarkerMember Read(GameUnit* unit, int tile, int local, bool stopped, int stopX, int stopY) =>
            new StopMarkerMember(tile,
                hidden: unit->r_IsKilledByProjectile != 0 || unit->r_AIObjectiveState != 0 || unit->r_ControllableForPlayerId != local,
                markerX: unit->r_AttackMoveToTargetTileX, markerY: unit->r_AttackMoveToTargetTileY,
                countdown: unchecked((short)unit->N00000062),
                cursor: unchecked((short)unit->r_CurrentPathPlanIndex), length: unchecked((short)unit->r_PathPlanLength),
                order: unit->r_AI_LastIssuedTribeCommand,
                routeX: unit->r_TargetTilePositionX2, routeY: unit->r_TargetTilePositionY2,
                stopped: stopped, stopX: stopX, stopY: stopY);

        // Acceptance (Testmods/UiAcceptance, reflection): whether this member's marker is currently a stale Stop marker
        // that the filter hides. Reads only.
        internal static bool IsSuppressedMember(int unitId, uint globalId)
        {
            var current = instance;
            if (current == null || !current.enabled()) return false;
            lock (current.sync)
            {
                if (!current.stops.TryGetValue(unitId, out var stop) || stop.Global != globalId ||
                    !UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != globalId) return false;
                var view = Read(unit, 0, PlayerPerspectiveAPI.GetRawNativeViewPlayerId(), true, stop.X, stop.Y);
                return StopMarkerSuppressionModel.IsStale(view);
            }
        }
    }
}
