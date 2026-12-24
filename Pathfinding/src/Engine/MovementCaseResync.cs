using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;

namespace Pathfinding.Engine
{
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        private const string MovementRepairRecord = "fast-movement-state";
        private const int MaximumMovementRepairBytes = 12 * 1024 * 1024;
        private const int MaximumFastQueueBytes = 8 * 1024 * 1024;
        private bool movementRepairRegistered, movementRepairing;

        private void BeginMovementRepair()
        {
            if (!movementRepairRegistered) return;
            movementRepairing = true;
            // Each peer restarts interrupted searches against the repaired terrain.
            // Commands already selected by Vanilla still run and can supersede
            // queued work before the host captures at the completion boundary.
            foreach (var command in fastCommands.Commands) ReleaseFastPendingSearch(command);
        }

        private void CompleteMovementRepair()
        {
            if (!movementRepairing) return;
            // These acceleration structures change the order of native probes. Reset
            // them symmetrically; the existing route-caches callback resets route fields.
            replanHot.Clear();
            replanHotSet.Clear();
            replanGroupWaits.Clear();
            replanFastUntil = null;
            replanProbeTick = int.MinValue;
            replanProbeLeft = 0;
            replanTick = fastLastTick.GetValueOrDefault();
            RebuildReplanTiles();
            movementRepairing = false;
        }

        private byte[] CaptureMovementRepair()
        {
            if (!movementRepairing) return Array.Empty<byte>();
            var stagedQueue = fastCommands;
            if (fastLoadReady && fastLoadedCommands != null)
            {
                stagedQueue = new FastCommandQueue();
                stagedQueue.Load(fastLoadedCommands);
            }
            return Encode(w =>
            {
                var queue = stagedQueue.Save();
                if (queue.Length > MaximumFastQueueBytes)
                    throw new InvalidDataException("Fast movement queue exceeds its repair capacity.");
                w.Write(queue.Length);
                w.Write(queue);
                foreach (var command in stagedQueue.Commands)
                    foreach (var member in command.Members)
                    {
                        bool present = TryGetFastMember(member, command.Player, out GameUnit* unit);
                        WriteRepairBinding(w, present ? unit : null);
                    }

                w.Write(fastRoundRobin);
                w.Write(fastLastTick.HasValue);
                if (fastLastTick.HasValue) w.Write(fastLastTick.Value);

                w.Write(tribeOrderSequence);
                var orderIds = new List<int>();
                foreach (var pair in tribeOrders)
                    if (pair.Value.Global != 0) orderIds.Add(pair.Key);
                orderIds.Sort();
                w.Write(orderIds.Count);
                foreach (int id in orderIds)
                {
                    w.Write(id);
                    TribeOrder order = tribeOrders[id];
                    WriteOrder(w, order);
                    w.Write(HasRepairTribe(id, order.Global));
                }

                w.Write(fireEscapes.Count);
                foreach (var pair in fireEscapes)
                {
                    var escape = pair.Value;
                    WriteRepairUnit(w, pair.Key, escape.Global);
                    w.Write(escape.Player); w.Write(escape.MoveX); w.Write(escape.MoveY);
                    w.Write(escape.ReturnX); w.Write(escape.ReturnY); w.Write(escape.Until); w.Write(escape.NextProbe);
                    w.Write((byte)escape.Kind); w.Write((byte)escape.Hazard); w.Write(escape.Safe); w.Write(escape.Returning);
                    WriteRepairTribe(w, escape.Tribe);
                }

                var retryIds = new List<int>(fireEscapeRetry.Keys);
                retryIds.Sort();
                w.Write(retryIds.Count);
                foreach (int id in retryIds) { w.Write(id); w.Write(fireEscapeRetry[id]); }

                w.Write(replanSolos.Count);
                foreach (var pair in replanSolos)
                {
                    var solo = pair.Value;
                    WriteRepairUnit(w, pair.Key, solo.Global);
                    w.Write(solo.MoveX); w.Write(solo.MoveY);
                    WriteRepairTribe(w, solo.Tribe);
                }

                w.Write(replanWaits.Count);
                foreach (var pair in replanWaits)
                {
                    var wait = pair.Value;
                    WriteRepairUnit(w, pair.Key, wait.Global);
                    w.Write(wait.Player); w.Write(wait.TargetX); w.Write(wait.TargetY); w.Write(wait.StopX); w.Write(wait.StopY);
                    w.Write(wait.Remaining); w.Write(wait.Until); w.Write(wait.NextProbe);
                    WriteRepairPolicy(w, wait.Policy);
                    w.Write(wait.Tribe);
                    WriteOrder(w, wait.Order);
                    w.Write(HasRepairTribe(wait.Tribe, wait.Order.Global));
                }

                var settledIds = new List<int>(replanSettled.Keys);
                settledIds.Sort();
                w.Write(settledIds.Count);
                foreach (int id in settledIds)
                {
                    var settled = replanSettled[id];
                    WriteRepairUnit(w, id, settled.Global);
                    w.Write(settled.TargetX); w.Write(settled.TargetY);
                }
                WriteStagedCases(w, loadedCases);
                if (w.BaseStream.Length > MaximumMovementRepairBytes)
                    throw new InvalidDataException("Fast movement state exceeds its repair capacity.");
            });
        }

