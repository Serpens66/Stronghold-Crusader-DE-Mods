using APIShared.Buildings;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;

namespace ExtraFeatures
{
    public sealed partial class ExtraFeaturesRuntime
    {
        private const int PlayerSlots = 8;
        private const int SlotTicks = 60 * 40 / PlayerSlots;
        private const int GoldReserve = 2000;
        private volatile bool civilReady, civilAgreed, civilActive;

        private void InitializeCivilRepair()
        {
            APIShared.Multiplayer.SimulationAgreement.Register(ExtraFeaturesPlugin.PluginGuid,
                "civil-repair-v1", false, () => civilReady && buildingRepairHudRuntime != null &&
                    ConstructionCosts.IsAvailable, ok => civilAgreed = ok);
            civilReady = APIShared.Simulation.SimulationTickEvents.TryRegister(
                ExtraFeaturesPlugin.PluginGuid, "civil-repair", CivilTick, out string reason, 450);
            if (!civilReady) log.LogError("AI civil repair unavailable: " + reason);
        }

        private unsafe void CivilTick(int tick)
        {
            // The native map tick survives saves. No catch-up, local clock or saved scheduler.
            if (tick <= 0 || tick % SlotTicks != 0 || !civilActive || !civilReady ||
                !settings.EnableAiCivilRepair || !settings.EnableBuildingRepair ||
                !Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) ||
                buildingRepairHudRuntime?.IsActive != true) return;
            int player = 1 + (tick / SlotTicks - 1) % PlayerSlots;
            var players = GamePlayerManagerAPI.Instance;
            if (!players.IsAIPlayer(player) || !players.TryGetPlayerResourcesById(player, out var owner) ||
                !APIShared.UnitAccess.TryGetById((int)owner->r_LordUnitId, out GameUnit* lord, out _) ||
                !APIShared.UnitAccess.IsReallyAlive(lord) || lord->r_GlobalId != owner->r_LordUnitGlobalId ||
                !ConstructionCosts.TryGetPlayerMaterialStock(player, out var stock, out _) ||
                stock.Gold <= GoldReserve) return;

            var manager = GameBuildingManagerAPI.Instance;
            var buildings = manager.GetBuildingsAsSpan();
            int best = 0, health = 1, maximum = 1, wood = 0, stone = 0;
            uint global = 0;
            for (int i = 0; i < buildings.Length; i++)
            {
                ref var b = ref buildings[i];
                int hp = b.r_CurrentHealth, max = b.r_MaxHealth;
                // Ascending slots break ties. Compare exact fractions, even for modified maximum HP.
                if (b.r_PlayerIdOwner != player || b.r_AliveState != AliveState.IsAlive ||
                    b.r_GlobalId == 0 || b.r_OnFireTicks != 0 || hp <= 0 || max > short.MaxValue ||
                    5 * hp > 4 * max || hp * maximum >= health * max || !Civilian(b.r_BuildingType) ||
                    !ConstructionCosts.TryGetCurrent(ConstructionCostTarget.FromStructure(b.r_BuildingType),
                        out var row, out _) || row.Wood < 0 || row.Stone < 0 || row.Iron < 0 ||
                    row.Pitch < 0 || row.Gold < 0) continue;

                int Cost(int price) => price == 0 ? 0 : (int)Math.Max(1L, (long)(max - hp) * price / max);
                int w = Cost(row.Wood), s = Cost(row.Stone);
                if (w > stock.Wood || s > stock.Stone || Cost(row.Iron) > stock.Iron ||
                    Cost(row.Pitch) > stock.Pitch || Cost(row.Gold) > stock.Gold - GoldReserve ||
                    Threatened(in b, player, players)) continue;
                best = i + 1;
                global = b.r_GlobalId;
                health = hp;
                maximum = max;
                wood = w;
                stone = s;
            }

            // One synchronous attempt. Vanilla owns wood/stone, APIShared owns the extra charges.
            if (best != 0 && APIShared.BuildingAccess.TryGetById(best, out GameBuilding* target, out _) &&
                target->r_GlobalId == global && target->r_PlayerIdOwner == player &&
                target->r_CurrentHealth == health && target->r_MaxHealth == maximum &&
                target->r_OnFireTicks == 0 && target->r_AliveState == AliveState.IsAlive)
                manager.Repair(player, best, wood, stone, unchecked((int)global));
        }

        private static bool Threatened(in GameBuilding b, int player, GamePlayerManagerAPI players)
        {
            const int radius = 15;
            int x = b.r_TilePositionXBegin, y = b.r_TilePositionYBegin;
            int size = (int)b.r_OccupyTileGridSize;
            if (size < 1 || size > 13) return true;
            var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int i = 0; i < units.Length; i++)
            {
                ref var unit = ref units[i];
                int other = unit.r_ControllableForPlayerId;
                if (other < 1 || other > PlayerSlots || other == player ||
                    !APIShared.UnitAccess.IsReallyAlive(in unit)) continue;
                int dx = Math.Max(0, Math.Max(x - unit.r_CurrentTilePositionX, unit.r_CurrentTilePositionX - x - size + 1));
                int dy = Math.Max(0, Math.Max(y - unit.r_CurrentTilePositionY, unit.r_CurrentTilePositionY - y - size + 1));
                if (dx < radius && dy < radius && dx * dx + dy * dy < radius * radius &&
                    !players.IsPlayerAlliedTo(player, other)) return true;
            }
            return false;
        }

        private static bool Civilian(eStructs type)
        {
            switch (type)
            {
                case eStructs.STRUCT_HOVEL:
                case eStructs.STRUCT_WOODCUTTERS_HUT:
                case eStructs.STRUCT_OXEN_BASE:
                case eStructs.STRUCT_IRON_MINE:
                case eStructs.STRUCT_PITCH_DIGGER:
                case eStructs.STRUCT_HUNTERS_HUT:
                case eStructs.STRUCT_FLETCHERS_WORKSHOP:
                case eStructs.STRUCT_BLACKSMITHS_WORKSHOP:
                case eStructs.STRUCT_POLETURNERS_WORKSHOP:
                case eStructs.STRUCT_ARMOURERS_WORKSHOP:
                case eStructs.STRUCT_TANNERS_WORKSHOP:
                case eStructs.STRUCT_BAKERS_WORKSHOP:
                case eStructs.STRUCT_BREWERS_WORKSHOP:
                case eStructs.STRUCT_GRANARY:
                case eStructs.STRUCT_QUARRY:
                case eStructs.STRUCT_INN:
                case eStructs.STRUCT_HEALER:
                case eStructs.STRUCT_TRADEPOST:
                case eStructs.STRUCT_WELL:
                case eStructs.STRUCT_WHEATFARM:
                case eStructs.STRUCT_HOPSFARM:
                case eStructs.STRUCT_APPLEFARM:
                case eStructs.STRUCT_CATTLEFARM:
                case eStructs.STRUCT_MILL:
                case eStructs.STRUCT_CHURCH1:
                case eStructs.STRUCT_CHURCH2:
                case eStructs.STRUCT_CHURCH3:
                case eStructs.STRUCT_WATERPOT:
                    return true;
                default:
                    return false;
            }
        }
    }
}
