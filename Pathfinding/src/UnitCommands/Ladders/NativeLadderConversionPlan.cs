namespace Pathfinding.UnitCommands
{
    // WEG-05 (user decision 13.12.2026): at the native world restore of a map, an editor map or a save, every installed
    // native ladder (portal type 1) becomes a slotless ladder once, so the route graph sees every ladder. Pure decision
    // for one portal record; SlotlessLadderRuntime.ConvertNativeLadders reads the live state and applies it.
    // Audit FBCB9319 (PORTAL_TABLE.md, 2026-12-13): a record is freed like 0xDE090 (whole 0x204 entry zeroed, 0xF4540
    // skips state 0 and lowers [0] in its next pass); the ladderman's own record id (+0x28E typed, raw +0x8EA, written
    // by 0xD8510, cleared by 0x195110, read only by the spearman search 0x18E760) is cleared like 0x195110 does.
    internal enum NativeLadderConversionDecision
    {
        Convert,
        NotLadder,
        StaleSubject,
        NotInstalled,
        PortalMismatch,
        Registered,
        Selected,
        AlreadySlotless
    }

    internal readonly struct NativeLadderRecordView
    {
        internal NativeLadderRecordView(int index, bool active, bool ladderClass, int buildingId, int unitId, int registered)
        {
            Index = index; Active = active; LadderClass = ladderClass; BuildingId = buildingId; UnitId = unitId; Registered = registered;
        }
        internal readonly int Index, BuildingId, UnitId, Registered;
        internal readonly bool Active, LadderClass;
    }

    internal readonly struct NativeLaddermanView
    {
        internal NativeLaddermanView(bool subjectMatches, bool installed, int portalId)
        {
            SubjectMatches = subjectMatches; Installed = installed; PortalId = portalId;
        }
        // Alive ladderman whose global id equals the record's subject.
        internal readonly bool SubjectMatches;
        // State 3 with foot marker and crest wall (SlotlessLadderGeometry.TryReadInstalled).
        internal readonly bool Installed;
        internal readonly int PortalId;
    }

    internal static class NativeLadderConversionPlan
    {
        // selectedByAUnit: some living unit holds this record as its selected portal (approach registered by 0xDF720 or
        // climb in 0x1988F0/0x19AB10). Such a ladder stays native for this mission: freeing the record under a
        // registered climber would retire it mid-route (0x19AB10 compares the live serial).
        internal static NativeLadderConversionDecision Decide(in NativeLadderRecordView record, in NativeLaddermanView ladderman,
            bool selectedByAUnit, bool alreadySlotless)
        {
            if (!record.Active || !record.LadderClass || record.BuildingId != 0 || record.UnitId <= 0)
                return NativeLadderConversionDecision.NotLadder;
            if (!ladderman.SubjectMatches) return NativeLadderConversionDecision.StaleSubject;
            if (!ladderman.Installed) return NativeLadderConversionDecision.NotInstalled;
            if (ladderman.PortalId != record.Index) return NativeLadderConversionDecision.PortalMismatch;
            if (alreadySlotless) return NativeLadderConversionDecision.AlreadySlotless;
            if (record.Registered != 0) return NativeLadderConversionDecision.Registered;
            if (selectedByAUnit) return NativeLadderConversionDecision.Selected;
            return NativeLadderConversionDecision.Convert;
        }
    }
}
