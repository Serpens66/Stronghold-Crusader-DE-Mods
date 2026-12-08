using System;
using System.Collections.Generic;
using APIShared;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;

namespace WallAbrissProbe
{
    public sealed partial class WallAbrissProbePlugin
    {
        private static readonly List<IDisposable> combatSubscriptions = new List<IDisposable>();

        private static void AttachCombatObservations()
        {
            // These synchronous Extender callbacks reuse their event args. Only copied values enter the log queue.
            combatSubscriptions.Add(UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(e =>
                ObserveCombat("melee", e.Phase, e.DamagedUnitId, e.AttackingUnitId, null, null, e.Damage,
                    e.Phase == EventHookPhase.Post ? e.ReturnValue : (long?)null)));
            combatSubscriptions.Add(UnitR3EventHooks.OnUnitTakeProjectileDamage.Observable.Subscribe(e =>
                ObserveCombat("projectile", e.Phase, e.AttackedUnitId, null, null, e.ProjectileId, null,
                    e.Phase == EventHookPhase.Post ? e.ReturnValue : (long?)null)));
            combatSubscriptions.Add(UnitR3EventHooks.OnUnitTakeProjectileDamageEx.Observable.Subscribe(e =>
                ObserveCombat("projectile-hit", e.Phase, e.AttackedUnitId, e.AttackingUnitId, null, e.ProjectileId, e.Damage, null)));
            combatSubscriptions.Add(UnitR3EventHooks.OnUnitKilledByMelee.Observable.Subscribe(e =>
                ObserveCombat("melee-kill", e.Phase, e.AttackedUnitId, e.AttackingUnitId, null, null, null, null)));
            combatSubscriptions.Add(UnitR3EventHooks.OnUnitKilledByProjectile.Observable.Subscribe(e =>
                ObserveCombat("projectile-kill", e.Phase, e.AttackedUnitId, null, null, e.ProjectileId, null, null)));
            combatSubscriptions.Add(UnitR3EventHooks.OnUnitTakeFireDamage.Observable.Subscribe(e =>
                ObserveCombat("fire", e.Phase, e.DamagedUnitId, null, e.SourcePlayerId, null, e.Damage, null,
                    e.IsDamageHalved)));
        }

        // One-based game IDs from the paired incident. Every row includes the current global identity.
        private static bool IsFocusSlot(long unitId) => unitId == 1072 || unitId == 1918 || unitId == 1936 || unitId == 3291;

        private static unsafe void ObserveCombat(string kind, EventHookPhase phase, long target, int? attacker, int? player,
            long? projectile, int? damage, long? originalResult, bool? fireHalf = null)
        {
            if (!IsFocusSlot(target) && (!attacker.HasValue || !IsFocusSlot(attacker.Value))) return;
            var current = Active;
            if (current == null) return;
            try
            {
                string projectileState = "-";
                int? projectileUnit = null;
                if (projectile.HasValue && projectile.Value >= int.MinValue && projectile.Value <= int.MaxValue)
                {
                    var manager = GameProjectileManagerAPI.Instance;
                    int projectileId = (int)projectile.Value;
                    if (manager.IsValidId(projectileId) && manager.TryGetProjectileById(projectileId, out var objectView))
                    {
                        projectileUnit = objectView->r_SourceUnitId;
                        projectileState = $"{objectView->r_GlobalId},{objectView->r_ProjectileType},{objectView->r_PlayerSourceId}";
                    }
                }
                int? source = attacker ?? projectileUnit;
                string attackerState = source.HasValue ? CaptureUnit(source.Value) : "-";
                Emit($"WALL_ABRISS_COMBAT session={current.SessionId} tick={Text(ActualTick())} kind={kind} phase={phase} " +
                     $"target={target} targetState={CaptureUnit(target)} attacker={Text(attacker)} attackerState={attackerState} " +
                     $"sourcePlayer={Text(player)} projectile={Text(projectile)} projectileSourceUnit={Text(projectileUnit)} " +
                     $"projectileState={projectileState} reportedDamage={Text(damage)} fireHalf={Text(fireHalf)} result={Text(originalResult)}");
            }
            catch (Exception error) { ReportFailure("combat observation", error); }
        }

        private static unsafe string CaptureUnit(long id)
        {
            if (id < int.MinValue || id > int.MaxValue) return "unavailable:outside-int32";
            if (!UnitAccess.TryGetById((int)id, out GameUnit* unit, out var failure)) return "unavailable:" + failure;
            return $"{unit->r_GlobalId},{unit->r_UnitChimp},{unit->r_ControllableForPlayerId},{unit->r_CurrentHealth}," +
                   $"{unit->r_MaxHealth},{unit->r_AliveState},{unit->r_IsKilledByProjectile},{unit->r_AIState}," +
                   $"{unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}";
        }

        private static string Text<T>(T? value) where T : struct => value?.ToString() ?? "-";
    }
}
