using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Pathfinding;
using APIShared.Units;
using APIShared.Units.AiMilitary;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Shared;

namespace BugfixesAndQoL
{
    internal sealed unsafe class AiEngageWallFixRuntime : IUnitMoveObserver
    {
        private const int PlayerLimit = 8, MapWidth = 800, TileCount = 320800;
        private const int UnitManagerRva = 0x67E8400, UnitRecordBase = 0x658, UnitRecordSize = 0x490;
        private const int UnitSpecialAttack = 0x6E8 - UnitRecordBase;
        private const int PathBufferBase = 0xB4FE78, PathBufferSize = 1000;
        private const int PositionMaskRva = 0x3A11EA4, RowsRva = 0x402FF2C, TileYTableRva = 0x3AAE2A4;
        private const int DirectionBitsRva = 0x51890D0, ComponentsRva = 0x50EC690, TileFlagsRva = 0x48F71B0;
        private const int WallOwnerRva = 0x4E79D90, HeightRva = 0x4DDD350, GroundHeightRva = 0x4E2B870;
        private const int WallOwnerMask = 7, MinimumWallHeight = 20;
        private const int AvoidanceEnabledRva = 0x2F7A690, AvoidanceGridRva = 0x51D75F0;
        private const int SearchStampsRva = 0x52C2550, PathContextRva = 0x60AD660, MoveRva = 0x196280;
        private const int WallTaskCountRva = 0x2EA70E4, WallTaskOwnerRva = 0x2EA70DC, WallTasksRva = 0x2EA70EC;
        private const int WallTaskOwnerStride = 0x177BC, MaxWallTasks = 1000;
        private const int WallCostLimit = 9999, InitialWallScore = 1000, RoutesPerGroupPass = 4;
        private struct DispatchFrame
        {
            internal long Invocation;
            internal int Tribe, Routes;
        }
        private const ushort WallAttackState = 101;
        private const TilePropertyFlag SpecialSurface = TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated | TilePropertyFlag.IsMoat;
        private const TilePropertyFlag ForbiddenEndpoint = TilePropertyFlag.RealityEdge | TilePropertyFlag.MapBorder;
        private const int PathModeStart = 0x80, PathOutput = 0x155F60, PathHeaderSize = 0xB0;
        // Reserve the directly audited route journal only after the broker validates the final call.
        private const int SearchGenerationLimit = 32000;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate long MoveUnit(IntPtr manager, int unit, int x, int y, int extra);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WallTask
        {
            internal int Target, Stand, Cost, AssignedUnit;
        }

        private static readonly sbyte[] MoveX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly sbyte[] MoveY = { -1, -1, 0, 1, 1, 1, 0, -1 };

        private static readonly byte[] MoveEntry =
        {
            0x48, 0x89, 0x5C, 0x24, 0x20, 0x55, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55, 0x41, 0x56, 0x41, 0x57
        };

        [ThreadStatic] private static MoveAttempt current;
        [ThreadStatic] private static List<DispatchFrame> dispatches;
        private readonly ManualLogSource log;
        private readonly AiEngageWallNative native = new AiEngageWallNative();
        private readonly AiEngageWallNative.OnUnitTargetMiss callback;
        private byte* image;
        private MoveUnit move;
        private volatile bool enabled;
        private bool loggedCallbackError;

        internal AiEngageWallFixRuntime(ManualLogSource log)
        {
            this.log = log;
            callback = OnUnitTargetMiss;
        }

        internal bool IsAvailable => native.IsAvailable && UnitMoveEvents.IsAvailable && AiStrategicOrderEvents.IsAvailable;
        internal bool CheckIntegrity() => IsAvailable && native.CheckIntegrity();
        internal void SetEnabled(bool value) => enabled = value;

