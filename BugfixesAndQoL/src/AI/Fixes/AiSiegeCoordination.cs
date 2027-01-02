using System;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Context;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;
using Unit = SHCDESE.Interop.eChimps;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiCastleLogistics
    {
        private const ushort HarassmentEngine = 21; // Native unit role, not a tribe storage slot
        private static volatile bool siegeReady, siegeAgreed, siegeActive;
        private static readonly HookHandle<X64InlineHook> aim = new HookHandle<X64InlineHook>();
        private static HookTransaction siegeTransaction;
        private static int* searchResult;
        private static bool SiegeEnabled => siegeReady && siegeActive && settings.EnableMod && settings.AiSiegeCoordination;

        private static void PrepareSiege(ScanRegion region, ulong libraryBase)
        {
            // 18FC00, just after the default search. Explicit orders and the ammo check precede this site.
            const int site = 0x18FEFB;
            byte[] fingerprint = { 0x44,0x39,0x25,0x92,0xD7,0xF1,0x05,0x0F,0xBE,0x83,0x67,0x0A,0,0 };
            if (!region.Span.Slice(site, fingerprint.Length).SequenceEqual(fingerprint))
            {
                log.LogError("Foreign patch at siege search return 0x18FEFB. AI siege coordination disabled.");
                return;
            }
            searchResult = (int*)(libraryBase + 0x60AD68C);
            siegeTransaction = BugfixesHookInfrastructure.CreateOwnedTransaction(region);
            if (!AddCampaignHooks(region,libraryBase)) return;
            BugfixesHookInfrastructure.AddContextHook(siegeTransaction, aim, checked(libraryBase + site), Aim,
                registers: X64SmartCPUContextRegs.All, hookSize: fingerprint.Length,
                errorMode: CallbackErrorMode.LogAndContinue, placement: OverwrittenInstructionPlacement.AfterCallback);
            var result = Shared.NativePatchGuard.Commit(siegeTransaction, "AI siege coordination");
            siegeReady = result.IsCompleteSuccess && aim.Success && campaign.Success && rally.Success;
            if (!siegeReady) log.LogError("AI siege coordination unavailable: " + result);
        }

        private static int Enemy(int player, out bool assault)
        {
            assault = false;
            var pm = GamePlayerManagerAPI.Instance;
            if (!IsAi(player) || !pm.TryGetPlayerResourcesById(player, out GamePlayerResources* r) ||
                r->r_AILastStandPhase != 0) return 0;
            assault = r->r_AISiegeState == 3 || r->r_AISiegeState == 4;
            int enemy = (int)r->r_SiegeAttackTargetPlayerId;
            return enemy >= 1 && enemy <= Players && enemy != player && !pm.IsPlayerAlliedTo(player, enemy)
                ? enemy : 0;
        }

        private static int Reach(GameUnit* u)
        {
            if (u->r_IsMannedByEngineer != (u->r_UnitChimp == Unit.CHIMP_TYPE_TREBUCHET ? 3 : 2) || u->r_IsKilledByProjectile != 0 ||
                !APIShared.UnitAccess.IsReallyAlive(in *u)) return 0;
            ProjectileType shot;
            int limit;
            switch (u->r_UnitChimp)
            {
                case Unit.CHIMP_TYPE_CATAPULT: shot = ProjectileType.CatapultRocks; limit = 73; break;
                case Unit.CHIMP_TYPE_TREBUCHET: shot = ProjectileType.TrebutchetRocks; limit = 83; break;
                case Unit.CHIMP_TYPE_ARAB_BALLISTA: shot = ProjectileType.ArabBallistaBolt; limit = 52; break;
                default: return 0;
            }
            if (shot != ProjectileType.ArabBallistaBolt && (short)(u->r_StoneAmmoLeft | u->r_StoneAmmoStacksLeft << 8) <= 0)
                return 0;
            int actual = GameProjectileManagerAPI.Instance.GetAttackRangeTiles(shot);
            return actual > 2 ? Math.Min(actual - 2, limit) : 0;
        }

        private static int RangeDistance(int x, int y)
        {
            x = Math.Abs(x);
            y = Math.Abs(y);
            int hi = Math.Max(x, y), lo = Math.Min(x, y);
            return hi == 0 ? 0 : hi + lo * 2 / 5 * lo / hi;
        }

        // Rendezvous selection preserves every surviving winner when another roof disappears.
        private static uint Affinity(uint engine, uint building)
        {
            unchecked
            {
                uint value = engine * 0x9E3779B9u ^ building;
                value = (value ^ (value >> 16)) * 0x7FEB352Du;
                value = (value ^ (value >> 15)) * 0x846CA68Bu;
                return value ^ (value >> 16);
            }
        }

        private static int Priority(eStructs type)
        {
            switch (type)
            {
                case eStructs.STRUCT_TOWER4: case eStructs.STRUCT_TOWER5: return 3;
                case eStructs.STRUCT_GATE_MAIN: case eStructs.STRUCT_GATEHOUSE: return 2;
                case eStructs.STRUCT_TOWER1: case eStructs.STRUCT_TOWER2: case eStructs.STRUCT_TOWER3: return 1;
                default: return 0;
            }
        }

        // Stable unit identity spreads shots across equally important targets. Recompute from the
        // live building footprint at search time, including after destruction or slot reuse.
        private static bool SelectFort(int enemy, int x, int y, int range, uint seed, out int tx, out int ty)
        {
            tx = ty = 0;
            var map = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            int best = 0;
            uint score = 0;
            for (int i = 0; i < buildings.Length; i++)
            {
                ref var b = ref buildings[i];
                if (b.r_PlayerIdOwner != enemy || b.r_AliveState != AliveState.IsAlive || b.r_CurrentHealth <= 0) continue;
                int priority = Priority(b.r_BuildingType);
                if (priority == 0 || priority < best) continue;
                int half = (int)b.r_OccupyTileGridSize / 2;
                int cx = b.r_TilePositionXBegin + half, cy = b.r_TilePositionYBegin + half;
                int distance = RangeDistance(cx - x, cy - y);
                if (distance > range || !map.IsTileInsideMapBounds(cx, cy) ||
                    map.GetTileBuildingId(map.GetTileId(cx, cy)) != i + 1) continue;
                uint candidate = range == int.MaxValue ? uint.MaxValue - (uint)distance : Affinity(seed, b.r_GlobalId);
                if (priority > best || candidate > score)
                {
                    score = candidate;
                    best = priority;
                    tx = cx;
                    ty = cy;
                }
            }
            return best > 0;
        }

        private static void Aim(NativePointer<X64SmartCPUContext> context)
        {
            if (!SiegeEnabled) return;
            var u = (GameUnit*)(context.Pointer->RBX + 0x65C);
            int range = Reach(u);
            if (range == 0) return;
            int enemy = Enemy(u->r_ControllableForPlayerId, out bool assault);
            if (enemy == 0 || (!assault && u->r_AITribeRole != HarassmentEngine) ||
                !SelectFort(enemy, u->r_CurrentTilePositionX, u->r_CurrentTilePositionY,
                    range, u->r_GlobalId, out int x, out int y)) return;
            int tile = GameTileManagerAPI.Instance.GetTileId(x, y);
            searchResult[0] = x;
            searchResult[1] = y;
            searchResult[2] = tile;
        }

        private static bool Destination(int x, int y, int dx, int dy, out int tx, out int ty)
        {
            tx = ty = 0;
            var map = GameTileManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            if (!map.IsTileInsideMapBounds(x, y)) return false;
            int component = path.GetPathComponentIdByTileId(map.GetTileId(x, y));
            if (component == 0) return false;
            for (int radius = 0; radius <= 4; radius++)
            for (int a = -radius; a <= radius; a++)
            for (int b = -radius; b <= radius; b++)
            {
                if (Math.Max(Math.Abs(a), Math.Abs(b)) != radius || !map.IsTileInsideMapBounds(dx+a, dy+b)) continue;
                int tile = map.GetTileId(dx+a, dy+b);
                if (!map.IsTileWalkableAndUnoccupied(tile) || path.GetPathComponentIdByTileId(tile) != component) continue;
                tx = dx+a;
                ty = dy+b;
                return true;
            }
            return false;
        }

        // One player per four ticks. A shared approach vector keeps the battery on one flank.
        // Small batteries have a periodic departure window instead of an unsaved wait timer.
        private static void Coordinate(int player, int tick)
        {
            int enemy = Enemy(player, out bool assault);
            if (enemy == 0) return;
            var um = GameUnitManagerAPI.Instance;
            var units = um.GetUnitsAsSpan();
            long end = um.GetUnitManager().Pointer->r_NextUnitId;
            if (end < 1 || end > units.Length + 1) return;
            int n = 0, ax = 0, ay = 0, range = 73;
            Span<int> battery = stackalloc int[32];
            for (int id = 1; id < end && n < battery.Length; id++)
            {
                ref var u = ref units[id-1];
                if (u.r_ControllableForPlayerId != player ||
                    (u.r_AITribeRole != HarassmentEngine && (!assault || (byte)u.r_AISiegeEngineRelatedMaybe != 3))) continue;
                int reach;
                fixed (GameUnit* ptr = &u) reach = Reach(ptr);
                if (reach <= 8) continue;
                battery[n++] = id;
                if (n == 1) { ax = u.r_CurrentTilePositionX; ay = u.r_CurrentTilePositionY; }
                range = Math.Min(range, reach);
            }
            if (n == 0)
            {
                if (!assault) return;
                foreach (ref var b in GameBuildingManagerAPI.Instance.GetBuildingsAsSpan())
                {
                    if (!Owned(ref b, player, eStructs.STRUCT_SIEGE_TENT_CATAPULT) &&
                        !Owned(ref b, player, eStructs.STRUCT_SIEGE_TENT_TREBUCHET) &&
                        !Owned(ref b, player, eStructs.STRUCT_SIEGE_TENT_ARAB_BALLISTA)) continue;
                    ax = b.r_TilePositionXBegin;
                    ay = b.r_TilePositionYBegin;
                    break;
                }
                if (ax == 0) return;
            }
            if (!SelectFort(enemy, ax, ay, int.MaxValue, (uint)player, out int x, out int y)) return;
            int dx = x-ax, dy = y-ay, distance = RangeDistance(dx, dy);
            if (distance == 0) return;
            if (assault && tick / 32 % 3 == 0)
            {
                Escort(player, Role.SiegeReserve0, ax, ay, dx, dy, distance);
                Escort(player, Role.SiegeReserve1, ax, ay, dx, dy, distance);
            }
            if (distance <= range || (n < 3 && tick / 32 % 25 != 0)) return;
            for (int i = 0; i < n; i++)
            {
                int id = battery[i];
                if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* u, out _) ||
                    u->r_UnitChimp == Unit.CHIMP_TYPE_TREBUCHET || u->r_AITribeRole != HarassmentEngine ||
                    (u->r_AIState != 0 && u->r_AIState != 9) || (u->r_PathPlanStateBitFlags & 2) != 0 ||
                    u->r_AI_LastIssuedTribeCommand == (ushort)TribeAICommand.AttackBuilding) continue;
                int offset = (i+1)/2 * (i%2 == 0 ? 2 : -2);
                int tx = x - (dx*(range-8) + dy*offset)/distance;
                int ty = y - (dy*(range-8) - dx*offset)/distance;
                if (!Destination(u->r_CurrentTilePositionX, u->r_CurrentTilePositionY, tx, ty, out int gx, out int gy)) continue;
                if (SHCDESE.Detours.BulkUnitDetours.c_game_unit_issueorder_movehere_hook_impl(
                    um.GetUnitManager(), id, gx, gy, 0) != 0) u->r_AIState = 1;
            }
        }

        private static void Escort(int player, Role role, int x, int y, int dx, int dy, int distance)
        {
            var tribes = GameTribeManagerAPI.Instance;
            if (!tribes.TryGetAITribeStorageRole(player, role, out ushort id, out uint uid) ||
                !tribes.TryResolveAITribeStorageRole(player, role, out GameTribe* g) ||
                g->r_GlobalId != uid || g->r_PlayerIdOwner != player || g->r_AttackTargetUnitId != 0 ||
                g->r_FollowTargetTribeId != 0 || !APIShared.UnitAccess.TryGetById(g->r_LeaderUnitId, out GameUnit* lead, out _) ||
                lead->r_TribeId != id || lead->r_ControllableForPlayerId != player ||
                !APIShared.UnitAccess.IsReallyAlive(in *lead)) return;
            bool ranged = lead->r_UnitChimp == Unit.CHIMP_TYPE_ARCHER || lead->r_UnitChimp == Unit.CHIMP_TYPE_XBOWMAN ||
                lead->r_UnitChimp == Unit.CHIMP_TYPE_ARAB_BOW;
            int f = Math.Min(5, distance/2) * (ranged ? -1 : 1);
            int side = role == Role.SiegeReserve0 ? 2 : -2;
            int tx = x + (dx*f - dy*side)/distance, ty = y + (dy*f + dx*side)/distance;
            int sx = lead->r_CurrentTilePositionX, sy = lead->r_CurrentTilePositionY;
            // A native reserve order may point at a previous battery position.
            // Keep an approach already bound for this sector, including formation offsets.
            if ((lead->r_PathPlanStateBitFlags & 2) != 0 &&
                RangeDistance(tx-lead->r_TargetTilePositionX, ty-lead->r_TargetTilePositionY) <= 4) return;
            if (RangeDistance(tx-sx, ty-sy) > 3 && Destination(sx, sy, tx, ty, out int gx, out int gy))
                tribes.IssueMoveHereCommand(id, gx, gy, false, 1, TribeMoveType.NoChange);
        }
    }
}
