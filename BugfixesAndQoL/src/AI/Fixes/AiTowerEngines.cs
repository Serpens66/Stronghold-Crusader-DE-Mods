using System;
using System.Runtime.InteropServices;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Post = SHCDESE.Interop.Enums.AIDefensivePositionClass;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiCastleLogistics
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void DefensePass(IntPtr profiles, int player);
        private static DefensePass evaluate;
        private static volatile bool engineAgreed, engineActive;
        private const int BaseSlots = 5;

        private static void PrepareEngines(ReadOnlySpan<byte> image, ulong address)
        {
            const int entry = 0x29B40;
            byte[] prologue = { 0x89,0x54,0x24,0x10,0x4C,0x8B,0xDC,0x49,0x89,0x4B,0x08,0x55,0x41,0x56,0x48,0x81,0xEC,0xA8,0,0,0 };
            if (!image.Slice(entry, prologue.Length).SequenceEqual(prologue) ||
                !image.Slice(0x2AEE4, 5).SequenceEqual(new byte[] { 0xE8,0x57,0xEC,0xFF,0xFF }) ||
                Marshal.OffsetOf(typeof(GamePlayerResources), nameof(GamePlayerResources.N00006C09)).ToInt32() != 0x368C ||
                sizeof(InternalAIC) != 0x5E4)
            {
                log.LogError("AI tower engines unavailable: defense pass, caller or resource layout changed.");
                return;
            }
            evaluate = Marshal.GetDelegateForFunctionPointer<DefensePass>((IntPtr)(address + entry));
        }

        // Native 2C050 takes the first free engineers in ID order, even on another
        // disconnected roof. Prefer a complete local crew before trying that pass.
        private static bool LocalCrew(int player, int roof, int device, uint identity, int end)
        {
            if (!APIShared.UnitAccess.TryGetById(device, out GameUnit* machine, out _) ||
                machine->r_GlobalId != identity || machine->r_IsMannedByEngineer >= 2) return true;
            int need = 2 - machine->r_IsMannedByEngineer;
            var map = GameTileManagerAPI.Instance;
            var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            Span<int> crew = stackalloc int[2];
            int found = 0;
            for (int id = 1; id < end; id++)
            {
                ref var e = ref units[id-1];
                if (e.r_UnitChimp != eChimps.CHIMP_TYPE_ENGINEER || e.r_ControllableForPlayerId != player ||
                    !APIShared.UnitAccess.IsReallyAlive(in e)) continue;
                if (e.r_AI_LastIssuedTribeCommand == (ushort)TribeAICommand.ManSiegeEquipment &&
                    e.r_AI_ContextTargetUnitId == device && (e.r_AIState == 101 || e.r_AIState == 109)) return true;
                if (found >= need || e.r_TribeId != 0 || e.r_AITribeRole != 0 || e.r_AIObjectiveState != 0 ||
                    e.N00006BC0 != 0 || e.r_IsKilledByProjectile != 0 ||
                    (e.r_AIState != 1 && e.r_AIState != 2 && e.r_AIState != 105) ||
                    !map.IsTileInsideMapBounds(e.r_CurrentTilePositionX, e.r_CurrentTilePositionY) ||
                    map.GetTileBuildingId(map.GetTileId(e.r_CurrentTilePositionX, e.r_CurrentTilePositionY)) != roof) continue;
                crew[found++] = id;
            }
            if (found < need) return false;
            var tribes = GameTribeManagerAPI.Instance;
            int group = (int)tribes.Create(player);
            if (group <= 0 || !tribes.TryGetTribeById(group, out GameTribe* g) || g->r_PlayerIdOwner != player ||
                g->r_UnitsInGroup != 0) return true;
            uint uid = g->r_GlobalId;
            try
            {
                for (int j = 0; j < need; j++)
                    if (!tribes.AssignUnit(group, crew[j])) return true;
                if (machine->r_GlobalId == identity)
                    tribes.ManSiegeEquipmentEx(group, device, unchecked((int)identity));
            }
            finally
            {
                if (g->r_GlobalId == uid && g->r_AliveState == AliveState.IsAlive)
                {
                    for (int j = 0; j < need; j++)
                        if (units[crew[j]-1].r_TribeId == group) tribes.UnassignUnit(group, crew[j]);
                    if (g->r_GlobalId == uid && g->r_AliveState == AliveState.IsAlive && g->r_UnitsInGroup == 0)
                        tribes.DeleteTribeSafe(group);
                }
            }
            return true;
        }

        // Ten staggered candidates per player. World time, the saved defense plan
        // and live units are the only state, including after loading or resync.
        private static void ExtraEngine(int tick)
        {
            int p = 1 + tick % Players;
            var pm = GamePlayerManagerAPI.Instance;
            if (!IsAi(p) || !pm.TryGetPlayerResourcesById(p, out GamePlayerResources* r) ||
                r->r_EngineersGuildId == 0 || r->N0000535B == 0 || r->r_AILastStandPhase != 0) return;
            int id = (int)r->r_AILordMinusOne;
            var profiles = GameAIManagerAPI.Instance.GetAICArray();
            if (id <= 0 || id > profiles.Length) return;
            int turn = tick / Players;
            var kind = (turn & 1) == 0 ? Post.Mangonel : Post.Ballista;
            int slot = BaseSlots + turn / 2 % BaseSlots;
            var counts = pm.GetAIDefensivePositionCounts(p);
            var tiles = pm.GetAIDefensivePositionTileIds(p, kind);
            int count = counts[(int)kind];
            if (count <= slot || count > tiles.Length) return;
            int tile = (int)tiles[slot];
            var map = GameTileManagerAPI.Instance;
            if (tile <= 0 || !map.IsValidTileId(tile) || !map.HasTilePropertyFlag(tile, TilePropertyFlag.IsElevated)) return;
            int roof = map.GetTileBuildingId(tile);
            if (roof == 0 || !APIShared.BuildingAccess.TryGetById(roof, out GameBuilding* b, out _) ||
                b->r_PlayerIdOwner != p || b->r_AliveState != AliveState.IsAlive || b->r_CurrentHealth <= 0 ||
                (b->r_BuildingType != eStructs.STRUCT_TOWER4 && b->r_BuildingType != eStructs.STRUCT_TOWER5)) return;

            // An earlier position owns the whole roof, even if its device has not arrived yet.
            for (var k = Post.Mangonel; k <= Post.Ballista; k++)
            {
                var other = pm.GetAIDefensivePositionTileIds(p, k);
                int n = counts[(int)k];
                if ((uint)n > other.Length) return;
                for (int j = 0; j < n; j++)
                {
                    if (j >= BaseSlots && (k > kind || k == kind && j >= slot)) break;
                    int t = (int)other[j];
                    if (t > 0 && map.IsValidTileId(t) && map.GetTileBuildingId(t) == roof) return;
                }
            }

            var expected = kind == Post.Mangonel ? eChimps.CHIMP_TYPE_MANGONEL : eChimps.CHIMP_TYPE_BALLISTA;
            var manager = GameUnitManagerAPI.Instance;
            var units = manager.GetUnitsAsSpan();
            long next = manager.GetUnitManager().Pointer->r_NextUnitId;
            if (next < 1 || next > units.Length + 1) return;
            int present = 0, owned = 0;
            uint uid = 0;
            for (int i = 0; i < next - 1; i++)
            {
                ref var u = ref units[i]; // span starts with unit 1
                if (!APIShared.UnitAccess.IsReallyAlive(in u) ||
                    (u.r_UnitChimp != eChimps.CHIMP_TYPE_MANGONEL && u.r_UnitChimp != eChimps.CHIMP_TYPE_BALLISTA)) continue;
                bool ours = u.r_ControllableForPlayerId == p && u.r_UnitChimp == expected;
                if (ours) owned++;
                // Fixed engines can be centered elsewhere on the roof. Use their
                // physical coordinates, not the movement path's cached tile.
                if (!map.IsTileInsideMapBounds(u.r_CurrentTilePositionX, u.r_CurrentTilePositionY)) continue;
                int t = map.GetTileId(u.r_CurrentTilePositionX, u.r_CurrentTilePositionY);
                if (map.GetTileBuildingId(t) != roof) continue;
                if (!ours || present != 0) return;
                present = i + 1;
                uid = u.r_GlobalId;
            }

            if (present != 0 && LocalCrew(p, roof, present, uid, (int)next)) return;
            int delay = Math.Max(1, profiles.GetValuePointer(id - 1)->buy_defense_machines_delay);
            // Use periodic purchase windows instead of persisting an extra private timer.
            // Revisit existing engines less often to allow crew orders to complete.
            if (present == 0 ? owned >= count || turn / 10 % delay != 0 : turn / 10 % 40 != 0) return;
            if (present == 0)
            {
                // Native defense price table 0x2CEF00 uses cost rows 86/87, also named
                // destroyed towers in eStructs. A positive AIC adjustment is not credit.
                var costRow = kind == Post.Mangonel ? eStructs.STRUCT_TOWER1_DESTROYED : eStructs.STRUCT_TOWER2_DESTROYED;
                int gold = GameBuildingManagerAPI.Instance.GetGoldCost(costRow);
                if (gold < 0 || r->r_TotalGoodsGold < gold) return;
            }
            var row = new Span<uint>(&r->N00006C09 + ((int)kind - (int)Post.Mangonel) * BaseSlots * 5, 5);
            Span<uint> backup = stackalloc uint[5];
            row.CopyTo(backup);
            var active = counts.Slice((int)Post.Mangonel, 4);
            Span<int> saved = stackalloc int[4];
            active.CopyTo(saved);
            uint original = tiles[0];
            try
            {
                active.Clear();
                counts[(int)kind] = 1;
                tiles[0] = (uint)tile;
                row.Clear();
                row[0] = (uint)present;
                row[1] = uid;
                row[2] = present == 0 ? (uint)(delay - 1) : 0;
                evaluate((IntPtr)profiles.GetValuePointer(0), p);
            }
            finally
            {
                backup.CopyTo(row);
                tiles[0] = original;
                saved.CopyTo(active);
            }
        }
    }
}