        private MovementRepairState PrepareMovementRepair(ReadOnlyMemory<byte> data)
        {
            if (!movementRepairing)
            {
                if (!data.IsEmpty) throw new InvalidDataException("Fast movement repair was not started.");
                return null;
            }
            if (data.IsEmpty || data.Length > MaximumMovementRepairBytes)
                throw new InvalidDataException("Invalid fast movement repair size.");
            var next = new MovementRepairState();
            using (var stream = new MemoryStream(data.ToArray(), writable: false))
            using (var r = new BinaryReader(stream))
            {
                next.Commands.Load(ReadRepairBytes(r, MaximumFastQueueBytes));
                foreach (var command in next.Commands.Commands)
                    foreach (var member in command.Members)
                    {
                        bool present = TryGetFastMember(member, command.Player, out GameUnit* unit);
                        ValidateRepairBinding(r, present ? unit : null);
                    }
                // The old queue owns no leases after Started. Subscribe while detached.
                next.Commands.Removed += ReleaseFastPendingSearch;
                next.RoundRobin = r.ReadInt32();
                if (next.RoundRobin < 0 || next.RoundRobin > 3)
                    throw new InvalidDataException("Invalid fast movement scheduler cursor.");
                if (ReadRepairBoolean(r)) next.LastTick = r.ReadInt32();

                next.OrderSequence = r.ReadInt32();
                int count = ReadMovementCount(r, MaximumTribeCount - 1);
                for (int i = 0; i < count; i++)
                {
                    int id = r.ReadInt32();
                    var order = ReadOrder(r);
                    if (id <= 0 || id >= MaximumTribeCount || order.Global == 0 || next.Orders.ContainsKey(id))
                        throw new InvalidDataException("Invalid movement order identity.");
                    ValidateRepairPresence(r, HasRepairTribe(id, order.Global), "observed order");
                    next.Orders.Add(id, order);
                }

                count = ReadMovementCount(r, MaximumUnitCount);
                for (int i = 0; i < count; i++) ReadRepairEscape(r, next);
                count = ReadMovementCount(r, MaximumUnitCount);
                for (int i = 0; i < count; i++)
                {
                    int id = r.ReadInt32(), tick = r.ReadInt32();
                    if (id <= 0 || id > MaximumUnitCount || next.Retry.ContainsKey(id))
                        throw new InvalidDataException("Invalid movement retry identity.");
                    next.Retry.Add(id, tick);
                }
                count = ReadMovementCount(r, MaximumUnitCount);
                for (int i = 0; i < count; i++)
                {
                    int id = ReadRepairUnit(r, out uint global);
                    var solo = new ReplanSolo { Global = global, MoveX = r.ReadInt32(), MoveY = r.ReadInt32(), Tribe = ReadRepairTribe(r) };
                    if (!IsRepairTile(solo.MoveX, solo.MoveY) || next.Solos.ContainsKey(id))
                        throw new InvalidDataException("Invalid movement solo.");
                    next.Solos.Add(id, solo);
                }
                count = ReadMovementCount(r, MaximumUnitCount);
                for (int i = 0; i < count; i++) ReadRepairWait(r, next);
                count = ReadMovementCount(r, MaximumUnitCount);
                for (int i = 0; i < count; i++)
                {
                    int id = ReadRepairUnit(r, out uint global);
                    var settled = new ReplanSettled { Global = global, TargetX = r.ReadInt32(), TargetY = r.ReadInt32() };
                    if (next.Settled.ContainsKey(id)) throw new InvalidDataException("Duplicate movement settlement.");
                    next.Settled.Add(id, settled);
                }
                next.StagedCases = ReadStagedCases(r);
                if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected movement repair bytes.");
            }
            return next;
        }

