using APIShared.Multiplayer;
using BepInEx.Logging;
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
using System;
using System.Collections.Generic;
using Post = SHCDESE.Interop.Enums.AIDefensivePositionClass;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;
using Unit = SHCDESE.Interop.eChimps;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiCastleLogistics
    {
        private const int CastleDefenseRole = 1; // Not named by the Extender
        private const int Players = 8;
        private const int TetherLimit = 10;
        private const int QuarrySlots = 3;
        private static readonly HookHandle<X64InlineHook> demand = new HookHandle<X64InlineHook>();
        private static HookTransaction transaction, wallTransaction;
        private static readonly HookHandle<X64InlineHook> wall = new HookHandle<X64InlineHook>();
        private static volatile bool rebuildReady, rebuildAgreed, rebuildActive;
        internal static bool Rebuild => rebuildReady && rebuildActive && settings.EnableMod && settings.AiRebuild;
        private static IDisposable session;
        private static volatile bool postsReady, oxReady, postsAgreed, oxAgreed, postsActive, oxActive;
        private static BugfixesAndQoLViewModel settings;
        private static ManualLogSource log;

        internal static void RegisterAgreement()
        {
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-siege-coordination-v2", false,
                () => postsReady && siegeReady, ok => siegeAgreed = ok);
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-roof-engines-v2", false,
                () => postsReady && evaluate != null, ok => engineAgreed = ok);
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-post-balance-v4", false,
                () => postsReady, ok => postsAgreed = ok);
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-rebuild-v2", false,
                () => postsReady && rebuildReady && wall.IsInstalled && AITowerRuinRepairFix.ClassifiersReady, ok => rebuildAgreed = ok);
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-ox-demand-v2", false,
                () => oxReady && demand.IsInstalled, ok => oxAgreed = ok);
        }

        internal static void Initialize(ManualLogSource logger, BugfixesAndQoLViewModel model,
            ScanRegion region, ulong libraryBase, bool audited)
        {
            if (session != null) return;
            if (!audited) throw new InvalidOperationException("AI castle logistics requires the audited game layout.");
            log = logger;
            settings = model;
            PrepareEngines(region.Span, libraryBase);
            PrepareSiege(region, libraryBase);
            session = Shared.GameplaySessionLifecycle.SubscribeStarted(log, s =>
            {
                siegeActive = !s.Mode.IsRealMultiplayer || siegeAgreed;
                engineActive = !s.Mode.IsRealMultiplayer || engineAgreed;
                rebuildActive = !s.Mode.IsRealMultiplayer || rebuildAgreed;
                postsActive = !s.Mode.IsRealMultiplayer || postsAgreed;
                oxActive = !s.Mode.IsRealMultiplayer || oxAgreed;
            }, () => siegeActive = engineActive = rebuildActive = postsActive = oxActive = false);
            postsReady = APIShared.Simulation.SimulationTickEvents.TryRegister(
                BugfixesAndQoLPlugin.PluginGuid, "ai-post-balance", Tick, out string reason, 450);
            if (!postsReady) log.LogError("AI post balance unavailable: " + reason);

            // Common return after Vanilla has repaired the quarry links. RBP still holds the owner.
            const int rva = 0x2DEE4;
            // RedBird may require a 14-byte absolute jump. Own and verify all three restores,
            // and run before them so neither the caller's RBP nor RSI can be mistaken for our inputs.
            byte[] restore = {
                0x48, 0x8B, 0x5C, 0x24, 0x50,
                0x48, 0x8B, 0x6C, 0x24, 0x58,
                0x48, 0x8B, 0x74, 0x24, 0x60
            };
            if (!region.Span.Slice(rva, restore.Length).SequenceEqual(restore))
                throw new InvalidOperationException("Foreign patch at ox demand return RVA 0x2DEE4.");
            transaction = BugfixesHookInfrastructure.CreateOwnedTransaction(region);
            BugfixesHookInfrastructure.AddContextHook(transaction, demand, checked(libraryBase + rva), AdjustDemand,
                registers: X64SmartCPUContextRegs.All, hookSize: restore.Length,
                errorMode: CallbackErrorMode.LogAndContinue, placement: OverwrittenInstructionPlacement.AfterCallback);
            var result = Shared.NativePatchGuard.Commit(transaction, "AI ox demand");
            oxReady = result.IsCompleteSuccess && demand.Success;
            if (!oxReady) log.LogError("AI ox demand hook unavailable: " + result);

            // 77CF0, after the tile flags are loaded and before BT R8D,8.
            const int site = 0x77D30;
            byte[] expected = { 0x45,0x03,0xD0,0x49,0x63,0xFA,0x44,0x8B,0x84,0xB9,0x00,0x84,0x89,0x00,
                0x41,0x0F,0xBA,0xE0,0x08,0x73,0x1F,0x80,0xBC,0x0F,0x80,0x29,0xFA,0x00,0x0C };
            if (!region.Span.Slice(site, expected.Length).SequenceEqual(expected))
            {
                log.LogError("Foreign patch at AI wall validation RVA 0x77D30. AI rebuild disabled.");
                return;
            }
            wallTransaction = BugfixesHookInfrastructure.CreateOwnedTransaction(region);
            BugfixesHookInfrastructure.AddContextHook(wallTransaction, wall, checked(libraryBase + site), CheckWall,
                registers: X64SmartCPUContextRegs.All, hookSize: 14,
                errorMode: CallbackErrorMode.LogAndContinue, placement: OverwrittenInstructionPlacement.BeforeCallback);
            var installed = Shared.NativePatchGuard.Commit(wallTransaction, "AI wall repair");
            rebuildReady = installed.IsCompleteSuccess && wall.Success && wall.Hook.DisplacedByteCount == 14;
            if (!rebuildReady) log.LogError("AI rebuild unavailable: " + installed);
        }

        private static void CheckWall(NativePointer<X64SmartCPUContext> context)
        {
            if (!Rebuild) return;
            var cpu = context.Pointer;
            const ulong wallFlag = 1UL << 8;
            if ((cpu->R8 & wallFlag) == 0) return;
            int player = (int)cpu->RBP, tile = (int)cpu->RDI;
            var map = GameTileManagerAPI.Instance;
            var damage = map.GetDamageLayer();
            if ((uint)tile >= (uint)damage.Length || damage[tile] == 0 || damage[tile] >= 12 ||
                (map.GetTilePlayerOwnerId(tile) & 7) + 1 != player || !IsAi(player) ||
                map.GetTileHeight(tile) <= map.GetTileDefaultHeight(tile) ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* owner) ||
                owner->r_TotalGoodsStoneBlocks == 0) return;
            // Stack argument 5 after three pushes and sub rsp,30h. Leave the map
            // untouched. Native occupancy, enemy checks and construction still run.
            switch ((eMappers)(*(ushort*)(cpu->RSP + 0x70)))
            {
                case eMappers.MAPPER_WALL:
                case eMappers.MAPPER_CRENAL:
                case eMappers.MAPPER_CRENAL2:
                case eMappers.MAPPER_WOODWALL:
                    cpu->R8 &= ~wallFlag;
                    break;
            }
        }

        private static void AdjustDemand(NativePointer<X64SmartCPUContext> context)
        {
            if (!oxReady || !oxActive || !settings.EnableMod || !settings.EnableAiDynamicOxen) return;
            var cpu = context.Pointer;
            // RSI points at the selected-id field only after the native ten-base guard.
            // Resolve by address, without dereferencing any unchecked native register.
            int player = (int)cpu->RBP;
            if (!IsAi(player) ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* owner) ||
                cpu->RSI != (ulong)(&owner->r_AIQuarryNeedingOxTetherId)) return;
            int choice = ChooseQuarry(player, owner);
            if (choice < 0) return; // incomplete data: retain both native outputs
            owner->r_AIQuarryNeedingOxTetherId = (uint)choice;
            cpu->RAX = choice == 0 ? 0UL : 1UL;
        }

        private static bool IsAi(int player) => player >= 1 && player <= Players &&
            GamePlayerManagerAPI.Instance.IsAIPlayer(player);

        private static bool Owned(ref GameBuilding b, int player, eStructs type) =>
            b.r_BuildingType == type && b.r_PlayerIdOwner == player && b.r_AliveState == AliveState.IsAlive;

        private static int ChooseQuarry(int player, GamePlayerResources* owner)
        {
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            int yard = (int)owner->r_FirstGoodsyardId;
            if (yard <= 0 || yard > buildings.Length || !Owned(ref buildings[yard - 1], player, eStructs.STRUCT_GOODS_YARD)) return -1;
            ref var store = ref buildings[yard - 1];
            // Only at a native construction decision. Count reverse links too, including a new
            // tether whose forward link has not yet been copied into the quarry.
            int* links = stackalloc int[TetherLimit];
            // Collect quarry IDs during the same walk. With ten total tethers, at least
            // one of the first ten usable quarries is unserved if more exist.
            int* quarries = stackalloc int[TetherLimit];
            int total = 0, count = 0;
            for (int i = 0; i < buildings.Length; i++)
            {
                ref var building = ref buildings[i];
                if (building.r_PlayerIdOwner != player || building.r_AliveState != AliveState.IsAlive) continue;
                if (building.r_BuildingType == eStructs.STRUCT_QUARRY && count < TetherLimit)
                {
                    int pileId = building.r_StoneQuarry_StockPileBuildingId;
                    if (pileId > 0 && pileId <= buildings.Length &&
                        Owned(ref buildings[pileId - 1], player, eStructs.STRUCT_QUARRYPILE) &&
                        (building.r_StoneQuarryAssignedOxTether1Id == 0 || building.r_StoneQuarryAssignedOxTether2Id == 0 ||
                         building.r_StoneQuarryAssignedOxTether3Id == 0))
                        quarries[count++] = i;
                }
                if (building.r_BuildingType != eStructs.STRUCT_OXEN_BASE) continue;
                links[total++] = building.r_OxTetherAssignedQuarryId;
                if (total >= TetherLimit) return 0;
            }
            int best = 0, highest = 0;
            for (int j = 0; j < count; j++)
            {
                int i = quarries[j];
                ref var pile = ref buildings[buildings[i].r_StoneQuarry_StockPileBuildingId - 1];
                int n = 0;
                for (int k = 0; k < total; k++) if (links[k] == i + 1) n++;
                int distance = Math.Max(Math.Abs(pile.r_TilePositionXBegin - store.r_TilePositionXBegin),
                    Math.Abs(pile.r_TilePositionYBegin - store.r_TilePositionYBegin));
                int score = Pressure(n, pile.r_StoneBlocksAmount, distance);
                if (score > highest) { highest = score; best = i + 1; }
            }
            return best;
        }

        internal static int Pressure(int served, uint waiting, int distance)
        {
            if (served == 0) return int.MaxValue;
            if (served >= QuarrySlots) return 0;
            int load = (int)Math.Min(waiting, 65535u) / served;
            // Nearby quarries lost a delivery when the second tether waited for
            // more than 30 blocks. Keep that margin only for the third worker.
            int threshold = 20;
            if (distance < 20) threshold = served == 1 ? 24 : 30;
            else if (distance >= 45) threshold = served == 1 ? 12 : 15;
            return Math.Max(0, load - threshold);
        }

        // Mobile defense, conditional overrides and siege weapons have separate order handlers.
        private static readonly (Post Kind, Role First, Unit Type)[] classes =
        {
            (Post.Archer, Role.ArcherDefensive, Unit.CHIMP_TYPE_ARCHER),
            (Post.Crossbowman, Role.CrossbowDefensive, Unit.CHIMP_TYPE_XBOWMAN),
            (Post.ArabBow, Role.ArabBowDefensive, Unit.CHIMP_TYPE_ARAB_BOW),
            (Post.ArabSlinger, Role.ArabSlingerDefensive, Unit.CHIMP_TYPE_ARAB_SLINGER),
            (Post.ArabGrenadier, Role.ArabGrenadierDefensive, Unit.CHIMP_TYPE_ARAB_GRENADIER),
            (Post.Pikeman, Role.PikemanDefensive, Unit.CHIMP_TYPE_PIKEMAN),
            (Post.Swordsman, Role.SwordsmanDefensive, Unit.CHIMP_TYPE_SWORDSMAN),
            (Post.Knight, Role.KnightDefensive, Unit.CHIMP_TYPE_KNIGHT),
            (Post.Assassin, Role.AssassinDefensive, Unit.CHIMP_TYPE_ARAB_ASSASIN),
            (Post.ArabSwordsman, Role.ArabSwordsmanDefensive, Unit.CHIMP_TYPE_ARAB_SWORDSMAN),
            (Post.BedouinHealer, Role.BedouinHealerDefensive, Unit.CHIMP_TYPE_BEDOUIN_HEALER),
            (Post.BedouinEunuch, Role.BedouinEunuchDefensive, Unit.CHIMP_TYPE_BEDOUIN_EUNUCH),
            (Post.BedouinAmbusher, Role.BedouinAmbusherDefensive, Unit.CHIMP_TYPE_BEDOUIN_AMBUSHER),
            (Post.BedouinSkirmisher, Role.BedouinSkirmisherDefensive, Unit.CHIMP_TYPE_BEDOUIN_SKIRMISHER),
            (Post.BedouinHeavyCamel, Role.BedouinHeavyCamelDefensive, Unit.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL),
        };

        private struct Guard
        {
            internal Role Slot;
            internal ushort StoredId;
            internal uint StoredUid;
            internal int Group, Count, Tile, Component, Donor, Anchor, Late;
        }

        private static readonly List<int> members = new List<int>(64);

        private static void Tick(int tick)
        {
            if (tick >= 0 && Rebuild && tick % 16 == 3)
                CheckTowerAccess(1 + tick / 16 % Players, tick / (16 * Players));
            if (tick >= 0 && SiegeEnabled && tick % 32 == 1)
                Storm(1 + tick / 32 % Players, tick / (32 * Players));
            if (tick >= 0 && SiegeEnabled && tick % 4 == 0)
                Coordinate(1 + tick / 4 % Players, tick);
            if (tick >= 0 && engineActive && settings.EnableMod && settings.AiTowerEngines && evaluate != null)
                ExtraEngine(tick);
            if (!postsReady || !postsActive || !settings.EnableMod || !settings.EnableAiPostBalance ||
                tick < 0 || (tick & 1) != 0) return;
            int player = 1 + tick / 2 % Players;
            if (IsAi(player)) Balance(player, tick / (2 * Players) % classes.Length);
        }

        private static void Balance(int player, int index)
        {
            var c = classes[index];
            var players = GamePlayerManagerAPI.Instance;
            var tribes = GameTribeManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            var tiles = players.GetAIDefensivePositionTileIds(player, c.Kind);
            int count = players.GetAIDefensivePositionCount(player, c.Kind);
            // The native wall controller diverts ground guards to the keep while
            // LastStand is active. Neither reassign nor issue counter-orders then.
            if (count < 2 || !players.TryGetPlayerResourcesById(player, out GamePlayerResources* owner) ||
                owner->r_AILastStandPhase != 0) return;
            Guard* guards = stackalloc Guard[GameAIDefensivePositionTileIdTable.SlotsPerClass];
            int ordinal = 0, used = 0;
            foreach (uint tile in tiles)
            {
                if (tile == 0) continue;
                if (ordinal >= count) break;
                // Vanilla indexes by populated ordinal, including inaccessible positions.
                Role role = (Role)((int)c.First + ordinal++);
                if ((int)role >= (int)Role.Unknown164 && (int)role <= (int)Role.Bodyguards) continue;
                if (!GameTileManagerAPI.Instance.IsValidTileId((int)tile)) continue;
                int component = path.GetPathComponentIdByTileId((int)tile);
                if (component == 0 || !tribes.TryGetAITribeStorageRole(player, role, out ushort id, out uint uid)) continue;
                int strength = 0;
                ushort storedId = id;
                if (id != 0 || uid != 0)
                {
                    if (tribes.TryResolveAITribeStorageRole(player, role, out GameTribe* group))
                    {
                        if (group->r_AttackTargetUnitId != 0) continue;
                        strength = group->r_UnitsInGroup;
                        if (strength == 0 && group->r_FollowTargetTribeId != 0) continue;
                    }
                    else
                    {
                        // A destroyed roof can leave the old pair in storage even after the
                        // tribe has gone. Never adopt or delete a new occupant of that index.
                        if (!settings.AiVacantPosts || GameTileManagerAPI.Instance.GetTileBuildingId((int)tile) == 0 ||
                            !ExpiredRoofGroup(id, uid)) continue;
                        id = 0;
                    }
                }
                if (strength == 0 && (!settings.AiVacantPosts || !Available(player, (int)tile))) continue;
                for (int j = 0; j < used; j++)
                    if ((id != 0 && guards[j].Group == id) || guards[j].Tile == tile) return;
                guards[used++] = new Guard { Slot = role, StoredId = storedId, StoredUid = uid, Group = id, Count = strength,
                    Tile = (int)tile, Component = component };
            }
            // A balanced headcount does not imply arrival. Inspect each group once,
            // including when no transfer is needed.
            int recall = -1;
            for (int i = 0; i < used; i++)
            {
                if (guards[i].Count == 0) continue;
                Inspect(ref guards[i], player, c.Type);
                if (recall < 0 && guards[i].Anchor != 0 && guards[i].Late != 0)
                    recall = i;
            }
            int gap = 1, source = -1, target = -1;
            for (int i = 0; i < used; i++)
            for (int j = 0; j < used; j++)
            {
                int difference = guards[i].Count - guards[j].Count;
                if (difference <= gap || guards[i].Component != guards[j].Component) continue;
                if ((guards[j].Count != 0 && guards[j].Anchor == 0) || guards[i].Donor == 0) continue;
                source = i;
                target = j;
                gap = difference;
            }
            if (source < 0)
            {
                if (recall >= 0) Recall(guards[recall]);
                return;
            }
            Guard from = guards[source], to = guards[target];
            int man = from.Donor;
            if (man == 0 || !APIShared.UnitAccess.TryGetById(man, out GameUnit* unit, out _)) return;
            // Keep the original groups and their orders. Extender listeners may veto either call.
            uint identity = unit->r_GlobalId;
            bool create = to.Group == 0;
            uint createdUid = 0;
            if (create)
            {
                if (to.StoredId != 0 && !ExpiredRoofGroup(to.StoredId, to.StoredUid)) return;
                to.Group = (int)tribes.Create(player);
                if (to.Group <= 0 || !tribes.TryGetTribeById(to.Group, out GameTribe* fresh) ||
                    fresh->r_PlayerIdOwner != player || fresh->r_UnitsInGroup != 0) return;
                createdUid = fresh->r_GlobalId;
            }
            try
            {
                if (create && (!tribes.TryGetAITribeStorageRole(player, to.Slot, out ushort id, out uint uid) ||
                    id != to.StoredId || uid != to.StoredUid || !tribes.SetAITribeStorageRole(player, to.Slot, to.Group))) return;
                if (!tribes.UnassignUnit(from.Group, man) || unit->r_GlobalId != identity || unit->r_TribeId != 0) return;
                tribes.AssignUnit(to.Group, man);
                if (to.Count == 0 && unit->r_GlobalId == identity && unit->r_TribeId == to.Group)
                {
                    to.Late = man;
                    Recall(to);
                }
            }
            finally
            {
                if (unit->r_GlobalId == identity && unit->r_TribeId == 0)
                    tribes.AssignUnit(from.Group, man);
                if (create && tribes.TryGetTribeById(to.Group, out GameTribe* empty) &&
                    empty->r_GlobalId == createdUid && empty->r_UnitsInGroup == 0)
                {
                    if (tribes.TryGetAITribeStorageRole(player, to.Slot, out ushort current, out uint stored) &&
                        current == to.Group && stored == createdUid) tribes.ClearAITribeStorageRole(player, to.Slot);
                    tribes.DeleteTribeSafe(to.Group);
                }
            }
        }

        private static bool ExpiredRoofGroup(ushort id, uint uid)
        {
            var tribes = GameTribeManagerAPI.Instance;
            if (id == 0 || uid == 0 || !tribes.IsValidId(id) ||
                !tribes.TryGetTribeById(id, out GameTribe* current)) return false;
            return current->r_AliveState == AliveState.None ||
                (current->r_AliveState == AliveState.IsAlive && current->r_GlobalId != 0 && current->r_GlobalId != uid);
        }

        private static bool Available(int player, int tile)
        {
            var map = GameTileManagerAPI.Instance;
            if (map.GetTileUnitId(tile) != 0) return false;
            int id = map.GetTileBuildingId(tile);
            if (id == 0)
                return map.IsTileWalkableAndUnoccupied(tile) ||
                    (map.HasTilePropertyFlag(tile, TilePropertyFlag.IsElevated) &&
                     (map.GetTilePlayerOwnerId(tile) & 7) + 1 == player);
            return map.HasTilePropertyFlag(tile, TilePropertyFlag.IsElevated) &&
                APIShared.BuildingAccess.TryGetById(id, out GameBuilding* b, out _) &&
                b->r_PlayerIdOwner == player && b->r_AliveState == AliveState.IsAlive &&
                (b->r_BuildingType == eStructs.STRUCT_TOWER1 || b->r_BuildingType == eStructs.STRUCT_TOWER2 ||
                 b->r_BuildingType == eStructs.STRUCT_TOWER3 || b->r_BuildingType == eStructs.STRUCT_TOWER4 ||
                 b->r_BuildingType == eStructs.STRUCT_TOWER5);
        }

        private static void Inspect(ref Guard post, int player, Unit type)
        {
            members.Clear();
            if (!GameTribeManagerAPI.Instance.GetUnits(post.Group, members) || members.Count != post.Count) return;
            var map = GameTileManagerAPI.Instance;
            int building = map.GetTileBuildingId(post.Tile);
            var point = map.GetTileVectorFromId(post.Tile);
            int donor = 0, anchor = 0, late = 0;
            foreach (int id in members)
            {
                if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* u, out _) ||
                    !APIShared.UnitAccess.IsReallyAlive(u) || u->r_ControllableForPlayerId != player ||
                    u->r_TribeId != post.Group || u->r_AITribeRole != CastleDefenseRole || u->r_UnitChimp != type) return;
                int tile = (int)u->r_CurrentPositionTileId;
                if (GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(tile) != post.Component) continue;
                int distance = Math.Max(Math.Abs(u->r_CurrentTilePositionX - point.X), Math.Abs(u->r_CurrentTilePositionY - point.Y));
                bool there = building != 0 ? map.GetTileBuildingId(tile) == building : distance <= 2;
                if (there) anchor = id;
                if (!Free(u)) continue;
                if (there) donor = id;
                else if (building == 0 && u->r_SelectionAllowed != 0 && distance <= 4 && late == 0) late = id;
            }
            post.Anchor = anchor;
            post.Donor = donor;
            post.Late = late;
        }

        private static bool Free(GameUnit* u) =>
            u->r_WorldDistanceToNearestEnemy > 12 * 8 && u->r_AttackingUnitId == 0 &&
            (u->r_PathPlanStateBitFlags & 2) == 0 && Idle(u->r_AIState) &&
            // The ranged slot persists after combat. Only disregard it at rest
            // with a conservative distance margin, without clearing the slot.
            (u->r_RangedAttackTargetUnitId == 0 ||
                ((u->r_AIState == 1 || u->r_AIState == 2) && u->r_WorldDistanceToNearestEnemy > 512));

        private static void Recall(Guard post)
        {
            if (!APIShared.UnitAccess.TryGetById(post.Late, out GameUnit* unit, out _)) return;
            var dest = GameTileManagerAPI.Instance.GetTileVectorFromId(post.Tile);
            // 11DD10 skips members closer than five tiles. Use the same individual
            // route as 11BF8B/11C057, preserving the group's order and exclusion bits.
            const ushort moving = 0x65;
            uint identity = unit->r_GlobalId;
            ushort state = unit->r_AIState;
            unit->r_AIState = moving;
            bool accepted = false;
            try
            {
                accepted = SHCDESE.Detours.BulkUnitDetours.c_game_unit_issueorder_movehere_hook_impl(
                    GameUnitManagerAPI.Instance.GetUnitManager(), post.Late, dest.X, dest.Y, 0) != 0;
            }
            finally
            {
                if (!accepted && unit->r_GlobalId == identity && unit->r_AIState == moving)
                    unit->r_AIState = state;
            }
        }

        private static bool Idle(ushort state) => state <= 3 || state == 8 || state == 11 || state == 0x69;
    }
}
