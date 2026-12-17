using System;

namespace Pathfinding.UnitCommands
{
    // Anforderungen GRP-01: the single per-member rule for group commands.
    // A member receives a command in a group exactly when it would receive it as a single
    // selection in the same state. Cursor witnesses, click admission, formation previews and
    // due queue entries all ask this plan; group size, selection order, the leader and the
    // state of OTHER members never change one member's decision. A member state that cannot
    // be decided excludes only that member. Whole-group native handling is only allowed for a
    // NamedGroupException; every such fallback names its value at the call site.
    internal enum MemberExclusion : byte
    {
        None,
        NotLiving,
        NotControlled,
        OtherTribe,
        // Native +0x442 (N000000DB) is zero: 118E00/11B520 never admit this member.
        NotGroupCommandable,
        // Trebuchet, Mangonel, stationary Ballista: 11B520 and the 1811A0 cursor gate skip them.
        StationarySiege,
        // +0x428 AI preselection mark: 11B520 skips the member (GROUP_MOVE_EXCLUSION_MARK).
        NativeGroupMark,
        // AI state 207: 11B520 skips the member (FIRE_EFFECTS admission list).
        NativeExcludedState,
        // 19B1B0 would first normalize the record; its route cannot be predicted.
        IncoherentPosition,
        TargetSurface,
        Unreachable,
        // A bounded search could not decide this member. Only this member keeps its order.
        RouteUndecided,
        // Submitted separately at the first safe landing, never by the native group mover.
        ClimbingTransition
    }

    [Flags]
    internal enum MoveMemberTraits : uint
    {
        None = 0,
        Living = 1 << 0,
        Controlled = 1 << 1,
        InTribe = 1 << 2,
        GroupCommandable = 1 << 3,
        StationarySiege = 1 << 4,
        NativeGroupMark = 1 << 5,
        NativeExcludedState = 1 << 6,
        CoherentPosition = 1 << 7,
        StartInMoat = 1 << 8,
        StartOnStructure = 1 << 9,
        CanCrossMoat = 1 << 10,
        Climber = 1 << 11,
        SameRegion = 1 << 12,
        OnWall = 1 << 13,
        TargetSurfaceAllowed = 1 << 14,
        // The unit class may climb a slotless ladder and the mission has installed ones (route graph edge Ladder).
        LadderClimber = 1 << 15
    }

    [Flags]
    internal enum MoveRouteStages : byte
    {
        None = 0,
        // Equal positive path components need no search (E2CA0 accepts them directly).
        SameRegion = 1,
        // E2610 macro query of the member's own start component and route mode.
        RegionQuery = 2,
        // 18E1E0 from the 196280 start, including registered ladders and Assassin climbing.
        NativeProbe = 4,
        // The route graph (Anforderungen WEG-05): dry, own/allied moat and slotless ladder edges in one
        // search, in any order and number. Its first stage is published; the landing replan continues.
        GraphRoute = 8
    }

    // The only reasons that keep native whole-group handling for a command.
    internal enum NamedGroupException : byte
    {
        None,
        // Improved manual commands are switched off: Vanilla (plus traversal) is the single-unit rule too.
        ManualCommandsDisabled,
        // Not a player order (AI, internal replan/rescue, editor AI tribe without player frame).
        NonPlayerCommand,
        // Target tile is outside the map, unavailable or has no path component: Vanilla rejects every member.
        InvalidTarget,
        // More members than the stamped native exclusion table can hold (ManualRegionAdmissionBatch.Capacity).
        CapacityExceeded,
        // Another mod registered an unrestricted PCL transform at the APIShared broker; native region
        // answers may then depend on state outside the rule's keys (CanUseVanillaRegionRejection).
        ForeignRegionTransform,
        // The native tribe has no living controlled leader. The 118E00 entry (E7C40/117BC0 answers)
        // is bound to the leader's tile, so the per-member gate cannot be entered for this order.
        NativeLeaderUnavailable,
        // A completed moat tile as destination keeps the owner-safe digger routing of the traversal
        // provider (BEF-05). Its per-member exclusion is not yet part of this rule.
        MoatTileTarget,
        // Attack on a moving enemy unit: an exact per-member check costs up to ~1 s at 2,501 units
        // (Anforderungen ANG-02, user decision 11.12.2026). Native leader handling stays.
        MovingUnitTarget,
        // Patrol split failed (no free tribe slot, a member could not be moved): the whole patrol order runs
        // natively. A patrol shares one native progression per tribe: 11A980 advances a waypoint only when
        // 1178D0 sees EVERY living member idle (188340: not walking, or standing on its route end), so an
        // excluded member that keeps a longer old order would hold the loop. Admitted patrols therefore move
        // the excluded members into one own tribe with their previous order (PatrolMemberSplit).
        PatrolSplitUnavailable,
        // The Lord at his own Keep uses Vanilla's Lord/Keep interaction (BEF-06).
        LordKeepInteraction
    }

