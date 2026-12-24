using static InGameTestFramework.WorldActions;
using System;
using System.Threading;
using APIShared;
using BepInEx.Bootstrap;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static unsafe partial class HuntSteps
    {
        private static bool IsHunterStationaryAtWorkAccess(GameUnit* worker) =>
            IsAtWorkAccess(worker) && worker->r_CarryGoodAmount == 0 && worker->r_PathPlanStateBitFlags == 0 &&
            (worker->r_AIState == 0 || worker->r_AIState == 7 || worker->r_AIState == 8);

        private static bool IsAtWorkAccess(GameUnit* worker) =>
            worker->r_CurrentTilePositionX == worker->r_LinkedProductionBuildingTileEndX &&
            worker->r_CurrentTilePositionY == worker->r_LinkedProductionBuildingTileEndY;

        private sealed class NaturalHunterApproachProtection : IDisposable
        {
            private readonly long session;
            private readonly int hutId;
            private readonly uint hutGlobal;
            private readonly Func<long, int, uint, int, uint, IDisposable> begin;
            private readonly GameTimeManagerAPI time;
            private IDisposable protection;
            private (int Id, uint Global) protectedWorker;
            private (int Id, uint Global) arrivedWorker;
            private string failure;

            internal NaturalHunterApproachProtection(long session, int hutId, uint hutGlobal)
            {
                this.session = session;
                this.hutId = hutId;
                this.hutGlobal = hutGlobal;
                const string guid = "HumanUnitInvulnerability_Serp";
                Runner.Require(Chainloader.PluginInfos.TryGetValue(guid, out var plugin) &&
                    !ReferenceEquals(plugin.Instance, null), "the scoped Hunter approach protection package is unavailable");
                var method = plugin.Instance.GetType().GetMethod("BeginHunterApproachProtection",
                    new[] { typeof(long), typeof(int), typeof(uint), typeof(int), typeof(uint) });
                Runner.Require(method != null && method.IsStatic && method.ReturnType == typeof(IDisposable),
                    "the protection package has no Hunter approach API");
                begin = (Func<long, int, uint, int, uint, IDisposable>)Delegate.CreateDelegate(
                    typeof(Func<long, int, uint, int, uint, IDisposable>), method);
                time = GameTimeManagerAPI.Instance;
                time.OnTick += Observe;
            }

            internal void RequireReady() => Runner.Require(failure == null, failure);

            internal bool Arrived(int id, uint global) => global != 0 && arrivedWorker == (id, global);

            public void Dispose()
            {
                lock (Engine())
                {
                    time.OnTick -= Observe;
                    Release("stage-end");
                }
            }

            private void Observe(int tick)
            {
                if (failure != null) return;
                if (Interlocked.Read(ref FrameworkPlugin.StartedSession) != session ||
                    Interlocked.Read(ref FrameworkPlugin.EndedSession) == session ||
                    !BuildingAccess.TryGetById(hutId, out GameBuilding* hut, out _) ||
                    hut->r_GlobalId != hutGlobal || hut->r_AliveState != AliveState.IsAlive)
                {
                    Release("session-or-hut-ended");
                    return;
                }

                int id = hut->r_WorkerId_1;
                uint global = hut->N0000176A;
                if (global == 0 || !UnitAccess.TryGetById(id, out GameUnit* worker, out _) ||
                    worker->r_GlobalId != global || worker->r_UnitChimp != eChimps.CHIMP_TYPE_HUNTER ||
                    worker->r_ControllableForPlayerId != hut->r_PlayerIdOwner ||
                    !UnitAccess.IsReallyAlive(worker) || worker->r_CurrentHealth == 0 ||
                    worker->r_LinkedProductionBuildingId != hutId || worker->r_LinkedProductionBuildingGlobalId != hutGlobal)
                {
                    Release("assignment-ended");
                    return;
                }

                if (protectedWorker != (id, global))
                    Release("assignment-changed");
                if (IsAtWorkAccess(worker))
                {
                    if (protection != null)
                    {
                        arrivedWorker = (id, global);
                        AcceptLog.Info($"HUNT_APPROACH_ARRIVED worker={id}/{global} hut={hutId}/{hutGlobal} " +
                            $"tile=({worker->r_CurrentTilePositionX},{worker->r_CurrentTilePositionY}) hp={worker->r_CurrentHealth}");
                        Release("work-access-reached");
                    }
                    return;
                }

                if (protection != null || arrivedWorker == (id, global)) return;
                try
                {
                    protection = begin(session, id, global, hutId, hutGlobal) ??
                        throw new InvalidOperationException("Hunter approach API returned no lease");
                    protectedWorker = (id, global);
                    AcceptLog.Info($"HUNT_APPROACH_PROTECTION stage=armed worker={id}/{global} hut={hutId}/{hutGlobal} " +
                        $"tile=({worker->r_CurrentTilePositionX},{worker->r_CurrentTilePositionY}) hp={worker->r_CurrentHealth}");
                }
                catch (Exception ex) { failure = "Hunter approach protection could not be published: " + ex.Message; }
            }

            private void Release(string reason)
            {
                if (protection == null) return;
                protection.Dispose();
                protection = null;
                AcceptLog.Info($"HUNT_APPROACH_PROTECTION stage=released worker={protectedWorker} reason={reason}");
                protectedWorker = default;
            }
        }
    }
}
