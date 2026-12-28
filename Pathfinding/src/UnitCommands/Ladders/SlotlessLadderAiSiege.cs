using System;
using System.Collections.Generic;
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
        private const int OutpostRva = 0x30620;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void OutpostDelegate(IntPtr manager, int tribe);
        private readonly OutpostDelegate outpostCallback;
        private OutpostDelegate stockOutpost;
        private NativeDetour<OutpostDelegate> outpostHook;

        private void DispatchOutpost(IntPtr manager, int tribe)
        {
            var parent = UnitCommandPathRuntime.CurrentOutpost;
            UnitCommandPathRuntime.CurrentOutpost = ready && runtime.HasActiveLadders
                ? new UnitCommandPathRuntime.OutpostFrame { Tribe = tribe } : default;
            try { stockOutpost(manager, tribe); }
            finally { UnitCommandPathRuntime.CurrentOutpost = parent; }
        }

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

        // A strategic query is synchronous on the simulation thread. Reuse storage, never
        // connectivity: installation, removal, ownership and region ids can all change.
        private readonly List<SlotlessLadderRuntime.InstalledLadder> aiLadders =
            new List<SlotlessLadderRuntime.InstalledLadder>();
        private readonly HashSet<int> aiReached = new HashSet<int>();
        private readonly Queue<int> aiFrontier = new Queue<int>();

        private bool HasAiLadderPath(SlotlessLadderRuntime ladder, int player, int source, int target)
        {
            if (nativePathManager == IntPtr.Zero || originalRegionPairReachability == null ||
                source <= 0 || target <= 0 || source == target) return false;
            aiLadders.Clear();
            ladder.CollectInstalled(aiLadders);
            var players = GamePlayerManagerAPI.Instance;
            aiReached.Clear();
            aiFrontier.Clear();
            aiReached.Add(source);
            aiFrontier.Enqueue(source);
            // CF400 searches from the defender's keep door back to the attacker's door. Keep native
            // portal admission (including captured gates) for every leg between ladder ends.
            while (aiFrontier.Count != 0)
            {
                int current = aiFrontier.Dequeue();
                if (current != source && Connected(current, target)) return true;
                for (int i = aiLadders.Count - 1; i >= 0; --i)
                {
                    var edge = aiLadders[i];
                    int a = edge.FootComponent, b = edge.CrestComponent;
                    if (a <= 0 || b <= 0 || a == b || !players.IsPlayerIdValid(edge.Owner) ||
                        !players.IsPlayerAlliedTo(player, edge.Owner)) continue;
                    if (current != a && current != b && !Connected(current, a) && !Connected(current, b)) continue;
                    if (a == target || b == target) return true;
                    if (aiReached.Add(a)) aiFrontier.Enqueue(a);
                    if (aiReached.Add(b)) aiFrontier.Enqueue(b);
                    aiLadders[i] = aiLadders[aiLadders.Count - 1];
                    aiLadders.RemoveAt(aiLadders.Count - 1);
                }
            }
            return false;

            bool Connected(int from, int to) => from == to || QueryGroupRegionPreservingState(
                player, from, to, (int)PathConnectionQueryMode.IncludeAll) != 0;
        }

        internal bool HasAiSiegeLadder(SlotlessLadderRuntime ladder, int attacker, int defender)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!CanDispatchSlotlessLadders || !CanUseVanillaRegionRejection() || !players.IsPlayerIdValid(attacker) ||
                !players.IsAIPlayer(attacker) || !players.TryGetPlayerResourcesById(attacker, out var own) ||
                own == null || own->r_SiegeAttackTargetPlayerId != defender ||
                !players.IsPlayerIdValid(defender) || players.IsPlayerAlliedTo(attacker, defender) ||
                !players.TryGetPlayerResourcesById(defender, out var enemy) || enemy == null ||
                !IsValidTileId((int)own->r_KeepDoorTileId) || !IsValidTileId((int)enemy->r_KeepDoorTileId))
                return false;
            return HasAiLadderPath(ladder, attacker, unchecked((short)pathRegionGrid[(int)enemy->r_KeepDoorTileId]),
                unchecked((short)pathRegionGrid[(int)own->r_KeepDoorTileId]));
        }

        // Phase six already chose to assault. Only the actual Lord order needs coordinates.
        internal AiLadderAssault PrepareAiLadderAssault(SlotlessLadderRuntime ladder, int attacker)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!CanDispatchSlotlessLadders || !CanUseVanillaRegionRejection() || !players.IsPlayerIdValid(attacker) ||
                !players.IsAIPlayer(attacker) || !players.TryGetPlayerResourcesById(attacker, out var own) || own == null)
                return default;
            int defender = (int)own->r_SiegeAttackTargetPlayerId;
            if (!players.IsPlayerIdValid(defender) || players.IsPlayerAlliedTo(attacker, defender) ||
                !players.TryGetPlayerResourcesById(defender, out var enemy) || enemy == null ||
                !UnitAccess.TryGetById((int)enemy->r_LordUnitId, out GameUnit* lord, out _) ||
                !UnitAccess.IsReallyAlive(lord) || lord->r_GlobalId != enemy->r_LordUnitGlobalId ||
                lord->r_ControllableForPlayerId != defender || !IsValidTileId((int)lord->r_CurrentPositionTileId) ||
                !ladder.HasTeamLadder(attacker))
                return default;
            return new AiLadderAssault { Player = attacker, X = lord->r_CurrentTilePositionX, Y = lord->r_CurrentTilePositionY };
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
