using System;
using System.Runtime.InteropServices;
using APIShared.Multiplayer;
using BepInEx.Logging;
using RedBird.Core.Memory;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiTents
    {
        private const string Feature = "ai-siege-tents-v1";
        private static volatile bool ready, agreed, active, multiplayer;
        private static IDisposable session;
        private static BugfixesAndQoLViewModel settings;
        private static ManualLogSource log;
        private static IntPtr module;
        private static GameTileManagerAPI Map => GameTileManagerAPI.Instance;
        private static GameUnitManagerAPI Units => GameUnitManagerAPI.Instance;
        private static GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
        private static bool Enabled => active && ready && settings.EnableMod;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Hire(IntPtr units, int type, int guild, int player, int checkOnly);
        private static Hire hire;

        internal static void RegisterAgreement() =>
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, Feature, false,
                () => ready, ok => agreed = ok);

        internal static void Initialize(ManualLogSource logger, BugfixesAndQoLViewModel model,
            ScanRegion image, ulong libraryBase, bool audited)
        {
            if (session != null) return;
            if (!audited) throw new InvalidOperationException("AI tents require the audited game layout.");
            log = logger;
            settings = model;
            module = (IntPtr)checked((long)libraryBase);
            // Use the live game entry including APIShared's variant and Extender price handling.
            hire = Marshal.GetDelegateForFunctionPointer<Hire>(module + 0x1819D0);
            InstallSearch(image);
            session = Shared.GameplaySessionLifecycle.SubscribeStarted(log, s =>
            {
                multiplayer = s.Mode.IsRealMultiplayer;
                active = !multiplayer || agreed;
            }, () => active = false);
            ready = APIShared.Simulation.SimulationTickEvents.TryRegister(
                BugfixesAndQoLPlugin.PluginGuid, Feature, Tick, out string why, 435);
            if (!ready) log.LogError("AI tents unavailable: " + why);
        }

        private static IntPtr Check(ScanRegion image, int rva, byte[] bytes)
        {
            var live = new byte[bytes.Length];
            Marshal.Copy(module + rva, live, 0, bytes.Length);
            if (!image.Span.Slice(rva,bytes.Length).SequenceEqual(bytes) || !live.AsSpan().SequenceEqual(bytes))
                throw new InvalidOperationException($"Foreign patch at AI tent entry 0x{rva:X}");
            return module + rva;
        }

        private static void Fault(Exception ex)
        {
            ready = false;
            log.LogError("AI tents disabled: " + ex);
            if (multiplayer) SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, Feature,
                "tent-runtime", ex.Message);
        }

        private static void Tick(int tick)
        {
            if (!Enabled || tick < 0) return;
            try
            {
                if (settings.AiTentSites && tick % 100 == 37) ReleaseVacantSites();
                if (settings.AiTentCrew && tick % 50 == 25) Reinforce();
            }
            catch (Exception ex) { Fault(ex); }
        }

        // 0xBCE20. Excludes the generic tent, cauldrons and tower weapons.
        private static int Demand(eStructs type)
        {
            switch (type)
            {
                case eStructs.STRUCT_SIEGE_TENT_CATAPULT:
                case eStructs.STRUCT_SIEGE_TENT_ARAB_BALLISTA: return 2;
                case eStructs.STRUCT_SIEGE_TENT_TREBUCHET: return 3;
                case eStructs.STRUCT_SIEGE_TENT_SIEGE_TOWER:
                case eStructs.STRUCT_SIEGE_TENT_BATTERING_RAM: return 4;
                case eStructs.STRUCT_SIEGE_TENT_PORTABLE_SHIELD: return 1;
                default: return 0;
            }
        }

        private static int Component(int x, int y) => Map.IsTileInsideMapBounds(x,y) ?
            GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(Map.GetTileId(x,y)) : 0;

        private static bool Open(int x, int y, int component)
        {
            if (component <= 0 || Component(x,y) != component) return false;
            int id = Map.GetTileId(x,y);
            return Map.GetStructureLayer()[id] == 0 && Map.GetChimpLayer()[id] == 0 &&
                ((uint)Map.GetTilePropertyFlag(id) & 0x4A7014B5u) == 0;
        }

        private static bool Training(ref GameUnit u) =>
            u.r_TransformIntoUnitOfType == eChimps.CHIMP_TYPE_ENGINEER &&
            (u.r_AliveState == AliveState.Unknown ||
                (u.r_AliveState == AliveState.IsAlive && u.r_AIState == 109));

        // Command 15 uses the target identity at raw +6F8, split across GameUnit +9C/+9E.
        // The civilian worker context at +A4 belongs to a different order.
        private static uint TargetGlobal(ref GameUnit u) =>
            u.N0000011A | ((uint)u.N0000011A_2 << 16);

        private static bool Available(ref GameUnit u) =>
            u.r_UnitChimp == eChimps.CHIMP_TYPE_ENGINEER && u.r_AliveState == AliveState.IsAlive &&
            u.r_TribeId == 0 && u.r_IsKilledByProjectile == 0 && u.N0000026E == 0 &&
            (u.r_AIState == 0 || u.r_AIState == 105) && u.r_GlobalId != 0;

        // A fire or interrupted handoff may leave a visible idle engineer in a device slot.
        private static bool Bound(Span<GameUnit> units, int id, uint global)
        {
            for (int i = 0; i < units.Length; i++)
            {
                ref var device = ref units[i];
                if (device.r_AliveState != AliveState.IsAlive) continue;
                if ((device.r_AssignedEngineer1 == id && device.r_AssignedEngineer1GlobalId == global) ||
                    (device.r_AssignedEngineer2 == id && device.r_AssignedEngineer2GlobalId == global) ||
                    (device.r_AssignedEngineer3 == id && device.r_AssignedEngineer3GlobalId == global) ||
                    (device.r_AssignedEngineer4 == id && device.r_AssignedEngineer4GlobalId == global)) return true;
            }
            return false;
        }

        private static void Reinforce()
        {
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            var units = Units.GetUnitsAsSpan();
            int recruited = 0;
            for (int i = 0; i < buildings.Length; i++)
            {
                ref var tent = ref buildings[i];
                int p = tent.r_PlayerIdOwner;
                int gap = Demand(tent.r_BuildingType) - tent.r_TotalCurrentWorkers;
                if (gap <= 0 || tent.r_AliveState != AliveState.IsAlive || tent.r_GlobalId == 0 ||
                    p < 1 || p > 8 || !Players.IsAIPlayer(p) || tent.r_OnFireTicks != 0) continue;
                int x = tent.r_TileAccessPositionX, y = tent.r_TileAccessPositionY;
                if (x == 0 || y == 0 || !Map.IsTileInsideMapBounds(x,y)) continue;
                int pending = 0;
                for (int j = 0; j < units.Length; j++)
                {
                    ref var u = ref units[j];
                    if (u.r_ControllableForPlayerId != p) continue;
                    if (Training(ref u)) pending++;
                    else if (u.r_AliveState == AliveState.IsAlive && u.r_UnitChimp == eChimps.CHIMP_TYPE_ENGINEER &&
                        u.r_AIState == 8 && u.N000000B9_2 == i+1 &&
                        TargetGlobal(ref u) == tent.r_GlobalId) gap--;
                }
                while (gap > 0 && Dispatch(units, p, i+1, tent.r_GlobalId, x, y)) gap--;
                if (gap > 0 && pending == 0 && settings.AiTentRecruit && (recruited & (1 << p)) == 0)
                {
                    recruited |= 1 << p;
                    TryTrain(p, x, y);
                }
            }
        }

        private static bool Approach(int component, int x, int y, out int tx, out int ty)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dy != 0 || dx != 0) && Open(x+dx, y+dy, component))
                { tx = x+dx; ty = y+dy; return true; }
            tx = ty = 0;
            return false;
        }

        private static bool Dispatch(Span<GameUnit> units, int p, int tent, uint global, int x, int y)
        {
            int best = -1, distance = 201, tx = 0, ty = 0;
            for (int j = 0; j < units.Length; j++)
            {
                ref var u = ref units[j];
                if (u.r_ControllableForPlayerId != p || !Available(ref u)) continue;
                int d = Math.Max(Math.Abs(u.r_CurrentTilePositionX-x), Math.Abs(u.r_CurrentTilePositionY-y));
                if (d >= distance || !Approach(Component(u.r_CurrentTilePositionX,u.r_CurrentTilePositionY),
                    x,y,out int ax,out int ay) || Bound(units,j+1,u.r_GlobalId)) continue;
                best = j;
                distance = d;
                tx = ax;
                ty = ay;
            }
            if (best < 0) return false;
            uint identity = units[best].r_GlobalId;
            if (SHCDESE.Detours.BulkUnitDetours.c_game_unit_issueorder_movehere_hook_impl(
                Units.GetUnitManager(), best+1, tx, ty, 0) == 0 || units[best].r_GlobalId != identity ||
                units[best].r_TribeId != 0 || units[best].r_AliveState != AliveState.IsAlive) return false;
            // Command 15, one engineer only. Never replay a command to the whole tribe.
            ref var worker = ref units[best];
            worker.N000000B9_2 = (ushort)tent;
            worker.N0000011A = unchecked((ushort)global);
            worker.N0000011A_2 = (ushort)(global >> 16);
            worker.N0000012E = 0;
            worker.r_AIState = 8;
            return true;
        }

        private static void TryTrain(int p, int x, int y)
        {
            if (!Players.TryGetPlayerResourcesById(p,out var r) || r->r_IdlePeasantCurrent < 2 ||
                r->r_TotalGoodsGold < 500 || r->r_EngineersGuildId == 0 ||
                !APIShared.BuildingAccess.TryGetById((int)r->r_EngineersGuildId,out GameBuilding* g,out _) ||
                g->r_AliveState != AliveState.IsAlive || g->r_BuildingType != eStructs.STRUCT_ENGINEERS_GUILD ||
                g->r_PlayerIdOwner != p || g->r_OnFireTicks != 0 ||
                Math.Max(Math.Abs(g->r_TileAccessPositionX-x),Math.Abs(g->r_TileAccessPositionY-y)) > 200 ||
                !Approach(Component(g->r_TileAccessPositionX,g->r_TileAccessPositionY),x,y,out _,out _)) return;
            hire((IntPtr)Units.GetUnitManager().Pointer, (int)eChimps.CHIMP_TYPE_ENGINEER, (int)r->r_EngineersGuildId,p,0);
        }
    }
}
