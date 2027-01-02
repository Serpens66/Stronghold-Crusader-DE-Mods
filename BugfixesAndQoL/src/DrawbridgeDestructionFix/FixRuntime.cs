using APIShared.Modifiers;
using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Threading;

namespace BugfixesAndQoL.DrawbridgeDestructionFix
{
    internal sealed unsafe class FixRuntime
    {
        private readonly ManualLogSource log;
        private readonly ThreadLocal<Stack<Probe>> probes = new ThreadLocal<Stack<Probe>>(() => new Stack<Probe>(4));
        private IDisposable damageSubscription;
        private DrawbridgeProtection protection;
        private bool published;
        private int confirmed, errorLogged, lastEnabled = -1;

        internal FixRuntime(ManualLogSource log) { this.log = log; }

        internal void Install(bool enableMod, bool enableFix)
        {
            if (!DrawbridgeProtection.TryRegister(new EffectKey(BugfixesAndQoLPlugin.PluginGuid, "drawbridge"),
                out protection, out string reason)) throw new InvalidOperationException(reason);
            published = true;
            SetEnabled(enableMod, enableFix);
            Info("DRAWBRIDGE_FIX_INSTALLED owner=APIShared");
            damageSubscription = BuildingR3EventHooks.OnBuildingTileTakeDamage.Observable.Subscribe(OnDamage);
        }

        internal void SetEnabled(bool enableMod, bool enableFix)
        {
            if (!published) return;
            bool enabled = BridgePolicy.IsEnabled(enableMod, enableFix);
            protection.SetEnabled(enabled);
            if (Interlocked.Exchange(ref lastEnabled, enabled ? 1 : 0) != (enabled ? 1 : 0))
                Info("DRAWBRIDGE_FIX_ACTIVE enabled=" + enabled);
        }

        private int Entered => protection.Entries;
        private int Suppressed => protection.ProtectedHits;
        private void OnDamage(BuildingTileTakeDamageEventArgs args)
        {
            // After the one confirmation, no stack, SDK lookup or formatting occurs on this observer path.
            Shared.DevDiag.Count("drawbridge.damageEvents");
            if (!published || Volatile.Read(ref confirmed) != 0) return;
            if (args.Phase == EventHookPhase.Pre)
            {
                Probe capture = default;
                try
                {
                    if (Volatile.Read(ref lastEnabled) == 1 && args.Unknown3 == 1 && GameTileManagerAPI.Instance.IsValidTileId(args.TileId))
                    {
                        int id = GameTileManagerAPI.Instance.GetTileBuildingId(args.TileId);
                        if (id > 0 && APIShared.BuildingAccess.TryGetById(id, out GameBuilding* building, out _) &&
                            building->r_AliveState == AliveState.IsAlive &&
                            (building->r_BuildingType == eStructs.STRUCT_GATE_MAIN || building->r_BuildingType == eStructs.STRUCT_GATE_INNER))
                        {
                            capture = new Probe { Id = id, Global = building->r_GlobalId, Hp = building->r_CurrentHealth,
                                X = building->r_TilePositionXBegin, Y = building->r_TilePositionYBegin, Entered = Entered, Suppressed = Suppressed };
                        }
                    }
                }
                catch (Exception error) { Error("DRAWBRIDGE_FIX_DIAGNOSTIC_ERROR " + error.Message); }
                probes.Value.Push(capture);
                return;
            }
            if (args.Phase != EventHookPhase.Post) return;
            try
            {
                var stack = probes.Value;
                if (stack.Count == 0) { Error("DRAWBRIDGE_FIX_DIAGNOSTIC_ERROR: unmatched Post"); return; }
                Probe capture = stack.Pop();
                // Exactly one native entry excludes ambiguous nested attribution. Counters prove the guard ran.
                if (capture.Id == 0 || Entered - capture.Entered != 1 || Suppressed - capture.Suppressed != 1) return;
                if (!APIShared.BuildingAccess.TryGetById(capture.Id, out GameBuilding* building, out _) ||
                    building->r_GlobalId != capture.Global || building->r_AliveState != AliveState.IsAlive || building->r_CurrentHealth <= 0) return;
                if (Interlocked.Exchange(ref confirmed, 1) == 0)
                    Info("DRAWBRIDGE_FIX_CONFIRMED building=" + capture.Id + "/g" + capture.Global + "; xy=" + capture.X + "," + capture.Y +
                        "; hp=" + capture.Hp + "->" + building->r_CurrentHealth + "; nativeProtectedHit=true; afterStartupCleanup=true");
            }
            catch (Exception error) { Error("DRAWBRIDGE_FIX_DIAGNOSTIC_ERROR " + error.Message); }
        }
        private void Info(string message) { try { Shared.DebugLogHelper.LogInfo(log, message); } catch { } }
        private void Error(string message)
        {
            if (Interlocked.Exchange(ref errorLogged, 1) == 0)
                try { log.LogError("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + message); } catch { }
        }
        private struct Probe { internal int Id, Hp, X, Y, Entered, Suppressed; internal uint Global; }
    }
}
