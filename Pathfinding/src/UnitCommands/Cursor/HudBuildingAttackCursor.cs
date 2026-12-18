using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // How 11E960 command 36 (Attack Here on a building) treats one member.
        internal enum HudBuildingAttackRole : byte
        {
            // Never dispatched by the building case (workers, healers, laddermen, ...).
            None,
            // Receives the building order directly in the first member loop (ranged publication).
            Direct,
            // Enters the melee approach assignment at 1201F4 and needs a reachable approach.
            Approach,
            // Own native branch that this rule does not model (ram, skirmisher): keeps the native cursor.
            Native
        }

        // G14 (GRP-01): Attack Here (mode 5) on a hostile building. 8C5F0 publishes the attack cursor
        // after B70C0 for the representative only, or after a pure distance test (ranged representative
        // or 196790 fallback), then the damageability table at 8E0CD. Command 36 later excludes every
        // melee member without a legal approach (ChooseManualBuildingAttackApproach), so a click could be
        // accepted with no executing member. This gate sits on the shared positive path behind the
        // distance test (8E0B1, before 18DCD0 and the damageability table) and can only lower the native
        // positive: it continues at 8E130, Vanilla's own continuation when the distance test fails
        // (blocked cursor, or Attack Here on the ground for a ranged representative in reach).
        // BugfixesAndQoL patches 8E05E..8E064 and 8E0D7..8E0DF; the span 8E0B1..8E0C5 overlaps neither.
        internal const int HudBuildingAttackCursorRva = 0x8E0B1;
        internal const int HudBuildingAttackCursorRejectRva = 0x8E130;
        internal static readonly byte[] HudBuildingAttackCursorBytes = {
            0x49, 0x8B, 0xC9,                                      // mov rcx, r9
            0xE8, 0x17, 0xFC, 0x0F, 0x00,                          // call 18DCD0
            0x85, 0xC0,                                            // test eax, eax
            0x75, 0x1A,                                            // jne 8E0D7
            0x48, 0x0F, 0xBF, 0x84, 0x3E, 0x2E, 0x01, 0x00, 0x00   // movsx rax, word [rsi+rdi+12E]
        };
        private const int NativeBuildingRecordStride = 0x32C;
        private const int NativeUnitRecordStride = 0x490;
        // Exact work per cursor evaluation. Past these bounds the member stays undecided and the
        // native positive is kept (fail-open = former behaviour), never a false block.
        private const int HudBuildingCursorProbeBudget = 64;
        private const int HudBuildingCursorMoatBudget = 4;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int HudBuildingAttackCursorDelegate(long buildingOffset, long representativeOffset);

        private readonly HookHandle<X64InlineHook> hudBuildingAttackCursor = new HookHandle<X64InlineHook>();
        private HudBuildingAttackCursorDelegate rootedHudBuildingAttackCursor;
        private bool hudBuildingAttackCursorReady;

        private sealed class HudBuildingCursorDecision
        {
            internal int Epoch, BuildingId, Tick;
            internal long RuleVersion;
            internal uint BuildingGlobalId;
            internal long PlacementRevision;
            internal ulong Diplomacy;
            internal string Selection;
            internal bool Keep;
        }
        private HudBuildingCursorDecision hudBuildingCursorDecision;

        private sealed class HudBuildingCursorRule
        {
            internal int[] Approaches;
            internal bool MoatPossible;
            internal int ProbeBudget = HudBuildingCursorProbeBudget, MoatBudget = HudBuildingCursorMoatBudget;
            internal readonly Dictionary<(int Player, int Source, int Target, int Mode), bool> Regions =
                new Dictionary<(int Player, int Source, int Target, int Mode), bool>();
            // Dry starts already refuted by region answers alone. Such a member's result depends only on this
            // key, so the next member with the same key (up to 2,501 units) needs no further work.
            internal readonly HashSet<(int Player, int Source, int Mode)> RegionExcluded =
                new HashSet<(int Player, int Source, int Mode)>();
        }

        private void TryInstallHudBuildingAttackCursor(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                ValidateExactBytes(memory, HudBuildingAttackCursorRva, HudBuildingAttackCursorBytes,
                    "Attack Here building cursor after the native distance test");
                rootedHudBuildingAttackCursor = ConfirmHudBuildingAttackCursor;
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedHudBuildingAttackCursor).ToInt64());
                ulong address = libraryBase + HudBuildingAttackCursorRva;
                ulong reject = libraryBase + HudBuildingAttackCursorRejectRva;
                transaction = CreateOwnedHookTransaction();
                transaction.AddInline(hudBuildingAttackCursor, HookTarget.FromAddress(address), (asm, original, returnAddress) =>
                {
                    if (original.Length != 5 || original[1].Code != Code.Call_rel32_64 ||
                        original[1].NearBranch64 != libraryBase + 0x18DCD0 ||
                        original[3].NearBranch64 != libraryBase + 0x8E0D7 ||
                        returnAddress != address + (uint)HudBuildingAttackCursorBytes.Length)
                        throw new InvalidOperationException("Attack Here building cursor displacement changed.");
                    EmitHudBuildingAttackCursor(asm, original, callback, reject);
                }, hookSize: 14);
                CommitResult result = CommitPermanentHooks(transaction, "Attack Here building cursor");
                hudBuildingAttackCursorReady = result.IsCompleteSuccess && hudBuildingAttackCursor.IsInstalled &&
                    hudBuildingAttackCursor.ResolvedAddress == address &&
                    hudBuildingAttackCursor.Require().DisplacedByteCount == HudBuildingAttackCursorBytes.Length;
                if (!hudBuildingAttackCursorReady)
                    throw new InvalidOperationException("Attack Here building cursor did not publish its validated span.");
            }
            catch (Exception exception)
            {
                hudBuildingAttackCursorReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log,
                    $"PATHFINDING_HUD_BUILDING_ATTACK_CURSOR_UNAVAILABLE at 0x{HudBuildingAttackCursorRva:X}: {exception.Message}");
            }
        }

        internal static void EmitHudBuildingAttackCursor(Assembler asm, ReadOnlySpan<Instruction> original,
            ulong callback, ulong reject)
        {
            // 8E0B1 runs in 8C5F0's aligned frame. RSI = building * 0x32C and RBP = representative * 0x490
            // on both entries (mode-5 branch 8DD19/8DD60, ordinary object branch 8E32E/8DD60).
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(rcx, rsi);
            asm.mov(rdx, rbp);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var keep = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.jne(keep);
            EmitLeaveCommandChoiceFrame(asm);
            // Same state as the native jg at 8E0AF: RSP, the frame locals and all nonvolatile registers.
            asm.jmp(reject);
            asm.Label(ref keep);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private int ConfirmHudBuildingAttackCursor(long buildingOffset, long representativeOffset)
        {
            // Vanilla with improved commands off, outside mode 5, or while the click would keep its native
            // building path (same gates as IsManualBuildingAttackDispatchEnabled).
            if (!hudBuildingAttackCursorReady || disposed || !ManualCommandsEnabled || !manualBuildingAttackReady ||
                nativeManualProbe || manualGroundCommandMode?.Read() !=
                APIShared.Internal.NativeTroopCommandModeReader.AttackHereCommandMode)
                return 1;
            try
            {
                if (buildingOffset <= 0 || buildingOffset % NativeBuildingRecordStride != 0 ||
                    representativeOffset <= 0 || representativeOffset % NativeUnitRecordStride != 0) return 1;
                int buildingId = (int)(buildingOffset / NativeBuildingRecordStride);
                int representative = (int)(representativeOffset / NativeUnitRecordStride);
                GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
                if (cursor == null || cursor->r_HoverOverBuildingId != unchecked((uint)buildingId) ||
                    !APIShared.UnitAccess.TryGetById(representative, out GameUnit* unit, out _) || unit == null) return 1;
                int player = unit->r_ControllableForPlayerId;
                if (!ManualCommandOwner.Is(player) ||
                    !APIShared.BuildingAccess.TryGetById(buildingId, out GameBuilding* live, out _) || live == null ||
                    !TryValidateHostileBuildingTarget(buildingId, live->r_GlobalId, player, out GameBuilding* building))
                    return 1;
                int type = (int)building->r_BuildingType;
                var damageability = (int*)(nativeHeightLayer - NativeHeightLayerRva + NativeBuildingDamageabilityRva);
                // Not damageable: the click keeps native command 36 (special targets). Pitch ditch: 11FEAC
                // and 11FE02 skip it for every member type, which this rule does not model.
                if ((uint)type >= 336 || damageability[type] == 0 || building->r_BuildingType == eStructs.STRUCT_PITCH_DITCH)
                    return 1;
                return HasHudBuildingAttackWitness(buildingId, building, player) ? 1 : 0;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("hud-building-attack-cursor", exception);
                return 1;
            }
        }

        // GRP-01: the cursor offers Attack Here iff at least one member of the selection would execute it.
        private bool HasHudBuildingAttackWitness(int buildingId, GameBuilding* building, int player)
        {
            if (!TryCaptureSelectedGroup(player, out int[] ids, out string token)) return true;
            int tick = CaptureCurrentGameTick();
            long ruleVersion = APIShared.Pathfinding.RouteTileRules.Version;
            HudBuildingCursorDecision cached = hudBuildingCursorDecision;
            if (cached != null && tick >= 0 && cached.Tick == tick && cached.Epoch == mapEpoch &&
                cached.BuildingId == buildingId && cached.BuildingGlobalId == building->r_GlobalId &&
                cached.PlacementRevision == placementRevision && cached.Diplomacy == cursorDiplomacy &&
                cached.RuleVersion == ruleVersion && string.Equals(cached.Selection, token, StringComparison.Ordinal))
                return cached.Keep;

            bool keep = EvaluateHudBuildingAttackWitness(buildingId, building, player, ids);
            hudBuildingCursorDecision = tick < 0 ? null : new HudBuildingCursorDecision {
                Epoch = mapEpoch, BuildingId = buildingId, BuildingGlobalId = building->r_GlobalId, Tick = tick,
                RuleVersion = ruleVersion, PlacementRevision = placementRevision, Diplomacy = cursorDiplomacy,
                Selection = token, Keep = keep };
            if (!keep) Shared.DevDiag.Count("manual.cursor.hudBuildingAttackBlocked");
            return keep;
        }

        private bool EvaluateHudBuildingAttackWitness(int buildingId, GameBuilding* building, int player, int[] ids)
        {
            HudBuildingCursorRule rule = null;
            bool undecided = false;
            var portalSearch = new PortalFingerprintCache { Reuse = true };
            BeginNativeProbeBatch();
            try
            {
                foreach (int id in ids)
                {
                    if (!TryGetLivingControlledCursorUnit(id, player, out GameUnit* unit) ||
                        (!PassesNativeBuildingMemberGate(unit) && (!IsActiveClimbingTransition(unit) || unit->r_IsKilledByProjectile != 0)))
                        continue;
                    HudBuildingAttackRole role = ClassifyHudBuildingAttackMember((int)unit->r_UnitChimp,
                        building->r_BuildingType, IsManualBuildingMelee(unit));
                    if (role == HudBuildingAttackRole.Direct || role == HudBuildingAttackRole.Native) return true;
                    if (role != HudBuildingAttackRole.Approach) continue;
                    rule ??= CreateHudBuildingCursorRule(buildingId, building);
                    ManualRegionAdmission answer = WitnessHudBuildingApproach(id, unit, rule, ref portalSearch);
                    if (answer == ManualRegionAdmission.Reachable) return true;
                    if (answer == ManualRegionAdmission.Unknown) undecided = true;
                }
            }
            finally { EndNativeProbeBatch(); }
            // An undecided member keeps the native positive; only a proven empty set blocks.
            return undecided;
        }

        // 11FC8F..11FCC3 / 120009..12003D: life is checked by the caller (+0x6E4); these are the other
        // three native admission words of both building member loops.
        private static bool PassesNativeBuildingMemberGate(GameUnit* unit) =>
            unit->r_IsKilledByProjectile == 0 && unit->N000001F6_3 == 0 && unit->r_InterestingTodo1 != 1;

        // FBCB9319 tables: first loop 121FD0/121FB0 (type - 5), command-36 building switch 12202C/122024
        // (type - 0x2D), melee loop 122060/122050. Ranged types fire only at gates and towers; at every
        // other building they enter the melee approach loop (12009E admits them for command 36 only).
        internal static HudBuildingAttackRole ClassifyHudBuildingAttackMember(int unitType, eStructs building, bool manualMelee)
        {
            switch (unitType)
            {
                case (int)eChimps.CHIMP_TYPE_CATAPULT:
                case (int)eChimps.CHIMP_TYPE_TREBUCHET:
                case (int)eChimps.CHIMP_TYPE_MANGONEL:
                case (int)eChimps.CHIMP_TYPE_BALLISTA:
                case (int)eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                    return HudBuildingAttackRole.Direct; // 11FE02
                case (int)eChimps.CHIMP_TYPE_ARCHER:
                case (int)eChimps.CHIMP_TYPE_XBOWMAN:
                case (int)eChimps.CHIMP_TYPE_ARAB_BOW:
                case (int)eChimps.CHIMP_TYPE_ARAB_SLINGER:
                case (int)eChimps.CHIMP_TYPE_ARAB_HORSEMAN:
                case (int)eChimps.CHIMP_TYPE_ARAB_GRENADIER:
                case (int)eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER:
                    return IsHudRangedFortification(building) ? HudBuildingAttackRole.Direct : HudBuildingAttackRole.Approach;
                case (int)eChimps.CHIMP_TYPE_BATTERING_RAM:      // 11FE70 / 1200B1: DECE0 ram slot
                case (int)eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER: // 11FD03 / 120076
                    return HudBuildingAttackRole.Native;
                default:
                    return manualMelee ? HudBuildingAttackRole.Approach : HudBuildingAttackRole.None;
            }
        }

        internal static bool IsHudRangedFortification(eStructs building) =>
            (building >= eStructs.STRUCT_GATE_MAIN && building <= eStructs.STRUCT_GATE_POSTERN) ||
            (building >= eStructs.STRUCT_TOWER1 && building <= eStructs.STRUCT_TOWER5);

        private HudBuildingCursorRule CreateHudBuildingCursorRule(int buildingId, GameBuilding* building)
        {
            // The click's paired ring (DA020 height checks), reduced to distinct approach tiles.
            BuildingApproachCandidate[] pairs = CaptureManualBuildingAttackApproaches(buildingId, building);
            var approaches = new List<int>(pairs.Length);
            foreach (BuildingApproachCandidate pair in pairs)
                if (!approaches.Contains(pair.ApproachTileId)) approaches.Add(pair.ApproachTileId);
            IntPtr tileManager = GameTileManagerAPI.Instance.GetTileManager();
            bool moatPossible = TraversalEnabled && tileManager != IntPtr.Zero &&
                *(int*)((byte*)tileManager + MoatRecordCountOffset) != 0;
            return new HudBuildingCursorRule {
                Approaches = approaches.ToArray(), MoatPossible = moatPossible };
        }

        // Cursor form of TryResolveManualBuildingAttackApproach: same candidates and stage order
        // (start tile, plain same-region shortcut, exact native probe, route graph with moat and ladders),
        // without an active command and without simulation state. A plain dry start whose own E2610
        // answer rejects the approach region skips the exact probe (region-level shortcut, cached).
        private ManualRegionAdmission WitnessHudBuildingApproach(int id, GameUnit* unit, HudBuildingCursorRule rule,
            ref PortalFingerprintCache portalSearch)
        {
            if (IsActiveClimbingTransition(unit))
                return CanReachAfterClimb(id, unit, rule.Approaches, true)
                    ? ManualRegionAdmission.Reachable : ManualRegionAdmission.Excluded;
            if (rule.Approaches.Length == 0) return ManualRegionAdmission.Excluded;
            GetNativeMovementStart(unit, out int startX, out int startY);
            if ((uint)startX >= MapWidth || (uint)startY >= MapWidth) return ManualRegionAdmission.Excluded;
            int start = GameTileManagerAPI.Instance.GetTileId(startX, startY);
            if (!IsValidTileId(start)) return ManualRegionAdmission.Excluded;
            int player = unit->r_ControllableForPlayerId;
            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            bool rules = APIShared.Pathfinding.RouteTileRules.HasRules;
            // Route graph (WEG-05): moat when the member may cross, slotless ladders when it may climb.
            bool dig = rule.MoatPossible && CanDigMoat(unit) || CanClimbSlotlessLadders(unit);
            bool climber = CanUseAssassinClimb(unit);
            int source = pathRegionGrid[start];
            bool plainStart = (tileFlags[start] & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag)) == 0;
            bool regionReject = plainStart && !climber && !dig && surface == RouteSurfaceClass.Any && !rules && source > 0 &&
                originalRegionPairReachability != null && nativePathManager != IntPtr.Zero && CanUseVanillaRegionRejection();
            int mode = unchecked((short)unit->r_PathConnectionMode);
            var shape = (player, source, mode);
            bool memo = regionReject && Array.IndexOf(rule.Approaches, start) < 0;
            if (memo && rule.RegionExcluded.Contains(shape)) return ManualRegionAdmission.Excluded;
            var tiles = GameTileManagerAPI.Instance;
            bool undecided = false, probed = false;
            foreach (int approach in rule.Approaches)
            {
                if (start == approach) return ManualRegionAdmission.Reachable;
                if (!IsAllowedBuildingAttackApproach(player, surface, approach)) continue;
                int target = pathRegionGrid[approach];
                bool plainApproach = (tileFlags[approach] & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag)) == 0;
                if (surface == RouteSurfaceClass.Any && !rules && source > 0 && source == target && plainStart && plainApproach)
                    return ManualRegionAdmission.Reachable;
                if (regionReject && plainApproach && target > 0)
                {
                    var key = (player, source, target, mode);
                    if (!rule.Regions.TryGetValue(key, out bool reachable))
                        rule.Regions[key] = reachable = QueryGroupRegionPreservingState(player, source, target, mode) != 0;
                    // The macro graph proves no dry route; the click's exact probe could not find one either.
                    if (!reachable) continue;
                }
                if (rule.ProbeBudget <= 0) { undecided = true; continue; }
                rule.ProbeBudget--;
                probed = true;
                var position = tiles.GetTileVectorFromId(approach);
                if (ProbeNativeCursorPath(id, position.X, position.Y, false, ref portalSearch, fromMovementStart: true))
                    return ManualRegionAdmission.Reachable;
                if (!dig) continue;
                if (rule.MoatBudget <= 0) { undecided = true; continue; }
                rule.MoatBudget--;
                int remaining = GroupCommandRules.MemberMoatRouteBudget;
                bool refreshed = false;
                // Local UI: cursor pool, never the simulation's rule journal.
                ManualRegionAdmission moat = ClassifyMemberRoute(unit, id, player, position.X, position.Y, cursor: true,
                    fullField: false, ref remaining, ref refreshed, null, out _, out _);
                if (moat == ManualRegionAdmission.Reachable) return ManualRegionAdmission.Reachable;
                undecided |= moat == ManualRegionAdmission.Unknown;
            }
            if (undecided) return ManualRegionAdmission.Unknown;
            if (memo && !probed) rule.RegionExcluded.Add(shape);
            return ManualRegionAdmission.Excluded;
        }
    }
}
