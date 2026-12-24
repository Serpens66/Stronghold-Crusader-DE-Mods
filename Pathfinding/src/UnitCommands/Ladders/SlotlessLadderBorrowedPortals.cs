using APIShared.Pathfinding;
using System;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class SlotlessLadderRuntime
    {
        private static void BorrowNativeLadders(Session session)
        {
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            for (int id = 1; id < records.Length; id++)
            {
                ref PathConnectionRecord record = ref records[id];
                if (record.r_IsActive == 0 || record.r_ConnectionClass != PathConnectionClass.LadderClimb ||
                    record.r_IsEnabledOrOpen == 0 || record.r_RecordGlobalId == 0 ||
                    !LadderGeometry.TryReadInstalled(record.r_UnitId, record.r_SubjectGlobalId, out var geometry) ||
                    !MatchesBorrowedGeometry(ref record, geometry))
                    continue;
                // The native portal and ladderman stay entirely native, including in an editor save.
                if (session.Ladders.TryAdd(record.r_UnitId,
                    new SlotlessLadderRecord(record.r_UnitId, record.r_SubjectGlobalId, record.r_RecordGlobalId, id)))
                    session.HasBorrowedPortals = true;
            }
        }

        private static bool MatchesBorrowedGeometry(ref PathConnectionRecord record, LadderGeometry geometry) =>
            (record.r_EntryTilePositionX, record.r_EntryTilePositionY) == geometry.FootPosition &&
            (record.r_ExitTilePositionX, record.r_ExitTilePositionY) == geometry.CrestPosition;

        private static bool IsLiveLadderRecord(SlotlessLadderRecord ladder)
        {
            if (ladder.NativePortalId == 0) return true;
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            return (uint)ladder.NativePortalId < (uint)records.Length && MatchesBorrowedRecord(ladder, ref records[ladder.NativePortalId]);
        }

        private static bool MatchesBorrowedRecord(SlotlessLadderRecord ladder, ref PathConnectionRecord record) =>
            record.r_IsActive != 0 && record.r_IsEnabledOrOpen != 0 &&
            record.r_ConnectionClass == PathConnectionClass.LadderClimb && record.r_UnitId == ladder.Id &&
            record.r_SubjectGlobalId == ladder.GlobalId && record.r_RecordGlobalId == ladder.Serial;

        private static int ReadParticipants(SlotlessLadderRecord ladder)
        {
            if (ladder.NativePortalId == 0) return ladder.Participants;
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            return MatchesBorrowedRecord(ladder, ref records[ladder.NativePortalId])
                ? ladder.Participants + records[ladder.NativePortalId].r_RegisteredUnitCount : NativeReservationLimit;
        }

        private bool TryEnterBorrowedPortal(Session session, IntPtr manager, int id, GameUnit* actor,
            SlotlessLadderApproach route, LadderGeometry geometry, NativeLadderHooks.EnterDelegate enter)
        {
            var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            ushort portal = checked((ushort)route.Ladder.NativePortalId);
            ref PathConnectionRecord record = ref records[portal];
            if (!MatchesBorrowedRecord(route.Ladder, ref record) ||
                !MatchesBorrowedGeometry(ref record, geometry))
            {
                Release(session, id, route);
                return false;
            }

            // Same reservation fields as 0xF4630 for a type-1 record, but acquired only when the actor
            // is at the entry. 0xF4760 releases this reservation via the regular native lifetime check.
            int slot = 0;
            while (slot < NativeReservationLimit && record.r_RegisteredUnitIds[slot] != 0) slot++;
            if (record.r_RegisteredUnitCount >= NativeReservationLimit || slot == NativeReservationLimit)
            {
                route.Reserved = false;
                route.Ladder.Participants--;
                route.WaitingNode = session.Waiting.AddFirst(id);
                route.Ladder.WaitingParticipants++;
                return false;
            }

            uint oldSerial = actor->r_SelectedConnectionRecordGlobalId;
            ushort oldDirection = actor->N000000A6;
            ushort oldX = actor->r_TargetTilePositionX2, oldY = actor->r_TargetTilePositionY2;
            record.r_RegisteredUnitCount++;
            record.r_RegisteredUnitIds[slot] = id;
            record.r_RegisteredUnitGlobalIds[slot] = route.ActorGlobalId;
            actor->r_SelectedConnectionRecordId = portal;
            actor->r_SelectedConnectionRecordGlobalId = record.r_RecordGlobalId;
            actor->N000000A6 = (ushort)(route.EntryTile == geometry.Crest ? 1 : 0);
            actor->r_TargetTilePositionX2 = (ushort)route.TargetX;
            actor->r_TargetTilePositionY2 = (ushort)route.TargetY;
            if (enter(manager, id, ref record) != 0)
            {
                Release(session, id, route);
                return true;
            }

            record.r_RegisteredUnitCount--;
            record.r_RegisteredUnitIds[slot] = 0;
            record.r_RegisteredUnitGlobalIds[slot] = 0;
            actor->r_SelectedConnectionRecordId = 0;
            actor->r_SelectedConnectionRecordGlobalId = oldSerial;
            actor->N000000A6 = oldDirection;
            actor->r_TargetTilePositionX2 = oldX;
            actor->r_TargetTilePositionY2 = oldY;
            Release(session, id, route);
            return false;
        }
    }
}
