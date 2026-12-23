using static InGameTestFramework.WorldActions;
using System;
using System.Threading;
using APIShared;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static unsafe partial class HuntSteps
    {
        private sealed class NaturalHunterRecruitmentTrace : IDisposable
        {
            private readonly int hutId;
            private readonly uint hutGlobal;
            private readonly long session;
            private readonly GameTimeManagerAPI time;
            private readonly IDisposable move;
            private WorkerSample previous;
            private (int Id, uint Global, ushort State, ushort Flags, ushort Carry, bool OriginalIdle)? lastIdleProbe;
            private int disposed;

            internal NaturalHunterRecruitmentTrace(int hutId, uint hutGlobal, long session)
            {
                this.hutId = hutId;
                this.hutGlobal = hutGlobal;
                this.session = session;
                time = GameTimeManagerAPI.Instance;
                move = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(ObserveMove);
                time.OnTick += ObserveTick;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref disposed, 1);
                time.OnTick -= ObserveTick;
                move.Dispose();
            }

            internal void ObserveIdleProbe(int workerId, GameUnit* worker, int player, bool originalIdle)
            {
                var probe = (workerId, worker->r_GlobalId, worker->r_AIState, worker->r_PathPlanStateBitFlags,
                    worker->r_CarryGoodAmount, originalIdle);
                if (lastIdleProbe.HasValue && lastIdleProbe.Value == probe) return;
                lastIdleProbe = probe;
                GameUnit* firstLocal = FindHunter(player);
                uint firstGlobal = firstLocal == null ? 0 : firstLocal->r_GlobalId;
                AcceptLog.Info($"HUNT_RECRUIT_IDLE_PROBE tick={Volatile.Read(ref FrameworkPlugin.Ticks)} " +
                    $"assigned={workerId}/{worker->r_GlobalId} firstLocalGlobal={firstGlobal} " +
                    $"originalIdle={originalIdle} state={worker->r_AIState} flags={worker->r_PathPlanStateBitFlags} " +
                    $"carry={worker->r_CarryGoodAmount} tile=({worker->r_CurrentTilePositionX},{worker->r_CurrentTilePositionY})");
            }

            private bool TryGetHut(out GameBuilding* hut)
            {
                hut = null;
                return Volatile.Read(ref disposed) == 0 &&
                    Interlocked.Read(ref FrameworkPlugin.StartedSession) == session &&
                    Interlocked.Read(ref FrameworkPlugin.EndedSession) != session &&
                    BuildingAccess.TryGetById(hutId, out hut, out _) &&
                    hut->r_GlobalId == hutGlobal;
            }

            private void ObserveTick(int _)
            {
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (!TryGetHut(out GameBuilding* hut)) return;
                // AE570 and C9550 validate the employee slot together with its stored Global ID.
                WorkerSample current = ReadWorker(hut->r_WorkerId_1, hut->N0000176A);
                if (current.Id != previous.Id || current.StoredGlobal != previous.StoredGlobal)
                {
                    WorkerSample oldNow = ReadWorker(previous.Id, previous.StoredGlobal);
                    AcceptLog.Info($"HUNT_RECRUIT_ASSIGN tick={tick} hut={hutId}/{hutGlobal} " +
                        $"before=[{previous}] priorSlotNow=[{oldNow}] current=[{current}]");
                }
                else if (current.Id != 0 && !current.SamePhase(previous))
                    AcceptLog.Info($"HUNT_RECRUIT_PHASE tick={tick} hut={hutId}/{hutGlobal} current=[{current}]");
                previous = current;
            }

            private void ObserveMove(UnitMoveHereEventArgs args)
            {
                if (args.Phase != EventHookPhase.Post || !TryGetHut(out GameBuilding* hut) ||
                    args.UnitId != hut->r_WorkerId_1) return;
                WorkerSample current = ReadWorker(hut->r_WorkerId_1, hut->N0000176A);
                if (!current.MatchesBinding) return;
                AcceptLog.Info($"HUNT_RECRUIT_MOVE tick={Volatile.Read(ref FrameworkPlugin.Ticks)} " +
                    $"requested=({args.TileX},{args.TileY}) result={args.ReturnValue} current=[{current}]");
            }

            private WorkerSample ReadWorker(int id, uint binding)
            {
                var sample = new WorkerSample { Id = id, StoredGlobal = binding };
                if (id == 0 || !UnitAccess.TryGetById(id, out GameUnit* unit, out _)) return sample;
                sample.Available = true;
                sample.UnitGlobal = unit->r_GlobalId;
                sample.Type = unit->r_UnitChimp;
                sample.Life = unit->r_AliveState;
                sample.Owner = unit->r_ControllableForPlayerId;
                sample.Health = unit->r_CurrentHealth;
                sample.State = unit->r_AIState;
                sample.Resume = unit->r_ResumeAIState;
                sample.Position = (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
                sample.Goal = (unit->r_TargetTilePositionX, unit->r_TargetTilePositionY);
                sample.Home = (unit->r_LinkedProductionBuildingTileEndX, unit->r_LinkedProductionBuildingTileEndY);
                sample.LinkedId = unit->r_LinkedProductionBuildingId;
                sample.LinkedGlobal = unit->r_LinkedProductionBuildingGlobalId;
                sample.AtWorkAccess = sample.LinkedId == hutId && sample.LinkedGlobal == hutGlobal && sample.Position == sample.Home;
                sample.Flags = unit->r_PathPlanStateBitFlags;
                sample.Cursor = unit->r_CurrentPathPlanIndex;
                sample.Length = unit->r_PathPlanLength;
                sample.Carry = unit->r_CarryGoodAmount;
                return sample;
            }

            private struct WorkerSample
            {
                internal int Id, Owner, State, Resume, LinkedId, Flags, Cursor, Length, Carry;
                internal uint StoredGlobal, UnitGlobal, LinkedGlobal, Health;
                internal eChimps Type;
                internal AliveState Life;
                internal bool Available, AtWorkAccess;
                internal (int X, int Y) Position, Home, Goal;

                internal bool MatchesBinding => Available && StoredGlobal != 0 && StoredGlobal == UnitGlobal;

                internal bool SamePhase(WorkerSample other) =>
                    Available == other.Available && UnitGlobal == other.UnitGlobal && Type == other.Type &&
                    Life == other.Life && State == other.State && Resume == other.Resume && LinkedId == other.LinkedId &&
                    LinkedGlobal == other.LinkedGlobal && AtWorkAccess == other.AtWorkAccess && Goal == other.Goal &&
                    Flags == other.Flags && Carry == other.Carry;

                public override string ToString()
                {
                    if (!Available) return $"slot={Id}/{StoredGlobal} unavailable";
                    return $"slot={Id}/{StoredGlobal} actualGlobal={UnitGlobal} matches={MatchesBinding} " +
                        $"type={Type} life={Life} owner={Owner} hp={Health} state={State}/{Resume} " +
                        $"tile={Position} goal={Goal} path={Flags}:{Cursor}/{Length} linked={LinkedId}/{LinkedGlobal} " +
                        $"workAccess={Home} atWorkAccess={AtWorkAccess} carry={Carry}";
                }
            }
        }
    }
}
