using APIShared;
using APIShared.Simulation;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using System;
using System.Collections.Generic;

namespace InGameTestFramework
{
    internal static partial class AttackHereSteps
    {
        private sealed class MpStopDamageObserver : IDisposable
        {
            private readonly int actor;
            private readonly uint globalId;
            private readonly List<(int Tick, string Kind, long Source, int Amount)> events =
                new List<(int Tick, string Kind, long Source, int Amount)>();
            private readonly IDisposable[] subscriptions;

            internal uint InitialHealth { get; }
            internal bool SawDamage
            {
                get { lock (events) return events.Count != 0; }
            }

            internal MpStopDamageObserver(int actor, uint globalId)
            {
                this.actor = actor;
                this.globalId = globalId;
                lock (WorldActions.Engine())
                {
                    var initial = StopActorSample.Read(actor, MpTick());
                    Runner.Require(initial.Matches(globalId), "the Stop sample needs a living spearman");
                    InitialHealth = initial.Health;
                    subscriptions = new[]
                    {
                        UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(e =>
                            Observe(e.Phase, e.DamagedUnitId, "melee", e.AttackingUnitId, e.Damage)),
                        UnitR3EventHooks.OnUnitTakeProjectileDamageEx.Observable.Subscribe(e =>
                            Observe(e.Phase, e.AttackedUnitId, "projectile", e.AttackingUnitId, e.Damage)),
                        UnitR3EventHooks.OnUnitTakeFireDamage.Observable.Subscribe(e =>
                            Observe(e.Phase, e.DamagedUnitId, "fire", e.SourcePlayerId, e.Damage)),
                        UnitR3EventHooks.OnUnitEnterKillingPit.Observable.Subscribe(e =>
                            Observe(e.Phase, e.UnitId, "killing-pit", e.BuildingId, e.Damage)),
                        UnitR3EventHooks.OnUnitKilledByMelee.Observable.Subscribe(e =>
                            Observe(e.Phase, e.AttackedUnitId, "melee-death", e.AttackingUnitId, 0)),
                        UnitR3EventHooks.OnUnitKilledByProjectile.Observable.Subscribe(e =>
                            Observe(e.Phase, e.AttackedUnitId, "projectile-death", e.ProjectileId, 0))
                    };
                }
            }

            private unsafe void Observe(EventHookPhase phase, long target, string kind, long source, int amount)
            {
                if (phase != EventHookPhase.Pre || target != actor ||
                    !SimulationTickEvents.TryGetCurrentTick(out int tick) ||
                    !UnitAccess.TryGetById(actor, out GameUnit* unit, out _) || unit->r_GlobalId != globalId)
                    return;
                lock (events) events.Add((tick, kind, source, amount));
            }

            internal void CheckBeforeStop()
            {
                StopActorSample sample;
                lock (WorldActions.Engine()) sample = StopActorSample.Read(actor, MpTick());
                sample.Log("before-stop", actor, globalId);
                Runner.Require(sample.Matches(globalId) && sample.Health == InitialHealth && !SawDamage,
                    "the spearman was exposed to damage before the Stop click");
            }

            public void Dispose()
            {
                foreach (var subscription in subscriptions) subscription.Dispose();
                (int Tick, string Kind, long Source, int Amount)[] seen;
                lock (events) seen = events.ToArray();
                foreach (var item in seen)
                    AcceptLog.Info($"ATTACK_HERE_MP_STOP_DAMAGE actor={globalId} slot={actor} " +
                        $"tick={item.Tick} kind={item.Kind} source={item.Source} amount={item.Amount}");
                AcceptLog.Info($"ATTACK_HERE_MP_STOP_DAMAGE_SUMMARY actor={globalId} initialHealth={InitialHealth} events={seen.Length}");
            }
        }
    }
}
