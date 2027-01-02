using System;
using System.Collections.Generic;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Context;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;
using Unit = SHCDESE.Interop.eChimps;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiCastleLogistics
    {
        private static readonly HookHandle<X64InlineHook> campaign = new HookHandle<X64InlineHook>();
        private static readonly HookHandle<X64InlineHook> rally = new HookHandle<X64InlineHook>();
        private const int PlayerStride = 0x583C;

        private static bool AddCampaignHooks(ScanRegion region, ulong image)
        {
            byte[] orders = { 0x42,0x89,0xBC,0x28,0xA4,0xD9,0x79,3,0x42,0x89,0xBC,0x28,0xA8,0xD9,0x79,3 };
            byte[] candidates = { 0x8B,0x9C,0x24,0x88,0,0,0,0x48,0x8B,0xB4,0x24,0x90,0,0,0 };
            const int choice = 0x2F9F4, rank = 0x3BE53;
            if (!string.Equals(Shared.DebugLogHelper.InstalledNativeSha256(), "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2",StringComparison.OrdinalIgnoreCase) ||
                !region.Span.Slice(choice, orders.Length).SequenceEqual(orders) ||
                !region.Span.Slice(rank, candidates.Length).SequenceEqual(candidates))
            {
                log.LogError("Foreign patch at AI target choice 0x2F9F4 or rally scoring 0x3BE53.");
                return false;
            }
            Shared.NativePatchGuard.RequireUnpatched(image + choice, orders.Length, "Campaign choice", "ai-siege-coordination");
            Shared.NativePatchGuard.RequireUnpatched(image + rank, candidates.Length, "Rally selection", "ai-siege-coordination");
            BugfixesHookInfrastructure.AddContextHook(siegeTransaction,campaign,image+choice,ChooseCampaign,
                X64SmartCPUContextRegs.All,orders.Length,placement: OverwrittenInstructionPlacement.Suppress);
            BugfixesHookInfrastructure.AddContextHook(siegeTransaction,rally,image+rank,RankCamp,
                X64SmartCPUContextRegs.All,candidates.Length);
            return true;
        }

        private static bool LiveLord(int player, int enemy, out GamePlayerResources* victim)
        {
            victim = null;
            var pm = GamePlayerManagerAPI.Instance;
            return enemy >= 1 && enemy <= Players && enemy != player && !pm.IsPlayerAlliedTo(player,enemy) &&
                pm.TryGetPlayerResourcesById(enemy,out victim) && victim->r_WinLossState != WinLossState.Loss &&
                APIShared.UnitAccess.TryGetById((int)victim->r_LordUnitId,out GameUnit* lord,out _) &&
                lord->r_GlobalId == victim->r_LordUnitGlobalId && APIShared.UnitAccess.IsReallyAlive(in *lord);
        }

        // Only the normal automatic selection reaches these two stores. Reproduce both even
        // on callback failure. Raid choice remains independent of the current expedition.
        private static void ChooseCampaign(NativePointer<X64SmartCPUContext> context)
        {
            var c = context.Pointer;
            var p = (GamePlayerResources*)(c->RAX + c->R13 + 0x379ADD0);
            uint proposed = (uint)c->RDI, target = proposed;
            try
            {
                int player = (int)(c->R13 / PlayerStride);
                if (SiegeEnabled && IsAi(player) && p->r_AIAllyOrderMode == 0 && p->r_AILastStandPhase == 0 &&
                    p->r_AISiegeState >= 2 && p->r_AISiegeState <= 6 &&
                    LiveLord(player,(int)p->r_SiegeAttackTargetPlayerId,out _))
                    target = p->r_SiegeAttackTargetPlayerId;
            }
            finally
            {
                p->N00004FF3 = proposed;
                p->r_SiegeAttackTargetPlayerId = target;
            }
        }

        // The game has already scored its reachable tiles. Keep the original ranking when
        // all choices are threatened. No changes to the path map or the chosen camp afterwards.
        private static void RankCamp(NativePointer<X64SmartCPUContext> context)
        {
            if (!SiegeEnabled) return;
            var c = context.Pointer;
            int player = (int)(c->R13 / PlayerStride), n = (int)c->RCX;
            if (n < 2 || n > 1000 || !IsAi(player)) return;
            int enemy = Enemy(player,out _);
            if (!LiveLord(player,enemy,out _)) return;
            var map = GameTileManagerAPI.Instance;
            var um = GameUnitManagerAPI.Instance;
            Span<int> xs = stackalloc int[128], ys = stackalloc int[128], ranges = stackalloc int[128];
            int threats = 0;
            foreach (ref var u in um.GetUnitsAsSpan())
            {
                if (u.r_ControllableForPlayerId != enemy || !APIShared.UnitAccess.IsReallyAlive(in u)) continue;
                Unit kind = u.r_UnitChimp;
                if (kind != Unit.CHIMP_TYPE_ARCHER && kind != Unit.CHIMP_TYPE_XBOWMAN && kind != Unit.CHIMP_TYPE_ARAB_BOW) continue;
                int x = u.r_CurrentTilePositionX, y = u.r_CurrentTilePositionY;
                if (!map.IsTileInsideMapBounds(x,y) || !map.HasTilePropertyFlag(map.GetTileId(x,y),TilePropertyFlag.IsElevated)) continue;
                if (threats == xs.Length) return;
                xs[threats] = x;
                ys[threats] = y;
                ranges[threats++] = um.GetUnitAttackRange(kind) + 6;
            }
            if (threats == 0) return;
            int* rows = (int*)c->RDI;
            int best = int.MaxValue, winner = -1;
            for (int i = 0; i < n; i++)
            {
                int tile = rows[2*i], score = rows[2*i+1];
                if (score >= best || !map.IsValidTileId(tile)) continue;
                int y = map.MapColumnLookupTable[tile];
                if ((uint)y >= GameTileManagerAPI.MAX_HEIGHT) continue;
                int x = map.GetTileXFromTileIdAndY(tile,y);
                if (!map.IsTileInsideMapBounds(x,y) || !map.IsTileWalkableAndUnoccupied(tile)) continue;
                int j = 0;
                while (j < threats && RangeDistance(x-xs[j],y-ys[j]) > ranges[j]) j++;
                if (j != threats) continue;
                best = score;
                winner = i;
            }
            if (winner >= 0) rows[2*winner+1] = -1;
        }

        private static readonly List<int> assaultMembers = new List<int>(64);
        private static bool AssaultIdle(int player, int id, bool ladder)
        {
            assaultMembers.Clear();
            if (!GameTribeManagerAPI.Instance.GetUnits(id,assaultMembers) || assaultMembers.Count == 0) return false;
            foreach (int member in assaultMembers)
            {
                if (!APIShared.UnitAccess.TryGetById(member,out GameUnit* u,out _) ||
                    u->r_ControllableForPlayerId != player || u->r_TribeId != id || !APIShared.UnitAccess.IsReallyAlive(in *u) ||
                    u->r_AIState > 2 || u->r_AttackingUnitId != 0 || (u->r_PathPlanStateBitFlags & 2) != 0) return false;
                var kind = u->r_UnitChimp;
                if (ladder ? kind != Unit.CHIMP_TYPE_LADDERMAN :
                    kind != Unit.CHIMP_TYPE_SPEARMAN && kind != Unit.CHIMP_TYPE_PIKEMAN && kind != Unit.CHIMP_TYPE_MACEMAN &&
                    kind != Unit.CHIMP_TYPE_SWORDSMAN && kind != Unit.CHIMP_TYPE_ARAB_SWORDSMAN) return false;
            }
            return true;
        }

        private static bool NearGround(int x,int y,int area)
        {
            var map = GameTileManagerAPI.Instance;
            if (!map.IsTileInsideMapBounds(x,y)) return false;
            int t = map.GetTileId(x,y);
            return map.IsTileWalkableAndUnoccupied(t) && GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(t) == area;
        }

        private static readonly List<int> ladderCarriers = new List<int>();

        // The global component query cannot see all installed ladders. Check the actual
        // troop and direction, and never divert a group onto an isolated parapet.
        private static bool TryStormLadder(int player,int enemy,int id,int x,int y,int area,int inside)
        {
            var groups = GameTribeManagerAPI.Instance;
            if (!groups.TryGetAITribeStorageRole(player,Role.SiegeLaddermen,out ushort team,out uint serial) ||
                !groups.TryResolveAITribeStorageRole(player,Role.SiegeLaddermen,out GameTribe* tribe) ||
                tribe->r_GlobalId != serial || tribe->r_PlayerIdOwner != player) return false;
            ladderCarriers.Clear();
            if (!groups.GetUnits(team,ladderCarriers)) return false;
            var map = GameTileManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            const int limit = 40;
            int best = limit+1;
            APIShared.Pathfinding.LadderGeometry chosen = default;
            foreach (int carrier in ladderCarriers)
            {
                if (!APIShared.UnitAccess.TryGetById(carrier,out GameUnit* u,out _) ||
                    u->r_TribeId != team || !APIShared.UnitAccess.IsReallyAlive(in *u) ||
                    !APIShared.Pathfinding.LadderGeometry.TryReadInstalled(carrier,u->r_GlobalId,out var ladder) ||
                    ladder.Owner != player || ladder.FootComponent != area || ladder.CrestComponent <= 0 ||
                    (map.GetTilePlayerOwnerId(ladder.Crest)&7)+1 != enemy) continue;
                var foot = ladder.FootPosition;
                int distance = RangeDistance(x-foot.X,y-foot.Y);
                if (distance >= best || !path.ArePathComponentsConnected(player,ladder.CrestComponent,inside)) continue;
                best = distance;
                chosen = ladder;
            }
            if (best > limit) return false;
            foreach (int member in assaultMembers)
            {
                if (!APIShared.UnitAccess.TryGetById(member,out GameUnit* m,out _) ||
                    path.GetPathComponentId(m->r_CurrentTilePositionX,m->r_CurrentTilePositionY) != area ||
                    !chosen.TryGetLeg(player,m->r_GlobalId,m->r_UnitChimp,area,chosen.CrestComponent,
                        out int entry,out _) || entry != chosen.Foot) return false;
            }
            var target = chosen.CrestPosition;
            return groups.IssueMoveHereCommand(id,target.X,target.Y);
        }

        // Storm groups only. Leave shock troops, engineers, escorts, reserves and retreat to
        // their original owners. The synchronized AIC determines the weight of softer targets.
        private static void Storm(int player,int round)
        {
            int enemy = Enemy(player,out _);
            var pm = GamePlayerManagerAPI.Instance;
            if (enemy == 0 || !pm.TryGetPlayerResourcesById(player,out GamePlayerResources* p) ||
                (p->r_AISiegeState != 5 && p->r_AISiegeState != 6) || p->r_AIAllyOrderMode == 2 ||
                !LiveLord(player,enemy,out GamePlayerResources* victim)) return;
            var profiles = GameAIManagerAPI.Instance.GetAICArray();
            int idx = (int)p->r_AILordMinusOne-1;
            if ((uint)idx >= profiles.Length) return;
            var ai = profiles.GetValuePointer(idx);
            int soft = ai->siege_wall_amount > ai->siege_storm_amount ? 1 : 2;
            var tribes = GameTribeManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            var door = pm.GetPlayerKeepDoorPosition(enemy);
            if (!path.TryGetPathComponentId(door.X,door.Y,out ushort inside) || inside == 0) return;
            for (int i = 0; i < 11; i++)
            {
                bool ladder = i == 10;
                Role role = ladder ? Role.SiegeLaddermen : i < 2 ? (Role)((int)Role.SiegeStorm1+i) : (Role)((int)Role.SiegeWall0+i-2);
                if (!tribes.TryGetAITribeStorageRole(player,role,out ushort id,out uint uid) ||
                    !tribes.TryResolveAITribeStorageRole(player,role,out GameTribe* g) || g->r_GlobalId != uid ||
                    g->r_PlayerIdOwner != player || g->r_FollowTargetTribeId != 0 || g->r_AttackTargetUnitId != 0 ||
                    g->r_CurrentPatrolPoints != 0 || !APIShared.UnitAccess.TryGetById(g->r_LeaderUnitId,out GameUnit* lead,out _) ||
                    lead->r_TribeId != id || !AssaultIdle(player,id,ladder)) continue;
                int x = lead->r_CurrentTilePositionX, y = lead->r_CurrentTilePositionY;
                if (!path.TryGetPathComponentId(x,y,out ushort area) || area == 0) continue;
                if (path.ArePathComponentsConnected(player,area,inside))
                {
                    if (!ladder) tribes.AttackUnit(id,(int)victim->r_LordUnitId);
                    continue;
                }
                if (i < 2 && assaultMembers.Count == g->r_UnitsInGroup &&
                    TryStormLadder(player,enemy,id,x,y,area,inside)) continue;
                int phase = (round+i) % (6+soft);
                RetryTarget(id,enemy,x,y,area,ladder,phase < 4 ? 0 : phase < 6 ? 1 : 2);
            }
        }

        private static void RetryTarget(int id,int enemy,int x,int y,int area,bool ladder,int preferred)
        {
            var map = GameTileManagerAPI.Instance;
            var tribes = GameTribeManagerAPI.Instance;
            int wall = 0;
            for (int r = 1; r <= 40 && wall == 0; r++)
            for (int a = -r; a <= r && wall == 0; a++)
            for (int b = -r; b <= r; b += Math.Abs(a) == r ? 1 : 2*r)
            {
                int tx = x+a, ty = y+b;
                if (!map.IsTileInsideMapBounds(tx,ty)) continue;
                int t = map.GetTileId(tx,ty);
                if (!map.HasTilePropertyFlag(t,TilePropertyFlag.IsWall) || map.GetTileBuildingId(t) != 0 ||
                    (map.GetTilePlayerOwnerId(t)&7)+1 != enemy || map.HasTilePropertyFlag(t,TilePropertyFlag.IsStairs) ||
                    (ladder && map.HasTilePropertyFlag(t,TilePropertyFlag.IsLowWall))) continue;
                if (NearGround(tx-1,ty,area) || NearGround(tx+1,ty,area) || NearGround(tx,ty-1,area) || NearGround(tx,ty+1,area))
                { wall = t; break; }
            }
            if (ladder)
            {
                if (wall != 0) tribes.AttachLadderToWall(id,wall);
                return;
            }
            if (preferred != 0 || wall == 0)
            {
                int target = 0, best = int.MaxValue;
                var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                for (int i = 0; i < buildings.Length; i++)
                {
                    ref var v = ref buildings[i];
                    if (v.r_PlayerIdOwner != enemy || v.r_AliveState != AliveState.IsAlive || v.r_CurrentHealth <= 0) continue;
                    int bx = v.r_TilePositionXBegin, by = v.r_TilePositionYBegin, size = (int)v.r_OccupyTileGridSize;
                    int d = RangeDistance(x-bx,y-by);
                    if (d > 48 || size < 1 || size > 32) continue;
                    int score = d + (Priority(v.r_BuildingType) > 0 == (preferred == 1) ? 0 : 64);
                    if (score >= best || (score >= 64 && wall != 0)) continue;
                    for (int j = 0; j < size; j++)
                        if (NearGround(bx-1,by+j,area) || NearGround(bx+size,by+j,area) ||
                            NearGround(bx+j,by-1,area) || NearGround(bx+j,by+size,area))
                        { target = i+1; best = score; break; }
                }
                if (target > 0) { tribes.AttackBuilding(id,target); return; }
            }
            if (wall != 0) tribes.AttackWall(id,wall);
        }
    }
}
