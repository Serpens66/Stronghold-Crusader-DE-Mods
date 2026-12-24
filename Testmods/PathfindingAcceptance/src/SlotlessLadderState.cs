using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace InGameTestFramework
{
    // Read-only view of Pathfinding's slotless ladders (Pathfinding.UnitCommands.SlotlessLadderRuntime), read by
    // reflection like other internal states. A placed ladder owns no native portal record any more: identity,
    // geometry and the participant load exist only in Pathfinding. A climber keeps native portal id 0 (+0x8EC),
    // carries the ladder's private serial in +0x290 and is in the native climb state (LadderClimb).
    // Without a slotless session Pathfinding keeps the vanilla placement; TryGet/TryGetClimb/TryGetApproach then
    // read that native portal record (Ladder.Native). Read() and the selection constants are slotless only.
    // Callers hold the engine monitor (WorldActions.Engine()) or run on the simulation tick.
    //
    // Per-tick observers (route chains with 50 climbers) call this on the simulation thread. Runs 035/037 froze with the
    // simulation thread in Mono's write barrier inside the former per-call reflection (GetField/GetValue boxing, Invoke
    // argument arrays, a full ladder list per climber). The members are therefore bound once to compiled getters with
    // typed results (no boxing), the geometry is read into a stack buffer and the serial->ladder lookup is cached:
    // TryGetClimbGlobal/TryGetApproachGlobal allocate nothing; TryGetClimb/TryGetApproach only their result object.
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

        private struct ApproachData
        {
            internal int LadderId, EntryX, EntryY, TargetX, TargetY;
            internal uint LadderGlobal, ActorGlobal;
            internal bool Climbing;
        }

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // SlotlessLadderGeometry fields in buffer order: Foot, Crest, Owner, FootComponent, CrestComponent, footX, footY, crestX, crestY.
        private static readonly string[] GeometryFields = { "Foot", "Crest", "Owner", "FootComponent", "CrestComponent", "footX", "footY", "crestX", "crestY" };

        private unsafe delegate bool GeometryReader(int id, uint global, int* values);

        // Compiled once per process; Pathfinding's types do not change while the game runs.
        private sealed class Accessors
        {
            internal Func<object> Runtime;
            internal Func<object, object> Current, LadderTable, RouteLadder;
            internal Func<object, bool> Ended, Accepting, RouteClimbing;
            internal Func<object, int, object> FindLadder, FindActor;
            internal Func<object, int> RecordId, RecordParticipants, RouteEntryX, RouteEntryY, RouteTargetX, RouteTargetY;
            internal Func<object, uint> RecordGlobal, RecordSerial, RouteActorGlobal;
            internal GeometryReader Geometry;
        }

        private static readonly object bindLock = new object();
        private static volatile Accessors accessors;
        // Ladder serial -> ladder record of the current session; validated against the live table on every hit.
        private static readonly ConcurrentDictionary<uint, object> serialCache = new ConcurrentDictionary<uint, object>();

        private static Accessors Bound()
        {
            Accessors bound = accessors;
            if (bound != null) return bound;
            lock (bindLock)
            {
                if (accessors != null) return accessors;
                Type candidateType = GameSteps.FindType("Pathfinding.UnitCommands.SlotlessLadderCandidate") ??
                    throw new StepFailure("Pathfinding has no slotless ladder runtime (SlotlessLadderCandidate)");
                Assembly assembly = candidateType.Assembly;
                Type runtimeType = RequiredType(assembly, "Pathfinding.UnitCommands.SlotlessLadderRuntime");
                Type recordType = RequiredType(assembly, "Pathfinding.UnitCommands.SlotlessLadderRecord");
                Type routeType = RequiredType(assembly, "Pathfinding.UnitCommands.SlotlessLadderApproach");
                Type geometryType = typeof(APIShared.IApiShared).Assembly.GetType("APIShared.Pathfinding.LadderGeometry")
                    ?? RequiredType(assembly, "Pathfinding.UnitCommands.SlotlessLadderGeometry");
                Type sessionType = RequiredField(runtimeType, "current").FieldType;
                bound = new Accessors
                {
                    Runtime = StaticGetter(candidateType, "Runtime"),
                    Current = Getter<object>(runtimeType, "current"),
                    Ended = Getter<bool>(sessionType, "Ended"),
                    Accepting = Getter<bool>(sessionType, "AcceptingOrders"),
                    LadderTable = Getter<object>(sessionType, "Ladders"),
                    FindLadder = Lookup(sessionType, "Ladders"),
                    FindActor = Lookup(sessionType, "Actors"),
                    RecordId = Getter<int>(recordType, "Id"),
                    RecordGlobal = Getter<uint>(recordType, "GlobalId"),
                    RecordSerial = Getter<uint>(recordType, "Serial"),
                    RecordParticipants = Getter<int>(recordType, "Participants"),
                    RouteLadder = Getter<object>(routeType, "Ladder"),
                    RouteActorGlobal = Getter<uint>(routeType, "ActorGlobalId"),
                    RouteEntryX = Getter<int>(routeType, "EntryX"),
                    RouteEntryY = Getter<int>(routeType, "EntryY"),
                    RouteTargetX = Getter<int>(routeType, "TargetX"),
                    RouteTargetY = Getter<int>(routeType, "TargetY"),
                    RouteClimbing = Getter<bool>(routeType, "Climbing"),
                    Geometry = GeometryAccess(geometryType)
                };
                accessors = bound;
                return bound;
            }
        }

        private static Type RequiredType(Assembly assembly, string name) =>
            assembly.GetType(name) ?? throw new StepFailure("Pathfinding has no " + name);

        private static FieldInfo RequiredField(Type type, string name) =>
            type.GetField(name, Members) ?? throw new StepFailure($"Pathfinding slotless ladder member {type.FullName}.{name} is missing");

        private static void EmitLoadField(ILGenerator il, FieldInfo field)
        {
            // Pathfinding publishes these flags and counters as volatile fields; keep the acquire semantics.
            if (field.GetRequiredCustomModifiers().Contains(typeof(IsVolatile))) il.Emit(OpCodes.Volatile);
            il.Emit(field.IsStatic ? OpCodes.Ldsfld : OpCodes.Ldfld, field);
        }

        private static Func<object> StaticGetter(Type owner, string name)
        {
            PropertyInfo property = owner.GetProperty(name, Members);
            MethodInfo getter = property?.GetGetMethod(true);
            if (getter == null || !getter.IsStatic || getter.ReturnType.IsValueType)
                throw new StepFailure($"Pathfinding slotless ladder member {owner.FullName}.{name} is missing");
            var method = new DynamicMethod("InGameTestFramework_Get_" + owner.Name + "_" + name, typeof(object), Type.EmptyTypes, owner, true);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Call, getter);
            il.Emit(OpCodes.Ret);
            return (Func<object>)method.CreateDelegate(typeof(Func<object>));
        }

        // Instance field or property of a reference type; T is the exact member type or object for reference members.
        private static Func<object, T> Getter<T>(Type owner, string name)
        {
            FieldInfo field = owner.GetField(name, Members);
            MethodInfo getter = field == null ? owner.GetProperty(name, Members)?.GetGetMethod(true) : null;
            if (field == null && getter == null || owner.IsValueType || (field?.IsStatic ?? getter.IsStatic))
                throw new StepFailure($"Pathfinding slotless ladder member {owner.FullName}.{name} is missing");
            Type valueType = field?.FieldType ?? getter.ReturnType;
            if (typeof(T) == typeof(object) ? valueType.IsValueType : valueType != typeof(T))
                throw new StepFailure($"Pathfinding slotless ladder member {owner.FullName}.{name} has type {valueType.FullName}, expected {typeof(T).Name}");
            var method = new DynamicMethod("InGameTestFramework_Get_" + owner.Name + "_" + name, typeof(T), new[] { typeof(object) }, owner, true);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, owner);
            if (field != null) EmitLoadField(il, field);
            else il.Emit(OpCodes.Callvirt, getter);
            il.Emit(OpCodes.Ret);
            return (Func<object, T>)method.CreateDelegate(typeof(Func<object, T>));
        }

        // session.<table>.TryGetValue(int key, out value) without boxing the key; null when the key is absent
        // (the same answer as the former IDictionary indexer).
        private static Func<object, int, object> Lookup(Type sessionType, string tableName)
        {
            FieldInfo table = RequiredField(sessionType, tableName);
            Type tableType = table.FieldType;
            Type[] arguments = tableType.IsGenericType ? tableType.GetGenericArguments() : Type.EmptyTypes;
            if (arguments.Length != 2 || arguments[0] != typeof(int) || arguments[1].IsValueType)
                throw new StepFailure($"slotless ladder table {tableName} is not an int-keyed dictionary ({tableType.FullName})");
            MethodInfo tryGet = tableType.GetMethod("TryGetValue", BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(int), arguments[1].MakeByRefType() }, null) ??
                throw new StepFailure($"slotless ladder table {tableName} has no TryGetValue");
            var method = new DynamicMethod("InGameTestFramework_Find_" + tableName, typeof(object), new[] { typeof(object), typeof(int) }, sessionType, true);
            ILGenerator il = method.GetILGenerator();
            LocalBuilder value = il.DeclareLocal(arguments[1]);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, sessionType);
            EmitLoadField(il, table);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldloca_S, value);
            il.Emit(OpCodes.Callvirt, tryGet);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldloc, value);
            il.Emit(OpCodes.Ret);
            return (Func<object, int, object>)method.CreateDelegate(typeof(Func<object, int, object>));
        }

        // Pathfinding's own geometry reader (SlotlessLadderGeometry.TryReadInstalled: installed ladderman state, foot
        // marker, wall crest, current components) with the struct fields copied into the caller's stack buffer.
        private static GeometryReader GeometryAccess(Type geometryType)
        {
            MethodInfo read = geometryType.GetMethod("TryReadInstalled", Members, null,
                new[] { typeof(int), typeof(uint), geometryType.MakeByRefType() }, null) ??
                throw new StepFailure("SlotlessLadderGeometry.TryReadInstalled is missing");
            var fields = new FieldInfo[GeometryFields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i] = RequiredField(geometryType, GeometryFields[i]);
                if (fields[i].FieldType != typeof(int)) throw new StepFailure($"SlotlessLadderGeometry.{GeometryFields[i]} is not an int");
            }
            var method = new DynamicMethod("InGameTestFramework_ReadGeometry", typeof(bool),
                new[] { typeof(int), typeof(uint), typeof(int).MakePointerType() }, geometryType, true);
            ILGenerator il = method.GetILGenerator();
            LocalBuilder geometry = il.DeclareLocal(geometryType);
            Label missing = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldloca_S, geometry);
            il.Emit(OpCodes.Call, read);
            il.Emit(OpCodes.Brfalse, missing);
            for (int i = 0; i < fields.Length; i++)
            {
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldc_I4, i * sizeof(int));
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Add);
                il.Emit(OpCodes.Ldloca_S, geometry);
                il.Emit(OpCodes.Ldfld, fields[i]);
                il.Emit(OpCodes.Stind_I4);
            }
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(missing);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
            return (GeometryReader)method.CreateDelegate(typeof(GeometryReader));
        }

        // Null without an active Pathfinding ladder session (runtime not activated or no mission).
        private static object Session(Accessors access, out bool accepting)
        {
            accepting = false;
            object runtime = access.Runtime();
            if (runtime == null) return null;
            object session = access.Current(runtime);
            if (session == null || access.Ended(session)) return null;
            accepting = access.Accepting(session);
            return session;
        }

        private static IDictionary LadderTable(Accessors access, object session) =>
            access.LadderTable(session) as IDictionary ?? throw new StepFailure("slotless ladder table Ladders is not a dictionary");

        // All ladders of the current session; empty without one. accepting reports whether new orders may use them.
        internal static List<Ladder> Read(out bool accepting)
        {
            var result = new List<Ladder>();
            Accessors access = Bound();
            object session = Session(access, out accepting);
            if (session == null) return result;
            // The table's enumerator is lock-free (its Values property would take every bucket lock).
            foreach (DictionaryEntry entry in LadderTable(access, session))
                if (entry.Value != null) result.Add(Describe(access, entry.Value));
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
            Accessors access = Bound();
            object session = Session(access, out accepting);
            if (session != null && access.FindLadder(session, id) is object record)
            {
                ladder = Describe(access, record);
                return ladder.GlobalId == global;
            }
            if (!TryGetNative(id, global, out ladder)) return false;
            accepting = true;
            return true;
        }

        internal static bool TryGet(int id, uint global, out Ladder ladder) => TryGet(id, global, out ladder, out _);

        internal static bool IsInstalled(int id, uint global) => TryGet(id, global, out Ladder ladder) && ladder.Installed;

        // The editor can reserve an approach privately while its climb uses the native portal table.
        // Sample both counters without constructing a Ladder or reading its geometry on every tick.
        internal static unsafe int CountReservations(int id, uint global, int portal)
        {
            Accessors access = Bound();
            object session = Session(access, out _);
            object ladder = session == null ? null : access.FindLadder(session, id);
            int count = ladder != null && access.RecordGlobal(ladder) == global ? access.RecordParticipants(ladder) : 0;
            if (portal > 0)
            {
                var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
                if ((uint)portal < (uint)records.Length && records[portal].r_UnitId == id && records[portal].r_SubjectGlobalId == global)
                    count += records[portal].r_RegisteredUnitCount;
            }
            return count;
        }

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
            if (!TryFindClimb(unit, out PathConnectionRecord native, out bool isNative, out object record)) return false;
            ladder = isNative ? Describe(&native) : Describe(Bound(), record);
            return true;
        }

        // TryGetClimb(unit, out ladder) && ladder.GlobalId, without allocating (per-tick observers).
        internal static unsafe bool TryGetClimbGlobal(GameUnit* unit, out uint ladderGlobal)
        {
            ladderGlobal = 0;
            if (!TryFindClimb(unit, out PathConnectionRecord native, out bool isNative, out object record)) return false;
            ladderGlobal = isNative ? native.r_SubjectGlobalId : Bound().RecordGlobal(record);
            return true;
        }

        private static unsafe bool TryFindClimb(GameUnit* unit, out PathConnectionRecord native, out bool isNative, out object record)
        {
            native = default;
            isNative = false;
            record = null;
            if (unit == null || unit->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb) return false;
            uint serial = unit->r_SelectedConnectionRecordGlobalId;
            int slot = unit->r_SelectedConnectionRecordId;
            if (slot != 0)
            {
                var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
                if (slot < 0 || slot >= records.Length) return false;
                native = records[slot];
                if (native.r_IsActive != 1 || native.r_ConnectionClass != PathConnectionClass.LadderClimb ||
                    native.r_RecordGlobalId != serial) return false;
                isNative = true;
                return true;
            }
            return TryFindSerial(Bound(), serial, out record);
        }

        // The current session's ladder with this private serial (serials are unique per session). A cached record
        // counts only while the live table still holds exactly that record under its ID; otherwise the table is scanned.
        private static bool TryFindSerial(Accessors access, uint serial, out object record)
        {
            record = null;
            object session = Session(access, out _);
            if (session == null) return false;
            if (serialCache.TryGetValue(serial, out object cached) && access.FindLadder(session, access.RecordId(cached)) == cached)
            {
                record = cached;
                return true;
            }
            foreach (DictionaryEntry entry in LadderTable(access, session))
            {
                if (entry.Value == null || access.RecordSerial(entry.Value) != serial) continue;
                if (serialCache.Count > 256) serialCache.Clear();
                serialCache[serial] = entry.Value;
                record = entry.Value;
                return true;
            }
            return false;
        }

        // The confirmed private approach or climb of a unit (SlotlessLadderRuntime.Actors); only on the simulation
        // tick or under the engine monitor, because the simulation owns that table. For a vanilla ladder the unit's
        // registration at the native record (+0x8EC portal id) stands for the approach; includeNative=false reports
        // only Pathfinding's own session entries (EnableMod=false checks must not count the Vanilla portal).
        internal static bool TryGetApproach(int unitId, uint unitGlobal, out Approach approach, bool includeNative = true)
        {
            approach = null;
            if (!TryReadApproach(unitId, unitGlobal, includeNative, out ApproachData data)) return false;
            approach = new Approach
            {
                LadderId = data.LadderId, LadderGlobal = data.LadderGlobal, ActorGlobal = data.ActorGlobal,
                Entry = (data.EntryX, data.EntryY), Target = (data.TargetX, data.TargetY), Climbing = data.Climbing
            };
            return true;
        }

        // TryGetApproach(...) && approach.LadderGlobal, without allocating (per-tick observers).
        internal static bool TryGetApproachGlobal(int unitId, uint unitGlobal, out uint ladderGlobal, bool includeNative = true)
        {
            bool found = TryReadApproach(unitId, unitGlobal, includeNative, out ApproachData data);
            ladderGlobal = found ? data.LadderGlobal : 0;
            return found;
        }

        private static unsafe bool TryReadApproach(int unitId, uint unitGlobal, bool includeNative, out ApproachData data)
        {
            data = default;
            Accessors access = Bound();
            object session = Session(access, out _);
            object route = session == null ? null : access.FindActor(session, unitId);
            if (route == null)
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
                data.ActorGlobal = unitGlobal;
                data.LadderId = native.r_UnitId;
                data.LadderGlobal = native.r_SubjectGlobalId;
                data.Climbing = unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb;
                data.TargetX = unit->r_TargetTilePositionX2;
                data.TargetY = unit->r_TargetTilePositionY2;
                return true;
            }
            object record = access.RouteLadder(route);
            data.ActorGlobal = access.RouteActorGlobal(route);
            data.EntryX = access.RouteEntryX(route);
            data.EntryY = access.RouteEntryY(route);
            data.TargetX = access.RouteTargetX(route);
            data.TargetY = access.RouteTargetY(route);
            data.Climbing = access.RouteClimbing(route);
            data.LadderId = record == null ? 0 : access.RecordId(record);
            data.LadderGlobal = record == null ? 0 : access.RecordGlobal(record);
            return data.ActorGlobal == unitGlobal;
        }

        internal static string Describe(int id, uint global) =>
            TryGet(id, global, out Ladder ladder, out bool accepting) ? $"{ladder} accepting={accepting}" : $"{id}/{global} ladder=missing";

        private static unsafe Ladder Describe(Accessors access, object record)
        {
            var ladder = new Ladder
            {
                Id = access.RecordId(record),
                GlobalId = access.RecordGlobal(record),
                Serial = access.RecordSerial(record),
                Participants = access.RecordParticipants(record)
            };
            int* geometry = stackalloc int[9];
            ladder.Installed = access.Geometry(ladder.Id, ladder.GlobalId, geometry);
            if (!ladder.Installed) return ladder;
            ladder.Foot = geometry[0];
            ladder.Crest = geometry[1];
            ladder.Owner = geometry[2];
            ladder.FootComponent = geometry[3];
            ladder.CrestComponent = geometry[4];
            ladder.FootTile = (geometry[5], geometry[6]);
            ladder.CrestTile = (geometry[7], geometry[8]);
            return ladder;
        }
    }
}
