using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Pathfinding.UnitCommands
{
    internal enum ManualRegionAdmission : byte { Unknown, Reachable, Excluded }

    // One authoritative command only. Dry region answers and any qualified moat routes expire with the command.
    internal sealed unsafe class ManualRegionAdmissionBatch
    {
        internal const int Capacity = 10000;
        internal const int HeaderBytes = 32, EntryBytes = 16;
        internal const int RejectedByGateOffset = 13;
        internal struct Member
        {
            internal int Id, Source, Mode;
            internal uint GlobalId;
            internal ManualRegionAdmission Decision;
            internal bool CanCrossMoat;
            // Native admission (11B520/118E00) skips this member by itself; it keeps its order without a gate receipt.
            internal bool NativeSkip;
            internal bool MoveFailed;
            internal int DestinationX, DestinationY;
            // G18: DestinationX/Y is this member's final tile; without it the member keeps the clicked tile.
            internal bool HasDestination;
            internal bool LadderFootDestination;
            // GRP-01 exclusion reason of a rule-decided member (AddDecided); None otherwise.
            internal MemberExclusion Reason;
        }

        internal readonly Member[] Members = new Member[Capacity];
        private readonly int[] memberOrdinals = new int[Capacity + 1];
        internal bool DefaultSlotsPrepared, ExactDestinations, MoatTarget, MoatSlotsPrepared;
        private readonly Dictionary<ulong, ManualRegionAdmission> answers =
            new Dictionary<ulong, ManualRegionAdmission>();
        // Retained with the permanent hook owner; never freed while a stub can read it.
        internal readonly IntPtr NativeState = Marshal.AllocHGlobal(HeaderBytes + (Capacity + 1) * EntryBytes);
        internal int Count, Reachable, Excluded, Queries;
        internal bool Supported, HasMoatMember, HasSpecialMember, HasExcludedMovableMember;
        // A member accepted from a moat start needs the common mover, as the former native fallback did.
        internal bool HasAcceptedMoatStart;
        internal bool HasNativeSkipMember;
        internal long Generation;
        internal int Tribe, X, Y, Player, Epoch, Tick;
        internal long Revision, MoatRuleVersion;
        internal bool CommonEntered;
        internal bool HasFailedMove;
        internal object NativeArguments, MoatRoutes;
        // G18: moat/wet-ladder plans re-proven for a member's slot (id -> plan); MoatRoutes keeps the
        // clicked-tile plans, so a member falling back to the clicked tile still finds its route.
        internal object SlotMoatRoutes;
        internal HashSet<int> AssassinClimbers;
        internal ManualRegionAdmissionBatch Parent;
        internal bool HasQualifiedMoatRoutes => MoatRoutes != null;
        // Members admitted by the slotless ladder stage (MoveRouteStages.SlotlessLadder): their move is
        // redirected to the ladder entry per member, which needs the common mover like a moat route.
        private Dictionary<int, SlotlessLadderApproach> slotlessRoutes;
        internal bool HasSlotlessRoutes => slotlessRoutes?.Count > 0;
        // !HasMoatMember also forces 118E00 when only native-skip members are excluded (checked G18,
        // 11.12.2026: kept). Unforced, 11B520 decides by the leader's E7C40 region, and the leader may be
        // the skipped member; forced, the gate keeps the per-member result and G18 slots spread it.
        internal bool FormationOrder, WallOrder, PatrolLeg;
        internal int DeferredCount;

        // A planned climber owns a slot, but the live native mover must skip it until landing.
        internal bool IsDeferred(int id, uint globalId)
        {
            if (DeferredCount == 0 || id <= 0 || id > Capacity) return false;
            int index = memberOrdinals[id];
            return (uint)index < (uint)Count && Members[index].Id == id && Members[index].GlobalId == globalId &&
                Members[index].Reason == MemberExclusion.ClimbingTransition &&
                Members[index].Decision == ManualRegionAdmission.Reachable;
        }
        internal LadderGroupSlots LadderSlots;
        internal bool RequiresMemberDispatch => Supported && Reachable != 0 &&
            (DeferredCount != 0 || WallOrder || MoatTarget || MoatSlotsPrepared || HasQualifiedMoatRoutes || AssassinClimbers?.Count > 0 || HasAcceptedMoatStart || HasSlotlessRoutes ||
             (Excluded != 0 && (!HasMoatMember || HasExcludedMovableMember || ExactDestinations)));
        internal bool RejectAll => Supported && Count != 0 && Excluded == Count;

        internal ManualRegionAdmissionBatch()
        {
            new Span<byte>((void*)NativeState, HeaderBytes + (Capacity + 1) * EntryBytes).Clear();
        }

        internal void Reset(long generation)
        {
            Count = Reachable = Excluded = Queries = DeferredCount = 0;
            Supported = true; CommonEntered = HasFailedMove = false; Generation = generation;
            LadderSlots = null;
            PatrolLeg = WallOrder = FormationOrder = DefaultSlotsPrepared = ExactDestinations = MoatTarget = MoatSlotsPrepared = false;
            MoatRoutes = SlotMoatRoutes = null; AssassinClimbers?.Clear();
            HasMoatMember = HasSpecialMember = HasExcludedMovableMember = HasAcceptedMoatStart = HasNativeSkipMember = false;
            MoatRuleVersion = -1;
            answers.Clear();
            slotlessRoutes?.Clear();
        }

        internal void Add(int id, uint globalId, int source, int mode, bool ordinary, bool movable, bool canCrossMoat = false)
        {
            if (Count == Capacity) { Supported = false; return; }
            Members[Count++] = new Member { Id = id, GlobalId = globalId, Source = source, Mode = mode,
                Decision = movable ? ManualRegionAdmission.Unknown : ManualRegionAdmission.Excluded, CanCrossMoat = canCrossMoat,
                NativeSkip = !movable };
            HasNativeSkipMember |= !movable;
            HasMoatMember |= canCrossMoat;
            if (!ordinary || id <= 0 || id > Capacity || globalId == 0 || source <= 0)
                Supported = false;
            else memberOrdinals[id] = Count - 1;
        }

        // GRP-01: a member decided by GroupCommandRules. Its own state never changes Supported;
        // only a full table does (NamedGroupException.CapacityExceeded).
        internal void AddDecided(int id, uint globalId, ManualRegionAdmission decision, MemberExclusion reason, bool canCrossMoat)
        {
            if (Count == Capacity || id <= 0 || id > Capacity) { Supported = false; return; }
            if (decision != ManualRegionAdmission.Reachable) decision = ManualRegionAdmission.Excluded;
            bool nativeSkip = reason == MemberExclusion.NotGroupCommandable || reason == MemberExclusion.StationarySiege ||
                reason == MemberExclusion.NativeGroupMark || reason == MemberExclusion.NativeExcludedState;
            Members[Count++] = new Member { Id = id, GlobalId = globalId, Decision = decision, CanCrossMoat = canCrossMoat,
                NativeSkip = decision != ManualRegionAdmission.Reachable && nativeSkip,
                Reason = decision == ManualRegionAdmission.Reachable && reason != MemberExclusion.ClimbingTransition
                    ? MemberExclusion.None : reason };
            if (decision == ManualRegionAdmission.Reachable && reason == MemberExclusion.ClimbingTransition) DeferredCount++;
            HasNativeSkipMember |= decision != ManualRegionAdmission.Reachable && nativeSkip;
            memberOrdinals[id] = Count - 1;
            HasMoatMember |= canCrossMoat;
            if (decision == ManualRegionAdmission.Reachable) Reachable++;
            else
            {
                Excluded++;
                // Members that native admission would skip anyway do not force the common mover.
                HasExcludedMovableMember |= !nativeSkip;
            }
        }

        // One E2610 answer per (player, source, target, mode) for this command.
        internal bool QueryRegion(int player, int source, int target, int mode, Func<int, int, int, int, int> query)
        {
            ulong key = unchecked((ushort)player | ((ulong)(ushort)source << 16) |
                ((ulong)(ushort)target << 32) | ((ulong)(ushort)mode << 48));
            if (!answers.TryGetValue(key, out ManualRegionAdmission answer))
            {
                Queries++;
                answer = query(player, source, target, mode) != 0 ? ManualRegionAdmission.Reachable : ManualRegionAdmission.Excluded;
                answers.Add(key, answer);
            }
            return answer == ManualRegionAdmission.Reachable;
        }

        internal void Evaluate(int player, int target, Func<int, int, int, int, int> query,
            Func<int, ManualRegionAdmission> checkMoat = null, Func<Member, bool> checkDryLadder = null)
        {
            if (!Supported || Count == 0 || target <= 0) { Supported = false; return; }
            for (int i = 0; i < Count; i++)
            {
                Member member = Members[i];
                if (member.Decision != ManualRegionAdmission.Excluded)
                {
                    if (member.Source == target) member.Decision = ManualRegionAdmission.Reachable;
                    else
                    {
                        ulong key = unchecked((ushort)player | ((ulong)(ushort)member.Source << 16) |
                            ((ulong)(ushort)target << 32) | ((ulong)(ushort)member.Mode << 48));
                        if (!answers.TryGetValue(key, out member.Decision))
                        {
                            Queries++;
                            member.Decision = query(player, member.Source, target, member.Mode) != 0
                                ? ManualRegionAdmission.Reachable : ManualRegionAdmission.Excluded;
                            answers.Add(key, member.Decision);
                        }
                        // A supplemental ladder choice carries this actor's rank, profile and physical legs.
                        // Retain the original region rejection in the shared answer cache.
                        if (member.Decision == ManualRegionAdmission.Excluded && checkDryLadder?.Invoke(member) == true)
                            member.Decision = ManualRegionAdmission.Reachable;
                        if (member.Decision == ManualRegionAdmission.Excluded && member.CanCrossMoat)
                        {
                            member.Decision = checkMoat?.Invoke(member.Id) ?? ManualRegionAdmission.Unknown;
                            if (member.Decision == ManualRegionAdmission.Unknown) { Supported = false; return; }
                        }
                    }
                    HasExcludedMovableMember |= member.Decision == ManualRegionAdmission.Excluded;
                }
                Members[i] = member;
                if (member.Decision == ManualRegionAdmission.Excluded) Excluded++; else Reachable++;
            }
        }

        // Patrol split: rule-excluded members that leave the patrolling tribe (GroupCommandRules.LeavesTribeForPatrol),
        // as (unit id, global id) in ascending unit-id order.
        internal void CollectPatrolLeavers(List<KeyValuePair<int, uint>> leavers)
        {
            for (int i = 0; i < Count; i++)
            {
                Member member = Members[i];
                if (member.Decision == ManualRegionAdmission.Excluded && GroupCommandRules.LeavesTribeForPatrol(member.Reason))
                    leavers.Add(new KeyValuePair<int, uint>(member.Id, member.GlobalId));
            }
            leavers.Sort((a, b) => a.Key.CompareTo(b.Key));
        }

        // Patrol split: the given excluded members left the tribe before any native write, so this
        // command no longer concerns them. The counters then equal a fresh rule evaluation of the
        // remaining tribe (each member's decision is independent of the others, GRP-01). Before Publish.
        internal void RemoveMembers(HashSet<int> ids)
        {
            int kept = 0;
            Reachable = Excluded = 0;
            HasExcludedMovableMember = HasNativeSkipMember = HasMoatMember = false;
            for (int i = 0; i < Count; i++)
            {
                Member member = Members[i];
                if (ids.Contains(member.Id)) { memberOrdinals[member.Id] = -1; continue; }
                Members[kept] = member;
                memberOrdinals[member.Id] = kept++;
                HasMoatMember |= member.CanCrossMoat;
                if (member.Decision == ManualRegionAdmission.Reachable) Reachable++;
                else
                {
                    Excluded++;
                    HasNativeSkipMember |= member.NativeSkip;
                    HasExcludedMovableMember |= !member.NativeSkip;
                }
            }
            Count = kept;
        }

        internal void Publish(IntPtr threadToken, IntPtr unitManager)
        {
            byte* state = (byte*)NativeState;
            *(IntPtr*)state = threadToken; *(IntPtr*)(state + 8) = unitManager;
            *(long*)(state + 16) = Tribe; *(long*)(state + 24) = Generation;
            for (int i = 0; i < Count; i++)
            {
                Member member = Members[i];
                if (member.Decision != ManualRegionAdmission.Excluded && member.Reason != MemberExclusion.ClimbingTransition) continue;
                byte* entry = state + HeaderBytes + member.Id * EntryBytes;
                *(long*)entry = Generation; *(uint*)(entry + 8) = member.GlobalId;
                entry[12] = (byte)ManualRegionAdmission.Excluded;
                entry[RejectedByGateOffset] = 0;
            }
        }

        // Fighting members (GRP-01: as in Vanilla, they get the order, fight to the end, then follow).
        // Vanilla's ordinary group move 11B520 also orders members in melee (AI state 0x6A): its second
        // member loop writes the engage pause +0x92A = -4 x +0x9A4 (0x11BF63..0x11BF80), state 0x65 and
        // the route to +0x744. The contact step 195170 re-engages after the pause and saves 0x65 in +0x91E
        // (193B80); when the fight ends, 1853F0 -> 1976C0 restores it and replans to +0x744/+0x746.
        // The forced member dispatch runs 118E00, which skips state 0x6A (0x118F28) and so dropped the
        // order. For an admitted member that passes every other 118E00 predicate this writes exactly
        // 11B520's 0x6A-specific bytes, so 118E00 orders it like 11B520. Excluded members, native skips
        // and members 118E00 skips anyway stay untouched. Simulation context, called right before 118E00:
        // 196280/117820 read no other unit's AI state (FBCB9319 closure), so the earlier write is exact.
        internal const int MeleeAiState = 0x6A, MilitaryWalkAiState = 0x65;
        // Hash-bound contract (FBCB9319), validated at install against the unmodified load image.
        internal const int CommonMovePredicatesRva = 0x118EE9, MeleeMemberWritesRva = 0x11BF63;
        internal static readonly byte[] CommonMovePredicateBytes = ParseHex(
            "664283BC29E406000002 0F85C5000000 664283BC29F808000000 0F85B5000000 " +
            "664283BC29F608000000 0F85A5000000 4280BC296B0A000000 0F8596000000 " +
            "664283BC29180900006A 0F8486000000 664283BC299E0A000000 747A 664283BC29EC06000001 746E");
        internal static readonly byte[] MeleeMemberWriteBytes = ParseHex(
            "6683FE6A 7520 4969D890040000 420FB78413A4090000 66F7D8 66C1E002 " +
            "66428984132A090000 33C9 B865000000 664289841318090000");

        private static byte[] ParseHex(string text)
        {
            string hex = text.Replace(" ", "");
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }

        internal int PrepareCombatMembersForCommonMove(IntPtr unitManager)
        {
            if (unitManager == IntPtr.Zero) return 0;
            int prepared = 0;
            for (int i = 0; i < Count; i++)
            {
                Member member = Members[i];
                if (member.Decision != ManualRegionAdmission.Reachable || member.Id <= 0 || member.Id > Capacity) continue;
                byte* unit = (byte*)unitManager + (long)member.Id * 0x490;
                // 118E00's predicates 0x118EE9..0x118F4E (raw unit-manager offsets, as the gate reads them).
                if (*(uint*)(unit + 0x6F0) != member.GlobalId || *(ushort*)(unit + 0x930) != (ushort)Tribe ||
                    *(short*)(unit + 0x918) != MeleeAiState || *(short*)(unit + 0x6E4) != 2 ||
                    *(short*)(unit + 0x8F8) != 0 || *(short*)(unit + 0x8F6) != 0 || unit[0xA6B] != 0 ||
                    *(short*)(unit + 0xA9E) == 0 || *(short*)(unit + 0x6EC) == 1) continue;
                // 0x11BF70: movzx +0x9A4; neg ax; shl ax,2 (16-bit wrap).
                *(ushort*)(unit + 0x92A) = unchecked((ushort)(-*(ushort*)(unit + 0x9A4) << 2));
                *(short*)(unit + 0x918) = MilitaryWalkAiState;
                prepared++;
            }
            return prepared;
        }

        internal void EvaluateExact(Func<int, ManualRegionAdmission> classify)
        {
            if (!Supported || Count == 0) { Supported = false; return; }
            ExactDestinations = true;
            for (int i = 0; i < Count; i++)
            {
                Member member = Members[i];
                if (member.Decision != ManualRegionAdmission.Excluded) member.Decision = classify(member.Id);
                if (member.Decision == ManualRegionAdmission.Unknown) { Supported = false; return; }
                Members[i] = member;
                if (member.Decision == ManualRegionAdmission.Reachable) Reachable++; else Excluded++;
            }
        }

        internal void SetSlotlessRoute(int id, SlotlessLadderApproach route)
        {
            slotlessRoutes ??= new Dictionary<int, SlotlessLadderApproach>();
            slotlessRoutes[id] = route;
        }

        internal bool TryGetSlotlessRoute(int id, uint globalId, out SlotlessLadderApproach route)
        {
            route = default;
            if (!Supported || slotlessRoutes == null || id <= 0 || id > Capacity) return false;
            int ordinal = memberOrdinals[id];
            if ((uint)ordinal >= (uint)Count) return false;
            Member member = Members[ordinal];
            return member.Id == id && member.GlobalId == globalId && member.Decision == ManualRegionAdmission.Reachable &&
                !(member.HasDestination && member.LadderFootDestination) &&
                slotlessRoutes.TryGetValue(id, out route);
        }

        internal bool HasSlotlessRoute(int id) => slotlessRoutes?.ContainsKey(id) == true;

        internal bool IsExcluded(int id, uint globalId)
        {
            if (!Supported || id <= 0 || id > Capacity) return false;
            // The managed consumer is not in a unit hot loop; use the same stamped table.
            byte* entry = (byte*)NativeState + HeaderBytes + id * EntryBytes;
            return *(long*)entry == Generation && *(uint*)(entry + 8) == globalId &&
                entry[12] == (byte)ManualRegionAdmission.Excluded;
        }

        internal bool WasRejectedByGate(int id, uint globalId)
        {
            if (id <= 0 || id > Capacity) return false;
            byte* entry = (byte*)NativeState + HeaderBytes + id * EntryBytes;
            return *(long*)entry == Generation && *(uint*)(entry + 8) == globalId &&
                entry[RejectedByGateOffset] != 0;
        }

        // G12: a member keeps its previous order (and Shift queue) when the gate rejected it or native
        // admission skips it by itself. Every other member received the new order.
        internal bool KeepsPreviousOrder(int id, uint globalId)
        {
            if (IsDeferred(id, globalId)) return false;
            if (WasRejectedByGate(id, globalId)) return true;
            if (id <= 0 || id > Capacity) return false;
            int ordinal = memberOrdinals[id];
            return (uint)ordinal < (uint)Count && Members[ordinal].Id == id && Members[ordinal].GlobalId == globalId &&
                Members[ordinal].NativeSkip;
        }

        internal void RecordMarchMoveResult(int id, long result)
        {
            if (!CommonEntered || id <= 0 || id > Capacity) return;
            int ordinal = memberOrdinals[id];
            if ((uint)ordinal >= (uint)Count || Members[ordinal].Id != id ||
                Members[ordinal].Decision != ManualRegionAdmission.Reachable) return;
            Members[ordinal].MoveFailed = result != 1;
            HasFailedMove |= result != 1;
        }

        internal bool ExcludesFromMarchPace(int id, uint globalId)
        {
            if (KeepsPreviousOrder(id, globalId)) return true;
            if (!HasFailedMove || id <= 0 || id > Capacity) return false;
            int ordinal = memberOrdinals[id];
            return (uint)ordinal < (uint)Count && Members[ordinal].Id == id &&
                Members[ordinal].GlobalId == globalId && Members[ordinal].MoveFailed;
        }

        internal bool TryGetDefaultDestination(int id, uint globalId, out int x, out int y)
        {
            x = y = 0;
            if (!Supported || id <= 0 || id > Capacity) return false;
            int ordinal = memberOrdinals[id];
            if ((uint)ordinal >= (uint)Count) return false;
            Member member = Members[ordinal];
            if (member.Id != id || member.GlobalId != globalId || member.Decision != ManualRegionAdmission.Reachable) return false;
            if (!DefaultSlotsPrepared && !member.HasDestination) return false;
            x = member.HasDestination ? member.DestinationX : X; y = member.HasDestination ? member.DestinationY : Y;
            return true;
        }

        // G18: a route bound at admission (moat/ladder route, climbing Assassin) belongs to the member's
        // final tile: its re-proven slot, or the clicked tile when it received none.
        internal bool IsMemberDestination(int id, int x, int y)
        {
            if (id > 0 && id <= Capacity)
            {
                int ordinal = memberOrdinals[id];
                if ((uint)ordinal < (uint)Count && Members[ordinal].Id == id && Members[ordinal].HasDestination)
                    return Members[ordinal].DestinationX == x && Members[ordinal].DestinationY == y;
            }
            return X == x && Y == y;
        }

        internal void SetMemberDestination(int id, int x, int y)
        {
            if (id <= 0 || id > Capacity) return;
            int ordinal = memberOrdinals[id];
            if ((uint)ordinal >= (uint)Count || Members[ordinal].Id != id) return;
            Members[ordinal].DestinationX = x; Members[ordinal].DestinationY = y;
            Members[ordinal].HasDestination = true;
        }
    }
}
