using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using APIShared;
using APIShared.Savegames;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const string ClimbingMoveSaveId = "Pathfinding_Serp.ClimbingMoveOrders";
        private const string ClimbingMoveSaveEntry = "orders";
        private const string ClimbingAnchors = "assignment";
        private const int ClimbingMoveSaveRowBytes = 8 * sizeof(int) + 2 * sizeof(uint) + 2 * sizeof(ushort) + sizeof(byte);

        private sealed class ClimbingMoveLoad
        {
            internal long MissionId;
            internal readonly List<ClimbingMoveOrder> Orders = new List<ClimbingMoveOrder>();
        }

        private ClimbingMoveLoad preparedClimbingMoveLoad, restoredClimbingMoveLoad;

        private void RegisterClimbingMoveSave()
        {
            if (VersionedSaveData.GetAtomicWriteBinding(PreCaptureSaveRoute.NormalSave, out string reason) ==
                AtomicSaveRouteBinding.Unavailable ||
                !NativeWorldRestoreEvents.TryRegister(PathfindingPlugin.PluginGuid, ClimbingMoveSaveId,
                    RestoreClimbingMoveSave, out reason))
            {
                TryLogDiagnosticFailure("climbing-move-save-registration", new InvalidOperationException(reason));
                return;
            }
            var registration = new VersionedSaveDataRegistration(PathfindingPlugin.PluginGuid, ClimbingMoveSaveId,
                2, 2, new[] { ClimbingMoveSaveEntry, ClimbingAnchors }, CaptureClimbingMoveSave, _ => { })
            {
                Scope = VersionedSaveScope.SaveGames,
                Prepared = PrepareClimbingMoveSave,
                SimulationRelevant = true,
                RequireAtomicWrite = true
            };
            registration.AddMigration(1, _ => { }); // V1 has no separate click anchor. Use its saved destination.
            if (!VersionedSaveData.TryRegister(registration, out _, out reason))
            {
                TryLogDiagnosticFailure("climbing-move-save-registration", new InvalidOperationException(reason));
                return;
            }
            climbingMoveOrdersReady = APIShared.Simulation.SimulationTickEvents.TryRegister(
                PathfindingPlugin.PluginGuid, "climbing-move-orders", ExecuteClimbingMoveOrders, out reason, order: 550);
            if (!climbingMoveOrdersReady)
                TryLogDiagnosticFailure("climbing-move-tick-registration", new InvalidOperationException(reason));
        }

        private bool CaptureClimbingMoveSave(VersionedSaveWriter writer)
        {
            using var stream = new MemoryStream();
            using var output = new BinaryWriter(stream);
            // The atomic save owner holds the simulation monitor. Write only requests that still
            // belong to the same living unit and the climb copied by the native save.
            using var anchors = new MemoryStream();
            using var positions = new BinaryWriter(anchors);
            int count = 0;
            output.Write(count);
            // RestoreClimbingMoveSave has already matched this batch to the native
            // mission. It remains authoritative until the first tick or command.
            // Re-saving a paused game must neither consume it nor rerun native work.
            var restored = Volatile.Read(ref restoredClimbingMoveLoad);
            if (restored != null)
                foreach (ClimbingMoveOrder order in restored.Orders)
                    if (!climbingMoveOrders.ContainsKey(order.UnitId)) WriteOrder(order);

            foreach (ClimbingMoveOrder order in climbingMoveOrders.Values)
            {
                if (!TryGetClimbingMoveUnit(order, out var unit) ||
                    !TryReadClimbingLanding(order.UnitId, unit, out bool ladder, out int x, out int y) ||
                    ladder != order.Ladder || x != order.LandingX || y != order.LandingY)
                    continue;
                WriteOrder(order);
            }

            void WriteOrder(ClimbingMoveOrder order)
            {
                output.Write(order.UnitId);
                output.Write(order.Player);
                output.Write(order.X);
                output.Write(order.Y);
                output.Write(order.LandingX);
                output.Write(order.LandingY);
                output.Write(order.PreviousX);
                output.Write(order.PreviousY);
                output.Write(order.GlobalId);
                output.Write(order.PortalSerial);
                output.Write(order.PortalId);
                output.Write(order.PreviousCommand);
                output.Write(order.Ladder ? (byte)1 : (byte)0);
                positions.Write(order.AnchorX);
                positions.Write(order.AnchorY);
                positions.Write((int)(order.Attack?.Kind ?? QueueCommandKind.Move));
                positions.Write(order.Attack?.Argument1 ?? 0);
                positions.Write(order.Attack?.Argument2 ?? 0);
                positions.Write(order.Attack?.Argument3 ?? 0);
                count++;
            }
            stream.Position = 0;
            output.Write(count);
            writer.Write(ClimbingMoveSaveEntry, stream.ToArray());
            if (count > 0) writer.Write(ClimbingAnchors, anchors.ToArray());
            return true;
        }

        private void PrepareClimbingMoveSave(VersionedSaveLoad load)
        {
            Volatile.Write(ref preparedClimbingMoveLoad, null);
            if (load.MissionSessionId <= 0 || load.Status != VersionedSaveLoadStatus.Restored ||
                !load.Entries.TryGetValue(ClimbingMoveSaveEntry, out byte[] bytes) || bytes.Length < sizeof(int)) return;
            using var input = new BinaryReader(new MemoryStream(bytes, writable: false));
            int count = input.ReadInt32();
            if ((uint)count >= ManualRegionAdmissionBatch.Capacity ||
                bytes.Length != sizeof(int) + count * ClimbingMoveSaveRowBytes) return;
            var prepared = new ClimbingMoveLoad { MissionId = load.MissionSessionId };
            load.Entries.TryGetValue(ClimbingAnchors, out byte[] anchors);
            const int stride = 6 * sizeof(int);
            if (anchors != null && anchors.Length != count * stride) return;
            bool hasAnchors = anchors != null;
            var used = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                var order = new ClimbingMoveOrder
                {
                    UnitId = input.ReadInt32(), Player = input.ReadInt32(),
                    X = input.ReadInt32(), Y = input.ReadInt32(),
                    LandingX = input.ReadInt32(), LandingY = input.ReadInt32(),
                    PreviousX = input.ReadInt32(), PreviousY = input.ReadInt32(),
                    GlobalId = input.ReadUInt32(), PortalSerial = input.ReadUInt32(),
                    PortalId = input.ReadUInt16(), PreviousCommand = input.ReadUInt16()
                };
                byte ladder = input.ReadByte();
                if (ladder > 1 || order.UnitId <= 0 || order.UnitId >= ManualRegionAdmissionBatch.Capacity ||
                    order.GlobalId == 0 || order.Player <= 0 || !used.Add(order.UnitId) ||
                    (uint)order.X >= MapWidth || (uint)order.Y >= MapWidth ||
                    (uint)order.LandingX >= MapWidth || (uint)order.LandingY >= MapWidth) return;
                order.AnchorX = hasAnchors ? BitConverter.ToInt32(anchors, i * stride) : order.X;
                order.AnchorY = hasAnchors ? BitConverter.ToInt32(anchors, i * stride + 4) : order.Y;
                if ((uint)order.AnchorX >= MapWidth || (uint)order.AnchorY >= MapWidth) return;
                if (hasAnchors)
                {
                    var kind = (QueueCommandKind)BitConverter.ToInt32(anchors, i * stride + 8);
                    if (kind != QueueCommandKind.Move)
                    {
                        if (kind != QueueCommandKind.AttackUnit && kind != QueueCommandKind.AttackBuilding &&
                            kind != QueueCommandKind.ForceAttackBuilding) return;
                        int target = BitConverter.ToInt32(anchors, i * stride + 12);
                        int global = BitConverter.ToInt32(anchors, i * stride + 16);
                        if (target <= 0 || global == 0) return;
                        order.Attack = new QueueCommand(kind, target, global, BitConverter.ToInt32(anchors, i * stride + 20));
                    }
                }
                order.Ladder = ladder != 0;
                prepared.Orders.Add(order);
            }
            Volatile.Write(ref preparedClimbingMoveLoad, prepared);
        }

        private bool RestoreClimbingMoveSave(NativeWorldRestoreContext restore)
        {
            var prepared = Interlocked.Exchange(ref preparedClimbingMoveLoad, null);
            Volatile.Write(ref restoredClimbingMoveLoad, null);
            if (restore.Mission?.IsSave != true || prepared?.MissionId != restore.Mission.SessionId) return true;
            if (settings.EnableMod)
                Volatile.Write(ref restoredClimbingMoveLoad, prepared);
            return true;
        }

        private void TakeRestoredClimbingMoveOrders()
        {
            var prepared = Volatile.Read(ref restoredClimbingMoveLoad);
            if (prepared == null) return;
            var context = Shared.MissionEvents.CurrentContext;
            if (context == null) return;
            if (Interlocked.CompareExchange(ref restoredClimbingMoveLoad, null, prepared) != prepared ||
                context.SessionId != prepared.MissionId) return;
            foreach (ClimbingMoveOrder order in prepared.Orders)
                if (TryGetClimbingMoveUnit(order, out var unit) &&
                    ((TryReadClimbingLanding(order.UnitId, unit, out bool ladder, out int x, out int y) &&
                      ladder == order.Ladder && x == order.LandingX && y == order.LandingY) ||
                     ArrivedFromClimbing(unit, order)))
                    climbingMoveOrders[order.UnitId] = order;
        }
    }
}