    internal static class GroupCommandRules
    {
        // Route graph work of one member: each lookup and each stage length written. A shared budget let one long route undecide every later member
        // of the same command (former group fallback). The reverse fields themselves belong to their
        // target and are shared by all members; their expansion is bounded per field by the map, not
        // charged here, so a far member is decided like a near one, in any member order (GRP-01).
        internal const int MemberMoatRouteBudget = 32768;

        // G18: exact native probes that move climbing Assassins from the clicked tile to their own slot,
        // per command in dispatch order. A climbing route has no stored path to extend; the bound keeps a
        // large Assassin group from repeating a map-wide climb search per member. Later climbers keep the
        // clicked tile, which their admission already proved.
        internal const int MemberSlotClimbProofs = 32;

        internal static bool Has(this MoveMemberTraits traits, MoveMemberTraits flag) => (traits & flag) == flag;

        // Patrol split (GRP-01, user decision 12.12.2026, option A): excluded living members of the tribe that
        // the rule excluded for their route or position leave the patrolling tribe and keep their previous
        // order in an own tribe. Members that native admission skips by itself (+0x442, siege, +0x428, 207)
        // stay, as in Vanilla; dead, foreign and uncontrolled records are no movable tribe members.
        internal static bool LeavesTribeForPatrol(MemberExclusion reason) =>
            reason == MemberExclusion.IncoherentPosition || reason == MemberExclusion.TargetSurface ||
            reason == MemberExclusion.Unreachable || reason == MemberExclusion.RouteUndecided;

        // Identity and native command permission, before any route question.
        internal static MemberExclusion GateMove(MoveMemberTraits traits)
        {
            if (!traits.Has(MoveMemberTraits.Living)) return MemberExclusion.NotLiving;
            if (!traits.Has(MoveMemberTraits.Controlled)) return MemberExclusion.NotControlled;
            if (!traits.Has(MoveMemberTraits.InTribe)) return MemberExclusion.OtherTribe;
            if (traits.Has(MoveMemberTraits.StationarySiege)) return MemberExclusion.StationarySiege;
            if (!traits.Has(MoveMemberTraits.GroupCommandable)) return MemberExclusion.NotGroupCommandable;
            if (traits.Has(MoveMemberTraits.NativeGroupMark)) return MemberExclusion.NativeGroupMark;
            if (traits.Has(MoveMemberTraits.NativeExcludedState)) return MemberExclusion.NativeExcludedState;
            if (!traits.Has(MoveMemberTraits.CoherentPosition)) return MemberExclusion.IncoherentPosition;
            if (!traits.Has(MoveMemberTraits.TargetSurfaceAllowed)) return MemberExclusion.TargetSurface;
            return MemberExclusion.None;
        }

        // A member needs the exact native path whenever the macro region answer cannot decide
        // its own case: structure endpoints, a start on a structure or in a moat, or a climber
        // that would have to leave its component or start on a wall.
        internal static bool NeedsNativeProbe(MoveMemberTraits traits, bool structureTarget) =>
            structureTarget || traits.Has(MoveMemberTraits.StartOnStructure) ||
            traits.Has(MoveMemberTraits.StartInMoat) ||
            (traits.Has(MoveMemberTraits.Climber) &&
             (!traits.Has(MoveMemberTraits.SameRegion) || traits.Has(MoveMemberTraits.OnWall)));

        // Ordered stages for one member; the first accepting stage decides. A moat search that
        // cannot decide falls through to the native probe of the same member.
        internal static MoveRouteStages PlanMove(MoveMemberTraits traits, bool structureTarget)
        {
            MoveRouteStages stages = MoveRouteStages.None;
            if (NeedsNativeProbe(traits, structureTarget)) stages |= MoveRouteStages.NativeProbe;
            else stages |= MoveRouteStages.SameRegion | MoveRouteStages.RegionQuery;
            // One graph for every obstacle: a member that may cross a moat or climb a ladder asks it.
            if (traits.Has(MoveMemberTraits.CanCrossMoat) || traits.Has(MoveMemberTraits.LadderClimber))
                stages |= MoveRouteStages.GraphRoute;
            return stages;
        }

        // Members proven only by the exact probe. Since G18 this no longer withholds slots: every member
        // gets its own (surface-filtered for structure targets, re-proven when route-bound). The flag
        // keeps the common mover for mixed exact groups and the clicked tile when no slot can be built.
        // StartOnStructure with a ground target stays (G18 check 11.12.2026): dropping it would release
        // 118E00 for such groups whenever only native-skip members are excluded, which is not shown exact.
        internal static bool RequiresExactDestination(MoveMemberTraits traits, bool structureTarget) =>
            structureTarget || traits.Has(MoveMemberTraits.StartOnStructure) ||
            (traits.Has(MoveMemberTraits.Climber) &&
             (!traits.Has(MoveMemberTraits.SameRegion) || traits.Has(MoveMemberTraits.OnWall)));
    }
}
