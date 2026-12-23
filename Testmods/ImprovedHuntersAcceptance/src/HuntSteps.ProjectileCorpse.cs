using static InGameTestFramework.WorldActions;
using System;
using System.Collections.Generic;
using System.Linq;
using APIShared;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Projectiles;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static unsafe partial class HuntSteps
    {
        private static ProjectileCorpseFixture projectileCorpse;
        private static bool projectileTickRegistered;

        private static IEnumerable<Wait> ProjectileHooks(Step step) => GameSteps.Do(() =>
        {
            Runner.Require(typeof(UnitR3EventHooks).Assembly.GetName().Version == new Version(2, 15, 2, 0),
                "this fixture requires Script Extender 2.15.2");
            CheckProjectileHook("c_game_unit_damaged_by_projectile_hook", 0x19307E, 18);
            CheckProjectileHook("c_game_unit_killed_by_projectile_hook", 0x193363, 16);
        });

        private static void CheckProjectileHook(string name, ulong rva, int length)
        {
            var patches = NativePatchRegistry.Instance.FindOverlapping(rva, length);
            Runner.Require(patches.Count(p => p.Name == name && p.TargetRva == rva && p.IsInstalled) == 1,
                "native hook not installed: " + name);
            AcceptLog.Info($"PROJECTILE_NATIVE_ACTIVE name={name} rva=0x{rva:X}");
        }

        private static IEnumerable<Wait> ArmProjectileCorpse(Step step) => GameSteps.Do(() =>
        {
            int tick = step.Int(0);
            Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int current) && tick > current,
                "the fixed fixture tick must still be ahead on this peer");
            projectileCorpse?.Dispose();
            projectileCorpse = new ProjectileCorpseFixture(step.Int(1), tick);
            if (!projectileTickRegistered)
            {
                Runner.Require(SimulationTickEvents.TryRegister("InGameTestFramework_Serp", "hunter-projectile-corpse",
                    now => projectileCorpse?.Tick(now), out string reason, 900), reason);
                projectileTickRegistered = true;
            }
            AcceptLog.Info($"PROJECTILE_FIXTURE_ARMED tick={tick} owner={step.Int(1)}");
        });

        private static IEnumerable<Wait> ExpectProjectileCorpse(Step step)
        {
            var fixture = projectileCorpse;
            Runner.Require(fixture != null, "projectile fixture is not armed");
            try
            {
                yield return new Until("matching damage and kill events and Hunter corpse assignment", () =>
                    fixture.Complete || fixture.Failure != null);
                Runner.Require(fixture.Failure == null, fixture.Failure);
            }
            finally
            {
                fixture.Dispose();
                projectileCorpse = null;
            }
        }

        private sealed class ProjectileCorpseFixture : IDisposable
        {
            private readonly int owner, start;
            private readonly IDisposable spawn, damage, kill;
            private int hunter, victim, projectile, preyPlacedAt;
            private uint victimGlobal;
            private bool ready, sawDamage, sawKill, assigned;
            internal bool Complete { get; private set; }
            internal string Failure { get; private set; }

            internal ProjectileCorpseFixture(int owner, int start)
            {
                this.owner = owner;
                this.start = start;
                spawn = ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(OnSpawn);
                damage = UnitR3EventHooks.OnUnitTakeProjectileDamageEx.Observable.Subscribe(OnDamage);
                kill = UnitR3EventHooks.OnUnitKilledByProjectile.Observable.Subscribe(OnKill);
            }

            internal void Tick(int tick)
            {
                if (tick < start || Complete || Failure != null) return;
                try
                {
                    if (tick == start)
                    {
                        Runner.Require(GamePlayerManagerAPI.Instance.GetLordUnitId(owner) > 0, "fixture player has no Lord");
                        ClearOtherAnimals(all: true);
                        PlaceBuildings(owner);
                    }
                    var worker = FindHunter(owner);
                    if (worker == null) return;
                    if (victim == 0)
                    {
                        if (worker->r_AIState == HutIdleState)
                        {
                            SpawnPrey(worker);
                            preyPlacedAt = tick;
                        }
                        else if (tick - start >= 3000)
                            Failure = $"Hunter never reached his hut: state={worker->r_AIState}";
                        return;
                    }
                    if (!ready && UnitAccess.TryGetById(victim, out GameUnit* prey, out _) &&
                        prey->r_AliveState == AliveState.IsAlive)
                    {
                        victimGlobal = prey->r_GlobalId;
                        ready = true;
                    }
                    if (!sawKill && tick - preyPlacedAt >= 3000)
                    {
                        Failure = $"fixture did not produce the shot and kill: state={worker->r_AIState} " +
                            $"target={*(ushort*)((byte*)worker + HunterTargetIdOffset)} projectile={projectile} damage={sawDamage}";
                        return;
                    }
                    if (!sawKill) return;
                    CheckAssignment(tick);
                    if (!assigned || worker->r_AIState != 11 ||
                        *(ushort*)((byte*)worker + HunterTargetIdOffset) != victim ||
                        *(uint*)((byte*)worker + HunterTargetGlobalOffset) != victimGlobal)
                        return;
                    Complete = true;
                    AcceptLog.Info($"PROJECTILE_CORPSE_TAKEN tick={tick} shooter={hunter} corpse={victim}/{victimGlobal} projectile={projectile}");
                }
                catch (Exception ex) { Failure = ex.Message; }
            }

            private void SpawnPrey(GameUnit* worker)
            {
                hunter = checked((int)(worker - GameUnitManagerAPI.Instance.GetUnitArray()._array) + 1);
                var tiles = GameTileManagerAPI.Instance;
                var components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                int x = worker->r_CurrentTilePositionX, y = worker->r_CurrentTilePositionY;
                var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
                int awayX = x >= keep.X ? 1 : -1;
                int awayY = y >= keep.Y ? 1 : -1;
                int home = components[tiles.GetTileId(x, y)];
                Runner.Require(home != 0, "Hunter has no walking component");
                foreach ((int dx, int dy) in new[] { (awayX, 0), (0, awayY), (-awayX, 0), (0, -awayY) })
                {
                    int reach = 1;
                    for (; reach <= 9; reach++)
                    {
                        int tx = x + dx * reach, ty = y + dy * reach;
                        if (!tiles.IsTileInsideMapBounds(tx, ty))
                            break;
                        int tile = tiles.GetTileId(tx, ty);
                        if (components[tile] != home || !tiles.IsTileWalkableAndUnoccupied(tile))
                            break;
                    }
                    if (reach <= 9) continue;
                    int px = x + dx * 9, py = y + dy * 9;
                    victim = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(0, 0, px, py,
                        tiles.GetTileHeight(tiles.GetTileId(px, py)), eChimps.CHIMP_TYPE_DEER));
                    Runner.Require(victim > 0, "could not create fixture deer");
                    AcceptLog.Info($"PROJECTILE_FIXTURE shooter={hunter} at={x},{y} deer={victim} at={px},{py}");
                    return;
                }
                throw new InvalidOperationException("no accessible open test strip by the Hunter");
            }

            private void OnSpawn(ProjectileSpawnEventArgs args)
            {
                if (!ready || sawKill || args.Phase != EventHookPhase.Post || args.SourceUnitId != hunter ||
                    args.ProjectileType != ProjectileType.ArcherArrow || args.ReturnValue <= 0 ||
                    !GameProjectileManagerAPI.Instance.TryGetProjectileById((int)args.ReturnValue, out GameProjectile* arrow))
                    return;
                if (arrow->r_TargetUnidId != victim ||
                    !UnitAccess.TryGetById(victim, out GameUnit* prey, out _) || prey->r_GlobalId != victimGlobal)
                {
                    Failure = $"Hunter fired at {arrow->r_TargetUnidId} instead of the fixture deer {victim}/{victimGlobal}";
                    return;
                }

                // Force the mismatch in the projectile record while preserving its real native flight and collision.
                prey->r_CurrentHealth = 1;
                arrow->r_TargetUnidId = 0;
                projectile = (int)args.ReturnValue;
                AcceptLog.Info($"PROJECTILE_FIXTURE_ARROW shooter={hunter} expectedVictim={victim} slot={projectile}");
            }

            private void OnDamage(UnitTakeDamageByProjectileExEventArgs args)
            {
                if (projectile == 0 || sawKill || args.Phase != EventHookPhase.Pre || args.AttackingUnitId != hunter) return;
                if (args.ProjectileId != projectile || args.AttackedUnitId != victim)
                {
                    Failure = $"damage IDs disagree: actual {args.AttackedUnitId}/{args.ProjectileId}, expected {victim}/{projectile}";
                    return;
                }
                sawDamage = true;
                AcceptLog.Info($"PROJECTILE_DAMAGE shooter={hunter} victim={victim} slot={projectile} damage={args.Damage}");
            }

            private void OnKill(UnitKilledByProjectileEventArgs args)
            {
                if (!sawDamage || sawKill || args.Phase != EventHookPhase.Pre) return;
                if (args.ProjectileId != projectile || args.AttackedUnitId != victim ||
                    !UnitAccess.TryGetById(victim, out GameUnit* prey, out _) || prey->r_IsKilledByProjectile == 0)
                {
                    Failure = $"kill IDs or death marker disagree: actual {args.AttackedUnitId}/{args.ProjectileId}, expected {victim}/{projectile}";
                    return;
                }
                victimGlobal = prey->r_GlobalId;
                sawKill = true;
                SimulationTickEvents.TryGetCurrentTick(out int tick);
                AcceptLog.Info($"PROJECTILE_KILL tick={tick} shooter={hunter} victim={victim}/{victimGlobal} slot={projectile}");
                CheckAssignment(tick);
            }

            private void CheckAssignment(int tick)
            {
                if (assigned || !(HitCorpses()[hunter] is int actual) || actual != victim) return;
                assigned = true;
                AcceptLog.Info($"PROJECTILE_CORPSE_ASSIGNED tick={tick} shooter={hunter} corpse={victim}/{victimGlobal} slot={projectile}");
            }

            public void Dispose()
            {
                spawn.Dispose();
                damage.Dispose();
                kill.Dispose();
            }
        }
    }
}
