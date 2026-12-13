using System;
using System.Collections.Generic;
using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class SlotlessLadderRuntime
    {
        // Typed GameUnit offset of the ladderman's own portal record id (raw +0x8EA; writer 0xD8510, clearer 0x195110,
        // only reader 0x18E760 -> 0xE2C60, which answers portal id 0 through IsDefendable). Hash-bound with the ladder
        // hooks (UpdateToNewDLL.md, slotless-ladder conversion).
        private const int LaddermanPortalIdOffset = 0x28E;
        private readonly HashSet<int> selectedPortals = new HashSet<int>();

        // WEG-05 (user decision 13.12.2026): runs once in the native world restore of the loaded map, editor map or save,
        // after the slotless state of this mission is published and before any simulation tick or command. Every peer
        // restores the same native state and decides with the same admission (Restore returns earlier without the
        // multiplayer agreement), so the conversion is deterministic. Native ladders appear in map files placed in the
        // editor (test_pathfinding.map: records 1..5) and in older saves; after a skirmish slot remap their records still
        // carry the map player as owner (0xCFE00 does not touch the path manager), the slotless record reads the
        // ladderman's current owner instead.
        private void ConvertNativeLadders(Session session)
        {
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            selectedPortals.Clear();
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit != null && unit->r_SelectedConnectionRecordId != 0 && UnitAccess.IsReallyAlive(unit))
                    selectedPortals.Add(unit->r_SelectedConnectionRecordId);
            }

            int converted = 0;
            List<string> kept = null;
            for (int index = 1; index < records.Length; index++)
            {
                ref PathConnectionRecord record = ref records[index];
                if (record.r_IsActive == 0) continue;
                var view = new NativeLadderRecordView(index, record.r_IsActive != 0,
                    record.r_ConnectionClass == PathConnectionClass.LadderClimb, record.r_BuildingId, record.r_UnitId,
                    record.r_RegisteredUnitCount);
                GameUnit* ladderman = null;
                bool subject = view.LadderClass && view.UnitId > 0 &&
                    UnitAccess.TryGetById(view.UnitId, out ladderman, out _) && ladderman != null &&
                    UnitAccess.IsReallyAlive(ladderman) && ladderman->r_GlobalId == record.r_SubjectGlobalId;
                var unitView = subject
                    ? new NativeLaddermanView(true,
                        SlotlessLadderGeometry.TryReadInstalled(view.UnitId, record.r_SubjectGlobalId, out _),
                        *(ushort*)((byte*)ladderman + LaddermanPortalIdOffset))
                    : default;
                var decision = NativeLadderConversionPlan.Decide(view, unitView, selectedPortals.Contains(index),
                    session.Ladders.ContainsKey(view.UnitId));
                if (decision == NativeLadderConversionDecision.NotLadder) continue;
                if (decision != NativeLadderConversionDecision.Convert)
                {
                    (kept ??= new List<string>()).Add($"{index}:{view.UnitId}:{decision}");
                    continue;
                }
                uint global = record.r_SubjectGlobalId;
                // 0xDE090 semantics: the whole entry; 0xF4540 skips it and lowers [0] in its next pass.
                record = default;
                // 0x195110 semantics for the ladderman's record id; the foot marker 0x800000 and state 3 stay, they are
                // exactly what the slotless placement (bridge of 0x1950B0 without 0xD8510) leaves.
                *(ushort*)((byte*)ladderman + LaddermanPortalIdOffset) = 0;
                session.Ladders[view.UnitId] = new SlotlessLadderRecord(view.UnitId, global, ++session.NextSerial);
                converted++;
            }
            selectedPortals.Clear();
            if (converted != 0 || kept != null)
                note($"SLOTLESS_NATIVE_CONVERTED mission={session.Id} converted={converted} kept=[{(kept == null ? "" : string.Join(",", kept))}]");
        }
    }
}
