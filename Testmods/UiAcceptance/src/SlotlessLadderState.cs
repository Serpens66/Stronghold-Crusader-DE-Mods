using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace UiAcceptance
{
    // Read-only view of Pathfinding's slotless ladders (Pathfinding.UnitCommands.SlotlessLadderRuntime), read by
    // reflection like other internal states. A placed ladder owns no native portal record any more: identity,
    // geometry and the participant load exist only in Pathfinding. A climber keeps native portal id 0 (+0x8EC),
    // carries the ladder's private serial in +0x290 and is in the native climb state (LadderClimb).
    // Without a slotless session Pathfinding keeps the vanilla placement; TryGet/TryGetClimb/TryGetApproach then
    // read that native portal record (Ladder.Native). Read() and the selection constants are slotless only.
    // Callers hold the engine monitor (HuntSteps.Engine()) or run on the simulation tick.
    internal static class SlotlessLadderState
    {
        // SlotlessLadderRuntime.TryFindLeg: max axis distance to the entry + 8 per participant, at most 50 participants.
        internal const int ParticipantCost = 8;
        internal const int ParticipantLimit = 50;

        internal sealed class Ladder
        {
            internal int Id, Participants;
            internal uint GlobalId, Serial;
            internal bool Installed, Native;
            internal int Foot, Crest, Owner, FootComponent, CrestComponent;
            internal (int X, int Y) FootTile, CrestTile;

            internal bool Connects(int componentA, int componentB) =>
                Installed && (FootComponent == componentA && CrestComponent == componentB ||
                              FootComponent == componentB && CrestComponent == componentA);

            internal (int X, int Y) EntryFrom(int sourceComponent) => sourceComponent == FootComponent ? FootTile : CrestTile;

            public override string ToString() =>
                $"{Id}/{GlobalId} model={(Native ? "native" : "slotless")} serial={Serial} installed={Installed} participants={Participants} owner={Owner} " +
                $"foot={FootTile}/{FootComponent} crest={CrestTile}/{CrestComponent}";
        }

        internal sealed class Approach
        {
            internal int LadderId;
            internal uint LadderGlobal, ActorGlobal;
            internal (int X, int Y) Entry, Target;
            internal bool Climbing;
        }

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static Type candidateType;
        private static MethodInfo readInstalled;

        // Null without an active Pathfinding ladder session (runtime not activated or no mission).
        private static object Session(out bool accepting)
        {
            accepting = false;
            candidateType ??= GameSteps.FindType("Pathfinding.UnitCommands.SlotlessLadderCandidate") ??
                throw new StepFailure("Pathfinding has no slotless ladder runtime (SlotlessLadderCandidate)");
            object runtime = Value(candidateType, null, "Runtime");
            if (runtime == null) return null;
            object session = Value(runtime.GetType(), runtime, "current");
            if (session == null || (bool)Value(session.GetType(), session, "Ended")) return null;
            accepting = (bool)Value(session.GetType(), session, "AcceptingOrders");
            return session;
        }

        private static object Value(Type type, object owner, string name)
        {
            FieldInfo field = type.GetField(name, Members);
            if (field != null) return field.GetValue(owner);
            PropertyInfo property = type.GetProperty(name, Members);
            if (property != null) return property.GetValue(owner, null);
            throw new StepFailure($"Pathfinding slotless ladder member {type.FullName}.{name} is missing");
        }

        private static IDictionary Table(object session, string name) =>
            Value(session.GetType(), session, name) as IDictionary ?? throw new StepFailure($"slotless ladder table {name} is not a dictionary");

        // All ladders of the current session; empty without one. accepting reports whether new orders may use them.
        internal static List<Ladder> Read(out bool accepting)
        {
            var result = new List<Ladder>();
            object session = Session(out accepting);
            if (session == null) return result;
            foreach (object record in Table(session, "Ladders").Values)
                if (record != null) result.Add(Describe(record));
            result.Sort((a, b) => a.Id.CompareTo(b.Id));
            return result;
        }

        internal static List<Ladder> Read() => Read(out _);

        // The ladder of exactly this ladderman identity, also while it is no longer installed. Pathfinding places a
        // slotless ladder whenever the mod runs (user decision 12.12.2026, independent of the manual command setting);
        // a ladder of an old save that the stock placement published as vanilla portal record is read as Native ladder
        // (accepting = true, vanilla routing uses it).
        internal static bool TryGet(int id, uint global, out Ladder ladder, out bool accepting)
        {
            ladder = null;
            object session = Session(out accepting);
            if (session != null && Table(session, "Ladders")[id] is object record)
            {
                ladder = Describe(record);
                return ladder.GlobalId == global;
            }
            if (!TryGetNative(id, global, out ladder)) return false;
            accepting = true;
            return true;
        }

        internal static bool TryGet(int id, uint global, out Ladder ladder) => TryGet(id, global, out ladder, out _);

        internal static bool IsInstalled(int id, uint global) => TryGet(id, global, out Ladder ladder) && ladder.Installed;

        private static unsafe bool TryGetNative(int id, uint global, out Ladder ladder)
        {
            ladder = null;
            if (!GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByUnitId(id, out PathConnectionRecord* record) ||
                record == null || record->r_ConnectionClass != PathConnectionClass.LadderClimb || record->r_SubjectGlobalId != global)
                return false;
            ladder = Describe(record);
            return true;
        }

        private static unsafe Ladder Describe(PathConnectionRecord* record) => new Ladder
        {
            Native = true,
            Id = record->r_UnitId,
            GlobalId = record->r_SubjectGlobalId,
            Serial = record->r_RecordGlobalId,
            Participants = record->r_RegisteredUnitCount,
            Installed = record->r_IsActive != 0 && record->r_IsEnabledOrOpen != 0,
            Owner = record->r_OwnerOrAccessPlayerId,
            Foot = record->r_EntryTileId,
            Crest = record->r_ExitTileId,
            FootComponent = record->r_PathComponentA,
            CrestComponent = record->r_PathComponentB,
            FootTile = (record->r_EntryTilePositionX, record->r_EntryTilePositionY),
            CrestTile = (record->r_ExitTilePositionX, record->r_ExitTilePositionY)
        };

        // Slotless (SlotlessLadderRuntime.IsClimbing without its actor table): native climb state, native portal id 0
        // and the private serial of a registered ladder. Native: the active ladder record of the unit's portal id with
        // the unit's record serial.
        internal static unsafe bool TryGetClimb(GameUnit* unit, out Ladder ladder)
        {
            ladder = null;
            if (unit == null || unit->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb) return false;
            uint serial = unit->r_SelectedConnectionRecordGlobalId;
            int slot = unit->r_SelectedConnectionRecordId;
            if (slot != 0)
            {
                var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
                if (slot < 0 || slot >= records.Length) return false;
                PathConnectionRecord record = records[slot];
                if (record.r_IsActive != 1 || record.r_ConnectionClass != PathConnectionClass.LadderClimb ||
                    record.r_RecordGlobalId != serial) return false;
                ladder = Describe(&record);
                return true;
            }
            foreach (Ladder candidate in Read())
                if (candidate.Serial == serial)
                {
                    ladder = candidate;
                    return true;
                }
            return false;
        }

        // The confirmed private approach or climb of a unit (SlotlessLadderRuntime.Actors); only on the simulation
        // tick or under the engine monitor, because the simulation owns that table. For a vanilla ladder the unit's
        // registration at the native record (+0x8EC portal id) stands for the approach; includeNative=false reports
        // only Pathfinding's own session entries (EnableMod=false checks must not count the Vanilla portal).
        internal static unsafe bool TryGetApproach(int unitId, uint unitGlobal, out Approach approach, bool includeNative = true)
        {
            approach = null;
            object session = Session(out _);
            if (session == null || !(Table(session, "Actors")[unitId] is object route))
            {
                if (!includeNative) return false;
                if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != unitGlobal)
                    return false;
                int slot = unit->r_SelectedConnectionRecordId;
                var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
                if (slot <= 0 || slot >= records.Length) return false;
                PathConnectionRecord native = records[slot];
                if (native.r_IsActive != 1 || native.r_ConnectionClass != PathConnectionClass.LadderClimb ||
                    native.r_RecordGlobalId != unit->r_SelectedConnectionRecordGlobalId) return false;
                approach = new Approach
                {
                    ActorGlobal = unitGlobal, LadderId = native.r_UnitId, LadderGlobal = native.r_SubjectGlobalId,
                    Climbing = unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb,
                    Target = (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2)
                };
                return true;
            }
            Type type = route.GetType();
            object record = Value(type, route, "Ladder");
            var result = new Approach
            {
                ActorGlobal = (uint)Value(type, route, "ActorGlobalId"),
                Entry = ((int)Value(type, route, "EntryX"), (int)Value(type, route, "EntryY")),
                Target = ((int)Value(type, route, "TargetX"), (int)Value(type, route, "TargetY")),
                Climbing = (bool)Value(type, route, "Climbing"),
                LadderId = record == null ? 0 : (int)Value(record.GetType(), record, "Id"),
                LadderGlobal = record == null ? 0 : (uint)Value(record.GetType(), record, "GlobalId")
            };
            if (result.ActorGlobal != unitGlobal) return false;
            approach = result;
            return true;
        }

        internal static string Describe(int id, uint global) =>
            TryGet(id, global, out Ladder ladder, out bool accepting) ? $"{ladder} accepting={accepting}" : $"{id}/{global} ladder=missing";

        private static Ladder Describe(object record)
        {
            Type type = record.GetType();
            var ladder = new Ladder
            {
                Id = (int)Value(type, record, "Id"),
                GlobalId = (uint)Value(type, record, "GlobalId"),
                Serial = (uint)Value(type, record, "Serial"),
                Participants = (int)Value(type, record, "Participants")
            };
            // Pathfinding's own geometry reader: installed ladderman state, foot marker, wall crest, current components.
            if (readInstalled == null)
            {
                Type geometryType = candidateType.Assembly.GetType("Pathfinding.UnitCommands.SlotlessLadderGeometry") ??
                    throw new StepFailure("Pathfinding has no SlotlessLadderGeometry");
                readInstalled = geometryType.GetMethod("TryReadInstalled", Members, null,
                    new[] { typeof(int), typeof(uint), geometryType.MakeByRefType() }, null) ??
                    throw new StepFailure("SlotlessLadderGeometry.TryReadInstalled is missing");
            }
            object[] args = { ladder.Id, ladder.GlobalId, null };
            ladder.Installed = (bool)readInstalled.Invoke(null, args);
            if (!ladder.Installed) return ladder;
            object geometry = args[2];
            Type shape = geometry.GetType();
            ladder.Foot = (int)Value(shape, geometry, "Foot");
            ladder.Crest = (int)Value(shape, geometry, "Crest");
            ladder.Owner = (int)Value(shape, geometry, "Owner");
            ladder.FootComponent = (int)Value(shape, geometry, "FootComponent");
            ladder.CrestComponent = (int)Value(shape, geometry, "CrestComponent");
            ladder.FootTile = ((int)Value(shape, geometry, "footX"), (int)Value(shape, geometry, "footY"));
            ladder.CrestTile = ((int)Value(shape, geometry, "crestX"), (int)Value(shape, geometry, "crestY"));
            return ladder;
        }
    }
}