        private void CommitMovementRepair(MovementRepairState state)
        {
            if (state == null) return;
            fastCommands = state.Commands;
            fastRoundRobin = state.RoundRobin;
            fastLastTick = state.LastTick;
            tribeOrders = state.Orders;
            tribeOrderSequence = state.OrderSequence;
            fireEscapes = state.Escapes;
            fireEscapeRetry = state.Retry;
            replanSolos = state.Solos;
            replanWaits = state.Waits;
            replanSettled = state.Settled;
            fastLoadedCommands = null;
            fastLoadReady = false;
            loadedCases = state.StagedCases;
        }

        private static void ReadRepairEscape(BinaryReader r, MovementRepairState next)
        {
            int id = ReadRepairUnit(r, out uint global);
            var escape = new FireEscapeEntry { Global = global, Player = r.ReadInt32(), MoveX = r.ReadInt32(),
                MoveY = r.ReadInt32(), ReturnX = r.ReadInt32(), ReturnY = r.ReadInt32(), Until = r.ReadInt32(), NextProbe = r.ReadInt32() };
            byte kind = r.ReadByte(), hazard = r.ReadByte();
            if (kind > (byte)FireReturnKind.MoveTarget || hazard > (byte)EscapeHazard.Plague ||
                !IsRepairTile(escape.MoveX, escape.MoveY) || !IsRepairTile(escape.ReturnX, escape.ReturnY) ||
                escape.Player < 1 || escape.Player > GamePlayerManagerAPI.MAX_PLAYERS || next.Escapes.ContainsKey(id))
                throw new InvalidDataException("Invalid movement escape.");
            escape.Kind = (FireReturnKind)kind;
            escape.Hazard = (EscapeHazard)hazard;
            escape.Safe = ReadRepairBoolean(r);
            escape.Returning = ReadRepairBoolean(r);
            escape.Tribe = ReadRepairTribe(r);
            next.Escapes.Add(id, escape);
        }

        private void ReadRepairWait(BinaryReader r, MovementRepairState next)
        {
            int id = ReadRepairUnit(r, out uint global);
            var wait = new ReplanWait { Global = global, Player = r.ReadInt32(), TargetX = r.ReadInt32(),
                TargetY = r.ReadInt32(), StopX = r.ReadInt32(), StopY = r.ReadInt32(),
                Remaining = r.ReadInt32(), Until = r.ReadInt32(), NextProbe = r.ReadInt32() };
            wait.Policy = ReadRepairPolicy(r);
            wait.Tribe = r.ReadInt32();
            wait.Order = ReadOrder(r);
            if (wait.Player < 1 || wait.Player > GamePlayerManagerAPI.MAX_PLAYERS ||
                !IsRepairTile(wait.TargetX, wait.TargetY) || !IsRepairTile(wait.StopX, wait.StopY) ||
                wait.Tribe < 0 || wait.Tribe >= MaximumTribeCount || next.Waits.ContainsKey(id))
                throw new InvalidDataException("Invalid movement wait.");
            ValidateRepairPresence(r, HasRepairTribe(wait.Tribe, wait.Order.Global), "waiting tribe");
            next.Waits.Add(id, wait);
        }

