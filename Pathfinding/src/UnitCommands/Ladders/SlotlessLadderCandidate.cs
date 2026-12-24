using APIShared;
using APIShared.Units;
using APIShared.Multiplayer;
using System;
using BepInEx.Logging;
using SHCDESE.API.LowLevel;
using Shared;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // Slotless ladders are the base of Pathfinding (user decision 12.12.2026): active whenever the mod runs,
        // independent of the improved manual commands; manualAdmissionReady is hook readiness, not a setting.
        internal bool CanDispatchSlotlessLadders => manualAdmissionReady && !disposed && settings.EnableMod;

        internal bool SlotlessLadderCommandHooksReady =>
            manualAdmissionReady && manualUnitAttackReady && manualBuildingAttackReady && !disposed &&
            CanUseVanillaRegionRejection();

        internal (SlotlessLadderApproach Route, Func<bool> ScopeCurrent) TakeSlotlessGroupApproach(UnitMoveContext move)
        {
            UnitMoveFrame frame = unitMoveFrame;
            var route = frame?.LadderApproach;
            if (route == null || frame.Args.UnitId != move.UnitId || route.EntryX != move.X || route.EntryY != move.Y ||
                frame.LadderScopeCurrent?.Invoke() != true)
                return default;
            frame.LadderApproach = null;
            return (route, frame.LadderScopeCurrent);
        }
    }

    internal static class SlotlessLadderCandidate
    {
        internal const string MultiplayerId = "slotless-ladder-v14";
        private static volatile bool multiplayerAdmitted;

        internal static SlotlessLadderRuntime Runtime { get; private set; }
        internal static bool MultiplayerAdmitted => multiplayerAdmitted;

        internal static void RegisterMultiplayerAdmission()
        {
            SimulationAgreement.Register(PathfindingPlugin.PluginGuid, MultiplayerId, false,
                () => Runtime?.IsMultiplayerReady == true, admitted => multiplayerAdmitted = admitted);
        }

        internal static void Initialize(CrusaderLibraryLoadContext context, ManualLogSource log,
            UnitCommandPathRuntime commands)
        {
            if (commands == null)
                return;
            var candidate = new SlotlessLadderRuntime(message => DebugLogHelper.LogInfo(log, message),
                () => commands.CanDispatchSlotlessLadders, () => commands.SlotlessLadderCommandHooksReady,
                commands.TakeSlotlessGroupApproach);
            if (!commands.TryBindSlotlessLadderCursor(out var cursor, out string reason) ||
                !commands.TryBindSlotlessLadderGroupMove(out var groupMove, out reason) ||
                !commands.TryBindSlotlessLadderPlacement(context, out var placement, out reason) ||
                !commands.TryBindSlotlessLadderAttackCursor(context, candidate.TryOfferCursor,
                    out var attackCursor, out reason) ||
                !NativeLadderHooks.TryInstall(context, log, candidate, commands, out var hooks, out reason))
            {
                DebugLogHelper.LogError(log, "SLOTLESS_LADDERS_INACTIVE: " + reason);
                return;
            }

            var api = ApiShared.ForMod(PathfindingPlugin.PluginGuid);
            api.WhenReady(_ =>
            {
                if (!candidate.Activate(api, hooks, out string activationFailure))
                {
                    DebugLogHelper.LogError(log, "SLOTLESS_LADDERS_INACTIVE: " + activationFailure);
                    return;
                }
                Runtime = candidate;
                cursor.SetEnabled(true);
                attackCursor.SetEnabled(true);
                groupMove.SetEnabled(true);
                placement.SetEnabled(true);
            });
        }
    }
}
