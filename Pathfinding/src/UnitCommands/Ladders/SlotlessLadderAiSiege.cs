using System;
using System.Runtime.InteropServices;
using APIShared;
using RedBird.Backends.NativeX64;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class NativeLadderHooks
    {
        private const int AiKeepAccessRva = 0xCF400, AiAssaultRva = 0x3B450;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AiKeepAccessDelegate(IntPtr manager, int attacker, int defender);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AiAssaultDelegate(IntPtr manager, int attacker);

        private readonly UnitCommandPathRuntime commands;
        private readonly AiKeepAccessDelegate aiKeepAccessCallback;
        private readonly AiAssaultDelegate aiAssaultCallback;
        private AiKeepAccessDelegate stockAiKeepAccess;
        private AiAssaultDelegate stockAiAssault;
        private NativeDetour<AiKeepAccessDelegate> aiKeepAccessHook;
        private NativeDetour<AiAssaultDelegate> aiAssaultHook;

        private int CheckAiKeepAccess(IntPtr manager, int attacker, int defender)
        {
            int stock = stockAiKeepAccess(manager, attacker, defender);
            if (stock != 0 || !ready || !runtime.HasActiveLadders)
                return stock;
            try { return commands.HasAiSiegeLadder(runtime, attacker, defender) ? 1 : stock; }
            catch (Exception error) { LogRuntimeFault("AI siege keep access", error); return stock; }
        }

        private int DispatchAiAssault(IntPtr manager, int attacker)
        {
            var parent = UnitCommandPathRuntime.CurrentAiLadderAssault;
            UnitCommandPathRuntime.CurrentAiLadderAssault = default;
            try
            {
                if (ready && runtime.HasActiveLadders)
                {
                    try { UnitCommandPathRuntime.CurrentAiLadderAssault = commands.PrepareAiLadderAssault(runtime, attacker); }
                    catch (Exception error) { LogRuntimeFault("AI siege assault", error); }
                }
                return stockAiAssault(manager, attacker);
            }
            finally { UnitCommandPathRuntime.CurrentAiLadderAssault = parent; }
        }
    }

    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        [ThreadStatic] internal static AiLadderAssault CurrentAiLadderAssault;
        internal struct AiLadderAssault
        {
            internal int Player, X, Y;
        }

        // Vanilla skips Cover for the Lord move. Fixes can admit it and other groups.
        private static readonly AITribeStorageRole16[] AiAssaultRoles =
        {
            AITribeStorageRole16.SiegeWall0, AITribeStorageRole16.SiegeWall1, AITribeStorageRole16.SiegeWall2,
            AITribeStorageRole16.SiegeWall3, AITribeStorageRole16.SiegeWall4, AITribeStorageRole16.SiegeWall5,
            AITribeStorageRole16.SiegeWall6, AITribeStorageRole16.SiegeWall7, AITribeStorageRole16.SiegeReserve0,
            AITribeStorageRole16.SiegeReserve1, AITribeStorageRole16.SiegeDiversion, AITribeStorageRole16.SiegeAssassins,
            AITribeStorageRole16.SiegeCover0, AITribeStorageRole16.SiegeCover1, AITribeStorageRole16.SiegeCover2,
            AITribeStorageRole16.SiegeShock, AITribeStorageRole16.SiegeStorm1, AITribeStorageRole16.SiegeStorm2,
            AITribeStorageRole16.SiegeMoat
        };

        internal bool HasAiSiegeLadder(SlotlessLadderRuntime ladder, int attacker, int defender) =>
            PrepareAiLadderAssault(ladder, attacker, defender).Player != 0;

        internal AiLadderAssault PrepareAiLadderAssault(SlotlessLadderRuntime ladder, int attacker, int defender = 0)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!CanDispatchSlotlessLadders || !CanUseVanillaRegionRejection() || !players.IsPlayerIdValid(attacker) ||
                !players.IsAIPlayer(attacker) || !players.TryGetPlayerResourcesById(attacker, out var own) ||
                own == null || (defender != 0 && own->r_SiegeAttackTargetPlayerId != defender))
                return default;
            defender = (int)own->r_SiegeAttackTargetPlayerId;
            if (!players.IsPlayerIdValid(defender) || players.IsPlayerAlliedTo(attacker, defender) ||
                !players.TryGetPlayerResourcesById(defender, out var enemy) || enemy == null ||
                !UnitAccess.TryGetById((int)enemy->r_LordUnitId, out GameUnit* lord, out _) ||
                !UnitAccess.IsReallyAlive(lord) || lord->r_GlobalId != enemy->r_LordUnitGlobalId ||
                lord->r_ControllableForPlayerId != defender)
                return default;
            int destination = (int)lord->r_CurrentPositionTileId;
            if (!IsValidTileId(destination) || !IsValidTileId((int)own->r_KeepTileId) ||
                !IsValidTileId((int)enemy->r_KeepTileId))
                return default;
            int source = unchecked((short)pathRegionGrid[(int)own->r_KeepTileId]);
            int target = unchecked((short)pathRegionGrid[(int)enemy->r_KeepTileId]);
            if (source <= 0 || target <= 0 || source == target || unchecked((short)pathRegionGrid[destination]) != target)
                return default;

            // CF400 asks for a team connection. Unit permission belongs to the later concrete order.
            return ladder.HasAiSiegeConnection(attacker, source, target)
                ? new AiLadderAssault { Player = attacker, X = lord->r_CurrentTilePositionX, Y = lord->r_CurrentTilePositionY }
                : default;
        }

        private static bool IsAiLadderAssaultMove(TribeIssueOrderMoveHereEventArgs args, GameTribe* tribe)
        {
            var assault = CurrentAiLadderAssault;
            if (assault.Player == 0 || tribe->r_PlayerIdOwner != assault.Player ||
                args.MoveType != TribeMoveType.NoChange || args.IsNewOrder || args.IsPatrolPath != (short)TribePatrolMode.None ||
                args.TileX != assault.X || args.TileY != assault.Y)
                return false;

            // Honor the actual native choice. This also covers Fixes' alternate assault selection.
            var tribes = GameTribeManagerAPI.Instance;
            foreach (var role in AiAssaultRoles)
                if (tribes.TryGetAITribeStorageRole(assault.Player, role, out ushort id, out uint globalId) &&
                    args.TribeId == id && tribe->r_GlobalId == globalId)
                    return true;
            return false;
        }
    }
}