        private void WriteRepairPolicy(BinaryWriter w, RouteReplanPolicy policy)
        {
            w.Write(ReferenceEquals(policy, fireAbortPolicy) ? CasePolicyFire :
                ReferenceEquals(policy, plagueAbortPolicy) ? CasePolicyPlague : CasePolicyOther);
            w.Write(policy.TriggerDistance);
            w.Write(policy.MaximumDetourPercent);
            w.Write(policy.MinimumDetourTiles);
            w.Write(policy.MaximumWaitTicks);
        }

        private RouteReplanPolicy ReadRepairPolicy(BinaryReader r)
        {
            byte kind = r.ReadByte();
            var payload = new RouteReplanPolicy(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (kind == CasePolicyOther) return payload;
            RouteReplanPolicy local = kind == CasePolicyFire ? fireAbortPolicy : kind == CasePolicyPlague ? plagueAbortPolicy : null;
            if (local == null || local.TriggerDistance != payload.TriggerDistance ||
                local.MaximumDetourPercent != payload.MaximumDetourPercent ||
                local.MinimumDetourTiles != payload.MinimumDetourTiles || local.MaximumWaitTicks != payload.MaximumWaitTicks)
                throw new InvalidDataException("The Pathfinding wait policy differs across peers.");
            return local;
        }

        private static bool IsRepairTile(int x, int y) => (uint)x < MapWidth && (uint)y < MapWidth;

        private static void WriteRepairUnit(BinaryWriter w, int id, uint global)
        {
            w.Write(id);
            w.Write(global);
            bool present = TryGetSoldier(id, global, out GameUnit* unit);
            WriteRepairBinding(w, present ? unit : null);
        }

        private static int ReadRepairUnit(BinaryReader r, out uint global)
        {
            int id = r.ReadInt32();
            global = r.ReadUInt32();
            if (id <= 0 || id > MaximumUnitCount || global == 0)
                throw new InvalidDataException("Invalid movement repair unit.");
            bool present = TryGetSoldier(id, global, out GameUnit* unit);
            ValidateRepairBinding(r, present ? unit : null);
            return id;
        }

        private static void WriteRepairBinding(BinaryWriter w, GameUnit* unit)
        {
            w.Write(unit != null);
            if (unit == null) return;
            w.Write((int)unit->r_ControllableForPlayerId);
            w.Write((int)unit->r_TribeId);
            w.Write(RepairTribeGlobal(unit->r_TribeId));
        }

        private static void ValidateRepairBinding(BinaryReader r, GameUnit* unit)
        {
            ValidateRepairPresence(r, unit != null, "movement case unit");
            if (unit == null) return;
            int player = r.ReadInt32(), tribe = r.ReadInt32();
            uint tribeGlobal = r.ReadUInt32();
            if (unit->r_ControllableForPlayerId != player || unit->r_TribeId != tribe ||
                RepairTribeGlobal(tribe) != tribeGlobal)
                throw new InvalidDataException("A movement case unit has a different owner or tribe.");
        }

        private static bool HasRepairTribe(int id, uint global) => global != 0 && RepairTribeGlobal(id) == global;

        private static uint RepairTribeGlobal(int id)
        {
            if (id > 0 && id < MaximumTribeCount &&
                GameTribeManagerAPI.Instance.TryGetTribeById(id, out GameTribe* tribe) && tribe != null &&
                tribe->r_AliveState == AliveState.IsAlive)
                return tribe->r_GlobalId;
            return 0;
        }

        private static void WriteRepairTribe(BinaryWriter w, SoldierTribe tribe)
        {
            WriteTribe(w, tribe);
            w.Write(HasRepairTribe(tribe.Own, tribe.OwnGlobal));
            w.Write(HasRepairTribe(tribe.Original, tribe.OriginalGlobal));
        }

        private static SoldierTribe ReadRepairTribe(BinaryReader r)
        {
            var tribe = ReadTribe(r);
            if (tribe.Own <= 0 || tribe.Own >= MaximumTribeCount || tribe.OwnGlobal == 0 ||
                tribe.Original < 0 || tribe.Original >= MaximumTribeCount ||
                (tribe.Original == 0) != (tribe.OriginalGlobal == 0))
                throw new InvalidDataException("Invalid movement repair tribe.");
            // A stale original tribe is an ordinary case: the scheduled rejoin
            // follows RejoinSoldier's normal fallback if it is still gone.
            ValidateRepairPresence(r, HasRepairTribe(tribe.Own, tribe.OwnGlobal), "movement case own tribe");
            ValidateRepairPresence(r, HasRepairTribe(tribe.Original, tribe.OriginalGlobal), "movement case original tribe");
            return tribe;
        }

        private static void ValidateRepairPresence(BinaryReader r, bool present, string name)
        {
            if (ReadRepairBoolean(r) != present)
                throw new InvalidDataException("The repaired world disagrees about " + name + ".");
        }

        private static bool ReadRepairBoolean(BinaryReader r)
        {
            byte flag = r.ReadByte();
            if (flag > 1) throw new InvalidDataException("Invalid movement repair flag.");
            return flag == 1;
        }

        private static int ReadMovementCount(BinaryReader r, int maximum)
        {
            int count = r.ReadInt32();
            if (count < 0 || count > maximum) throw new InvalidDataException("Invalid movement repair row count.");
            return count;
        }

        private static byte[] ReadRepairBytes(BinaryReader r, int maximum)
        {
            int size = r.ReadInt32();
            if (size < 0 || size > maximum || size > r.BaseStream.Length - r.BaseStream.Position)
                throw new InvalidDataException("Invalid movement repair section length.");
            return r.ReadBytes(size);
        }

        private static void WriteStagedCases(BinaryWriter w, IReadOnlyDictionary<string, byte[]> staged)
        {
            w.Write(staged != null);
            if (staged == null) return;
            foreach (string key in CaseEntries)
            {
                if (!staged.TryGetValue(key, out byte[] bytes)) bytes = Array.Empty<byte>();
                w.Write(bytes.Length);
                w.Write(bytes);
            }
        }

        private static IReadOnlyDictionary<string, byte[]> ReadStagedCases(BinaryReader r)
        {
            if (!ReadRepairBoolean(r)) return null;
            var staged = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string key in CaseEntries)
            {
                byte[] bytes = ReadRepairBytes(r, MaximumMovementRepairBytes);
                if (bytes.Length == 0) continue;
                ValidateStagedCaseLength(key, bytes);
                staged.Add(key, bytes);
            }
            return staged;
        }

