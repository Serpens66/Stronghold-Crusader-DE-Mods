using System;
using System.Runtime.InteropServices;
using APIShared.Multiplayer;
using BepInEx.Logging;
using R3;
using RedBird.Core.Memory;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.AI;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace BugfixesAndQoL
{
    internal static unsafe class AiCivicRules
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AccessCheck(NativePointer<GameBuildingManager> manager, int id, int refresh);

        private static IDisposable housing;
        private static AccessCheck check;
        private static IDisposable session;
        private static BugfixesAndQoLViewModel settings;
        private static ManualLogSource log;
        private static volatile bool ready, agreed, active;
        private static bool Enabled => active && ready && settings.EnableMod;
        internal static bool DefenseOnly => Enabled && settings.AiDefenseOnly;
        internal static bool ProcessorsOnly => Enabled && settings.AiProcessorsOnly;
        internal static bool KeepStores => Enabled && settings.AiKeepStores;
        internal static bool LimitFire => Enabled && settings.LimitFireDiversion;

        internal static void RegisterAgreement() =>
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-civic-rules-v1", false,
                () => ready, ok => agreed = ok);

        internal static void Initialize(ManualLogSource logger, BugfixesAndQoLViewModel model,
            ScanRegion region, ulong libraryBase, bool audited)
        {
            if (session != null) return;
            if (!audited) throw new InvalidOperationException("AI civic rules require the audited game layout.");
            log = logger;
            settings = model;
            const int access = 0xC90E0;
            byte[] probe = { 0x44,0x89,0x44,0x24,0x18,0x55,0x41,0x57,0x48,0x83,0xEC,0x58,0x48,0x63,0xEA };
            var address = (IntPtr)checked((long)(libraryBase + access));
            var live = new byte[probe.Length];
            Marshal.Copy(address, live, 0, live.Length);
            if (!region.Span.Slice(access,probe.Length).SequenceEqual(probe) || !live.AsSpan().SequenceEqual(probe))
                throw new InvalidOperationException("Foreign patch at access check 0xC90E0.");
            check = Marshal.GetDelegateForFunctionPointer<AccessCheck>(address);
            session = Shared.GameplaySessionLifecycle.SubscribeStarted(log,
                s => active = !s.Mode.IsRealMultiplayer || agreed, () => active = false);
            housing = AIR3EventHooks.OnAIQueryBuildHovelEventArgs.Observable.Subscribe(RejectHovel);
            ready = APIShared.Simulation.SimulationTickEvents.TryRegister(
                BugfixesAndQoLPlugin.PluginGuid, "ai-doors", RefreshDoors, out string why, 430);
            if (!ready) log.LogError("AI civic rules unavailable: " + why);
        }

        private static void RejectHovel(AIQueryBuildHovelEventArgs query)
        {
            if (query.Mappers != eMappers.MAPPER_HOVEL || !Enabled || !settings.AiHousingReserve ||
                query.SkipOriginalFunction) return;
            int player = query.PlayerId;
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                if (!players.IsAIPlayer(player) || !players.TryGetPlayerResourcesById(player, out var r) ||
                    r->r_CivilianHousingSpace <= 12) return;
                // This gate only admits an existing plan. Vanilla still controls cost and placement.
                bool need = settings.AiCampReserve ? r->r_IdlePeasantCurrent < 8 :
                    (long)r->r_CivilianHousingSpace - r->r_TotalPopulation < 5;
                query.ReturnValue = !need;
                query.SkipOriginalFunction = true;
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "AI housing gate", ex.ToString());
                return;
            }
        }

        private static void RefreshDoors(int tick)
        {
            if (!Enabled || !settings.AiDoorRecovery || tick < 0) return;
            var manager = GameBuildingManagerAPI.Instance;
            var all = manager.GetBuildingsAsSpan();
            var tiles = GameTileManagerAPI.Instance;
            // Each slot once per 256 map ticks. No cached coordinates across load or slot reuse.
            for (int i = tick & 255; i < all.Length; i += 256)
            {
                ref var b = ref all[i];
                if (b.r_AliveState != AliveState.IsAlive || b.r_CurrentHealth <= 0 ||
                    b.r_OnFireTicks != 0 || !UsesDoor(b.r_BuildingType) ||
                    !GamePlayerManagerAPI.Instance.IsAIPlayer(b.r_PlayerIdOwner)) continue;
                int x = b.r_TileAccessPositionX, y = b.r_TileAccessPositionY;
                if (x == 0 || y == 0 || !tiles.IsTileInsideMapBounds(x,y)) continue;
                // Same obstruction mask as the native entrance validator at 0xC921F.
                if (((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(x,y)) & 0x50501481u) != 0)
                    check(manager.GetBuildingManager(), i + 1, 1);
            }
        }

        private static bool UsesDoor(eStructs type) =>
            type == eStructs.STRUCT_ARMOURY || type == eStructs.STRUCT_GRANARY ||
            type == eStructs.STRUCT_HOVEL || type == eStructs.STRUCT_WELL ||
            type == eStructs.STRUCT_WATERPOT || type == eStructs.STRUCT_MILL ||
            type == eStructs.STRUCT_INN || type == eStructs.STRUCT_TRADEPOST ||
            type == eStructs.STRUCT_HEALER || type == eStructs.STRUCT_CHURCH1 ||
            type == eStructs.STRUCT_CHURCH2 || type == eStructs.STRUCT_CHURCH3 ||
            (type >= eStructs.STRUCT_FLETCHERS_WORKSHOP && type <= eStructs.STRUCT_BREWERS_WORKSHOP);
    }
}
