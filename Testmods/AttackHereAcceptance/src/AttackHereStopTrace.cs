using APIShared;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class AttackHereSteps
    {
        // The Stop post-event and native tick callback run under the engine lock.
        // The HUD runner takes the trace under that same lock before writing its log.
        private sealed class StopActorTrace
        {
            private readonly int actor;
            private readonly uint globalId;
            private readonly StopActorSample atStop;
            private StopActorSample? firstMismatch;
            private StopActorSample? last;
            internal uint HealthAtStop => atStop.Health;
            internal bool HealthUnchangedSinceStop { get; set; } = true;
            internal bool CoveredStopWindow => last.HasValue && last.Value.Tick - atStop.Tick >= 120;

            internal StopActorTrace(int actor, uint globalId, int tick)
            {
                this.actor = actor;
                this.globalId = globalId;
                atStop = StopActorSample.Read(actor, tick);
            }

            internal void Sample(int tick)
            {
                if (tick <= atStop.Tick) return;
                var sample = StopActorSample.Read(actor, tick);
                if (!firstMismatch.HasValue && !sample.Matches(globalId)) firstMismatch = sample;
                HealthUnchangedSinceStop &= sample.Health == HealthAtStop;
                last = sample;
            }

            internal void Log()
            {
                atStop.Log("stop-post", actor, globalId);
                firstMismatch?.Log("first-mismatch", actor, globalId);
                last?.Log("last-native-tick", actor, globalId);
            }
        }

        private readonly struct StopActorSample
        {
            internal readonly int Tick;
            internal uint Health => health;
            private readonly UnitLookupFailure lookup;
            private readonly uint observedId, health, tile;
            private readonly ushort deathMarker, tribe;
            private readonly AliveState aliveState;
            private readonly bool alive;

            private unsafe StopActorSample(int tick, UnitLookupFailure lookup, GameUnit* unit)
            {
                Tick = tick;
                this.lookup = lookup;
                observedId = unit == null ? 0 : unit->r_GlobalId;
                health = unit == null ? 0 : unit->r_CurrentHealth;
                tile = unit == null ? 0 : unit->r_CurrentPositionTileId;
                deathMarker = unit == null ? (ushort)0 : unit->r_IsKilledByProjectile;
                tribe = unit == null ? (ushort)0 : unit->r_TribeId;
                aliveState = unit == null ? default : unit->r_AliveState;
                alive = UnitAccess.IsReallyAlive(unit);
            }

            internal static unsafe StopActorSample Read(int actor, int tick)
            {
                if (!UnitAccess.TryGetById(actor, out GameUnit* unit, out var failure))
                    return new StopActorSample(tick, failure, null);
                return new StopActorSample(tick, UnitLookupFailure.None, unit);
            }

            internal bool Matches(uint expectedId) => lookup == UnitLookupFailure.None && observedId == expectedId && alive;

            private string Status(uint expectedId)
            {
                if (lookup != UnitLookupFailure.None) return "lookup-failed";
                if (observedId == 0) return "empty-slot";
                if (observedId != expectedId) return "different-global-id";
                return alive ? "alive" : "not-alive";
            }

            internal void Log(string phase, int actor, uint expectedId)
            {
                AcceptLog.Info($"ATTACK_HERE_MP_STOP_ACTOR phase={phase} tick={Tick} slot={actor} " +
                    $"expectedGlobal={expectedId} observedGlobal={observedId} status={Status(expectedId)} lookup={lookup} " +
                    $"life={aliveState} health={health} deathMarker={deathMarker} tribe={tribe} tile={tile}");
            }
        }
    }
}