        private static void ValidateStagedCaseLength(string key, byte[] bytes)
        {
            // The chosen archive still belongs to the scheduler's first tick. Its
            // Restore path may retire an expired case, so leave that work staged.
            int header = key == CaseOrders ? 8 : 4;
            int width = key == CaseEscapes ? 39 + TribeBytes :
                key == CaseEscapeRetry ? 8 : key == CaseSolos ? 16 + TribeBytes :
                key == CaseWaits ? 45 + OrderBytes : key == CaseSettled ? 16 : 4 + OrderBytes;
            if (bytes.Length < header) throw new InvalidDataException("Short staged movement case entry.");
            int count = BitConverter.ToInt32(bytes, header - 4);
            if (count < 0 || count > MaximumUnitCount || (long)count * width != bytes.Length - header)
                throw new InvalidDataException("Invalid staged movement case entry length.");
        }

        private sealed class MovementRepairState
        {
            internal readonly FastCommandQueue Commands = new FastCommandQueue();
            internal readonly Dictionary<int, TribeOrder> Orders = new Dictionary<int, TribeOrder>();
            internal readonly SortedDictionary<int, FireEscapeEntry> Escapes = new SortedDictionary<int, FireEscapeEntry>();
            internal readonly Dictionary<int, int> Retry = new Dictionary<int, int>();
            internal readonly SortedDictionary<int, ReplanSolo> Solos = new SortedDictionary<int, ReplanSolo>();
            internal readonly SortedDictionary<int, ReplanWait> Waits = new SortedDictionary<int, ReplanWait>();
            internal readonly Dictionary<int, ReplanSettled> Settled = new Dictionary<int, ReplanSettled>();
            internal int RoundRobin, OrderSequence;
            internal int? LastTick;
            internal IReadOnlyDictionary<string, byte[]> StagedCases;
        }
    }
}