        internal void Initialize(CrusaderLibraryLoadContext context)
        {
            try
            {
                if (context == null || context.Memory.Length <= WallTasksRva + (PlayerLimit + 1) * WallTaskOwnerStride ||
                    !context.Memory.Slice(MoveRva, MoveEntry.Length).SequenceEqual(MoveEntry))
                    throw new InvalidOperationException("The reference unit movement contract differs.");
                image = (byte*)context.ModuleHandle;
                move = Marshal.GetDelegateForFunctionPointer<MoveUnit>((IntPtr)(image + MoveRva));
                if (!UnitMoveEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid, AiEngageWallNative.Feature,
                    this, out string reason, int.MaxValue, () => current != null))
                    throw new InvalidOperationException(reason);
                if (!AiStrategicOrderEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid, AiEngageWallNative.Feature,
                    BeforeDispatch, AfterDispatch, out reason))
                    throw new InvalidOperationException(reason);
                native.Install(context, callback);
                DebugLogHelper.LogInfo(log, "AI Engage Units wall fallback is available.");
            }
            catch (Exception error)
            {
                DebugLogHelper.LogHookInstallFailure(log, AiEngageWallNative.Feature, "Engage Units selector call", error.ToString());
            }
        }

        private void BeforeDispatch(AiStrategicOrderObservation order)
        {
            if (!enabled && (dispatches == null || dispatches.Count == 0)) return;
            if (dispatches == null) dispatches = new List<DispatchFrame>(2);
            // Another synchronous order masks the enclosing frame for its duration.
            dispatches.Add(new DispatchFrame { Invocation = order.InvocationId,
                Tribe = order.ActionCode == (int)AITribeObjectiveRole.Unknown19 ? order.TribeId : 0 });
        }

        private void AfterDispatch(AiStrategicOrderObservation order)
        {
            int index = dispatches == null ? -1 : dispatches.Count - 1;
            if (index >= 0 && dispatches[index].Invocation == order.InvocationId) dispatches.RemoveAt(index);
        }

        private void OnUnitTargetMiss(int groupId, int unitId)
        {
            if (!enabled || !IsAvailable || current != null || MultiplayerResyncEvents.IsInProgress ||
                dispatches == null || dispatches.Count == 0) return;
            DispatchFrame frame = dispatches[dispatches.Count - 1];
            if (frame.Tribe != groupId || frame.Routes >= RoutesPerGroupPass) return;
            try
            {
                if (!TryReadGroup(groupId, unitId, out GameTribe* group, out GameUnit* unit, out int owner, out int victim))
                    return;
                byte* ownerTable = image + owner * WallTaskOwnerStride;
                int count = *(int*)(ownerTable + WallTaskCountRva);
                if ((uint)(count - 1) >= MaxWallTasks || *(int*)(ownerTable + WallTaskOwnerRva) != victim)
                    return;

                byte* raw = (byte*)unit - sizeof(int);
                if (raw != image + UnitManagerRva + UnitRecordBase + unitId * UnitRecordSize ||
                    !TryMovementStart(unit, out int startX, out int startY, out int start) ||
                    HasCurrentWallOrder(unit, victim) || !OrdinaryGround(start))
                    return;
                var gatePolicy = EnemyGatePathPolicyBridge.Current;
                WallTask* rows = (WallTask*)(ownerTable + WallTasksRva);
                WallTask* selected = null;
                int standX = 0, standY = 0, score = InitialWallScore;
                for (int index = 0; index < count; index++)
                {
                    WallTask* candidate = rows + index;
                    if (candidate->AssignedUnit != 0 || candidate->Cost >= WallCostLimit ||
                        !TryTilePosition(candidate->Stand, out int x, out int y))
                        continue;
                    int distance = Math.Max(Math.Abs(x - unit->r_CurrentTilePositionX), Math.Abs(y - unit->r_CurrentTilePositionY));
                    int candidateScore = unchecked(distance + 8 * candidate->Cost);
                    if (candidateScore >= score || !IsVictimWall(candidate->Target, victim) || !TryTilePosition(candidate->Target, out _, out _) ||
                        !CanMoveStraight(owner, gatePolicy, startX, startY, start, x, y, candidate->Stand))
                        continue;
                    selected = candidate;
                    standX = x;
                    standY = y;
                    score = candidateScore;
                }
                if (selected == null) return;
                var attempt = new MoveAttempt(this, unitId, groupId, group->r_GlobalId, unit->r_GlobalId,
                    owner, victim, selected, *selected, standX, standY, frame.Invocation);
                current = attempt;
                try
                {
                    UnitMoveEvents.TryRun(BugfixesAndQoLPlugin.PluginGuid, unitId, standX, standY, 0, attempt.Validate,
                        () => move((IntPtr)(image + UnitManagerRva), unitId, standX, standY, 0), out var result, out _);
                    if (result.IsCurrentWorld) attempt.RestorePendingModes();
                }
                finally { current = null; }
            }
            catch (Exception error)
            {
                if (!loggedCallbackError)
                {
                    loggedCallbackError = true;
                    DebugLogHelper.LogError(log, "AI Engage Units wall fallback failed: " + error);
                }
            }
        }

        public IUnitMoveInvocation TryBegin(UnitMoveContext context)
        {
            MoveAttempt attempt = current;
            if (attempt == null || context.OriginOwnerGuid != BugfixesAndQoLPlugin.PluginGuid ||
                context.UnitId != attempt.UnitId || context.X != attempt.X || context.Y != attempt.Y || context.Extra != 0)
                return null;
            attempt.Begin();
            return attempt;
        }

        private static bool TryReadGroup(int groupId, int unitId, out GameTribe* group, out GameUnit* unit,
            out int owner, out int victim)
        {
            group = null;
            unit = null;
            owner = victim = 0;
            var tribes = GameTribeManagerAPI.Instance;
            if (tribes == null || groupId <= 0 || !tribes.IsValidId(groupId) ||
                !tribes.TryGetTribeById(groupId, out group) || group == null ||
                group->r_AliveState != AliveState.IsAlive || group->r_GlobalId == 0 ||
                group->r_LeaderUnitId == 0 || !UnitAccess.TryGetById(unitId, out unit, out _) ||
                !UnitAccess.IsReallyAlive(unit) || unit->r_TribeId != groupId)
                return false;
            owner = group->r_PlayerIdOwner;
            if (owner < 1 || owner > PlayerLimit || unit->r_ControllableForPlayerId != owner ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(owner, out GamePlayerResources* resources) ||
                resources == null || (resources->r_AISiegeState != 4 && resources->r_AISiegeState != 5) ||
                !tribes.TryGetAITribeStorageRole(owner, AITribeStorageRole16.SiegeShock, out ushort storedId, out uint storedGlobal) ||
                storedId != groupId || storedGlobal != group->r_GlobalId)
                return false;
            victim = unchecked((int)resources->r_SiegeAttackTargetPlayerId);
            return victim >= 1 && victim <= PlayerLimit && victim != owner;
        }

        private bool HasCurrentWallOrder(GameUnit* unit, int victim) => unit->r_AIState == WallAttackState &&
            unit->r_AIObjectiveRole2 == AITribeObjectiveRole.MoatDiggers &&
            IsVictimWall(unchecked((int)unit->r_AI_ContextTargetBuildingTileId), victim) &&
            (unit->r_PathPlanStateBitFlags != 0 ||
             (Math.Abs(unit->r_ContextTargetTileX - unit->r_CurrentTilePositionX) +
              Math.Abs(unit->r_ContextTargetTileY - unit->r_CurrentTilePositionY) == 1));

        private bool TryMovementStart(GameUnit* unit, out int x, out int y, out int start)
        {
            x = y = start = 0;
            // 1946A0 may turn an adjacent special attack into another command.
            // The ordinary native branch does not mutate state in that check.
            if (*(short*)((byte*)unit - sizeof(int) + UnitSpecialAttack) != 0) return false;
            var profiles = APIShared.ScriptExtenderReplacements.GamePathingManagerAPI.Instance.GetUnitTypePathfindingProfiles();
            int type = (int)APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp);
            if ((uint)type >= (uint)profiles.Length ||
                (profiles[type] != PathfindingProfile.Default && profiles[type] != PathfindingProfile.Large))
                return false;
            // Ensure native 19B1B0 cannot normalize position or modify the occupancy lists.
            if (!TryMapTile(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY, out int currentTile) ||
                unit->r_CurrentPositionTileId != currentTile || !OrdinaryGround(currentTile))
                return false;
            bool useCurrent = unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8;
            x = useCurrent ? unit->r_CurrentTilePositionX : unit->r_NextTilePositionX2;
            y = useCurrent ? unit->r_CurrentTilePositionY : unit->r_NextTilePositionY2;
            return TryMapTile(x, y, out start);
        }

        private bool TryMapTile(int x, int y, out int tile)
        {
            tile = -1;
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || image[PositionMaskRva + y * MapWidth + x] == 0)
                return false;
            tile = *(int*)(image + RowsRva + y * 12) + x;
            return (uint)tile < TileCount;
        }

        private bool TryTilePosition(int tile, out int x, out int y)
        {
            x = y = 0;
            if ((uint)tile >= TileCount) return false;
            y = ((short*)(image + TileYTableRva))[tile];
            if ((uint)y >= MapWidth) return false;
            x = tile - *(int*)(image + RowsRva + y * 12);
            return TryMapTile(x, y, out int packed) && packed == tile;
        }

        private TilePropertyFlag Flags(int tile) => ((TilePropertyFlag*)(image + TileFlagsRva))[tile];
        private bool IsVictimWall(int tile, int victim) => (uint)tile < TileCount &&
            (Flags(tile) & (TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedLow)) != 0 &&
            (Flags(tile) & TilePropertyFlag.GoodsyardRelated) == 0 &&
            (image[WallOwnerRva + tile] & WallOwnerMask) + 1 == victim &&
            image[HeightRva + tile] - image[GroundHeightRva + tile] > MinimumWallHeight;
        private bool OrdinaryGround(int tile) => (Flags(tile) & (SpecialSurface | ForbiddenEndpoint)) == 0;

        private bool CanMoveStraight(int owner, IEnemyGatePathPolicy gatePolicy, int x, int y, int start,
            int targetX, int targetY, int target)
        {
            var regions = (short*)(image + ComponentsRva);
            if (!OrdinaryGround(target) || regions[start] <= 0 || regions[start] != regions[target])
                return false;
            // F3060/F32B0 use the sign of each difference, not a Bresenham line.
            bool avoidance = *(int*)(image + AvoidanceEnabledRva) != 0;
            bool checkGates = gatePolicy?.HasPublishedMask == true;
            bool tileRules = RouteTileRules.HasRules;
            int tile = start;
            while (tile != target)
            {
                int dx = Math.Sign(targetX - x), dy = Math.Sign(targetY - y);
                if (dx == 0 && dy == 0) return false;
                int direction = dy < 0 ? (dx < 0 ? 7 : dx > 0 ? 1 : 0) :
                    dy > 0 ? (dx < 0 ? 5 : dx > 0 ? 3 : 4) : (dx < 0 ? 6 : 2);
                if ((image[DirectionBitsRva + tile] & (1 << direction)) == 0 ||
                    (avoidance && image[AvoidanceGridRva + tile] != 0) ||
                    (checkGates && !gatePolicy.IsDirectionAllowed(owner, tile, direction)))
                    return false;
                x += dx;
                y += dy;
                if (!TryMapTile(x, y, out tile) || !OrdinaryGround(tile))
                    return false;
                if (tileRules &&
                    RouteTileRules.GetEffect(x, y, owner, out _) == RouteTileEffect.Forbidden)
                    return false;
            }
            return true;
        }

        private sealed class MoveAttempt : IUnitMoveInvocation
        {
            private readonly AiEngageWallFixRuntime owner;
            private readonly int groupId, player, victim;
            private readonly uint groupGlobal, unitGlobal;
            private readonly long dispatchInvocation;
            private readonly WallTask* row;
            private readonly WallTask planned;
            private byte[] unitBackup, pathBackup, shadowBackup, managerHeader, managerOutput, memoryHelper;
            private short[] routeStamps;
            private int[] routeTiles;
            private int routeStartX, routeStartY;
            private bool awaitingOriginal, captured, completed;

            internal readonly int UnitId, X, Y;

            internal MoveAttempt(AiEngageWallFixRuntime owner, int unitId, int groupId, uint groupGlobal, uint unitGlobal,
                int player, int victim, WallTask* row, WallTask planned, int x, int y, long dispatchInvocation)
            {
                this.owner = owner;
                this.groupId = groupId;
                this.groupGlobal = groupGlobal;
                this.unitGlobal = unitGlobal;
                this.player = player;
                this.victim = victim;
                this.row = row;
                this.planned = planned;
                this.dispatchInvocation = dispatchInvocation;
                UnitId = unitId;
                X = x;
                Y = y;
            }

            internal void Begin() => awaitingOriginal = true;

            private byte* UnitManager => owner.image + UnitManagerRva;
            private byte* UnitPath => UnitManager + PathBufferBase + UnitId * PathBufferSize;
            private byte* PathContext => owner.image + PathContextRva;

            private bool CurrentGroup(out GameTribe* group, out GameUnit* unit) =>
                TryReadGroup(groupId, UnitId, out group, out unit, out int liveOwner, out int liveVictim) &&
                liveOwner == player && liveVictim == victim && group->r_GlobalId == groupGlobal && unit->r_GlobalId == unitGlobal;

            private bool CurrentTask() => row->AssignedUnit == 0 && row->Target == planned.Target &&
                row->Stand == planned.Stand && row->Cost == planned.Cost && owner.IsVictimWall(planned.Target, victim);

            internal bool Validate()
            {
                if (!CurrentGroup(out _, out GameUnit* unit)) return false;
                if (completed) return true;
                if (!owner.enabled || MultiplayerResyncEvents.IsInProgress || !CurrentTask() ||
                    !owner.TryMovementStart(unit, out int x, out int y, out int start) ||
                    !owner.CanMoveStraight(player, EnemyGatePathPolicyBridge.Current, x, y, start, X, Y, planned.Stand))
                    return false;
                if (awaitingOriginal && !captured)
                {
                    int generation = *(int*)(PathContext + sizeof(int));
                    if (generation < 0 || generation > SearchGenerationLimit) return false;
                    int index = dispatches == null ? -1 : dispatches.Count - 1;
                    if (index < 0) return false;
                    DispatchFrame frame = dispatches[index];
                    if (frame.Invocation != dispatchInvocation || frame.Routes >= RoutesPerGroupPass) return false;
                    Capture((byte*)unit - sizeof(int), x, y, generation);
                    frame.Routes++;
                    dispatches[index] = frame;
                    captured = true;
                    // This is an ordinary wall movement, equivalent to the 122800 ground case.
                    new Span<int>(PathContext + PathModeStart, 3).Clear();
                }
                return true;
            }

            private void Capture(byte* raw, int x, int y, int generation)
            {
                routeStartX = x;
                routeStartY = y;
                unitBackup = new ReadOnlySpan<byte>(raw, UnitRecordSize).ToArray();
                pathBackup = new ReadOnlySpan<byte>(UnitPath, PathBufferSize).ToArray();
                shadowBackup = new ReadOnlySpan<byte>(UnitManager + UnitRecordBase, UnitRecordSize).ToArray();
                managerHeader = new ReadOnlySpan<byte>(PathContext, PathHeaderSize).ToArray();
                managerOutput = new ReadOnlySpan<byte>(PathContext + PathOutput, sizeof(long) + sizeof(int)).ToArray();
                memoryHelper = new ReadOnlySpan<byte>(PathContext - 0x18, 0x18).ToArray();
                var stamps = (short*)(owner.image + SearchStampsRva);
                // Only the native generation rollover clears the whole grid.
                if (generation == SearchGenerationLimit)
                {
                    routeStamps = new ReadOnlySpan<short>(stamps, TileCount).ToArray();
                    return;
                }

                int count = 1 + Math.Max(Math.Abs(X - x), Math.Abs(Y - y));
                routeTiles = new int[count];
                routeStamps = new short[count];
                for (int i = 0; i < count; i++)
                {
                    owner.TryMapTile(x, y, out int tile);
                    routeTiles[i] = tile;
                    routeStamps[i] = stamps[tile];
                    x += Math.Sign(X - x);
                    y += Math.Sign(Y - y);
                }
            }

            internal void RestorePendingModes()
            {
                if (captured && !completed) RestoreModes();
            }

            private void RestoreModes() => managerHeader.AsSpan(PathModeStart, 3 * sizeof(int))
                .CopyTo(new Span<byte>(PathContext + PathModeStart, 3 * sizeof(int)));

            public void Complete(UnitMoveCompletion completion)
            {
                completed = true;
                if (!captured || !completion.IsCurrentWorld) return;
                RestoreModes();
                if (!CurrentGroup(out GameTribe* group, out GameUnit* unit)) return;
                // Accept only actual native success for our exact destination. The existing
                // movement broker has already refused any edited or vetoed wrapper inputs.
                if (!completion.NativeInvoked || !completion.NativeReturned || completion.NativeResult != 1 ||
                    !PublishedRouteReachesStand(unit) || !CurrentTask())
                {
                    Restore((byte*)unit - sizeof(int));
                    return;
                }

                if (owner.TryTilePosition(planned.Target, out int wallX, out int wallY))
                {
                    // 122800 commits 101 / 0x3F2 and the attacked tile. Its 0x3F2 enum label
                    // covers wall jobs as well as the older moat-related branch.
                    row->AssignedUnit = UnitId;
                    unit->r_AIState = WallAttackState;
                    unit->r_AIObjectiveRole2 = AITribeObjectiveRole.MoatDiggers;
                    unit->r_AI_ContextTargetBuildingTileId = (uint)planned.Target;
                    unit->r_ContextTargetTileX = (ushort)wallX;
                    unit->r_ContextTargetTileY = (ushort)wallY;
                    if (group->r_LeaderUnitId == UnitId)
                        *(short*)((byte*)group + 0x26) = (short)AITribeObjectiveRole.MoatDiggers;
                    if (unit->r_TribeLeaderUnitId == UnitId)
                    {
                        *(short*)((byte*)group + 0x560) = (short)wallX;
                        *(short*)((byte*)group + 0x562) = (short)wallY;
                    }
                }
            }

            private bool PublishedRouteReachesStand(GameUnit* unit)
            {
                if (unit->r_TargetTilePositionX2 != X || unit->r_TargetTilePositionY2 != Y ||
                    unit->r_TargetTilePositionX != X || unit->r_TargetTilePositionY != Y ||
                    unit->r_TargetPositionTileId != planned.Stand)
                    return false;
                if (routeStartX == X && routeStartY == Y) return unit->r_PathPlanStateBitFlags == 0;

                int length = unit->r_PathPlanLength;
                if (unit->r_PathPlanStateBitFlags != 2 || length <= 0 || length > 2 * PathBufferSize)
                    return false;
                int x = routeStartX, y = routeStartY;
                for (int i = 0; i < length; i++)
                {
                    int step = (UnitPath[i >> 1] >> ((i & 1) * 4)) & 15;
                    if (step >= MoveX.Length) return false;
                    x += MoveX[step];
                    y += MoveY[step];
                }
                return x == X && y == Y;
            }

            private void Restore(byte* raw)
            {
                unitBackup.AsSpan().CopyTo(new Span<byte>(raw, UnitRecordSize));
                pathBackup.AsSpan().CopyTo(new Span<byte>(UnitPath, PathBufferSize));
                shadowBackup.AsSpan().CopyTo(new Span<byte>(UnitManager + UnitRecordBase, UnitRecordSize));
                managerHeader.AsSpan().CopyTo(new Span<byte>(PathContext, PathHeaderSize));
                managerOutput.AsSpan().CopyTo(new Span<byte>(PathContext + PathOutput, managerOutput.Length));
                memoryHelper.AsSpan().CopyTo(new Span<byte>(PathContext - 0x18, 0x18));
                var stamps = (short*)(owner.image + SearchStampsRva);
                if (routeTiles == null) routeStamps.AsSpan().CopyTo(new Span<short>(stamps, TileCount));
                else for (int i = 0; i < routeTiles.Length; i++) stamps[routeTiles[i]] = routeStamps[i];
            }
        }
    }
}
