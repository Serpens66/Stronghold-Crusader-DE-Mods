using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Input;
using APIShared.Networking;
using APIShared.Simulation;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using DesyncTest;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace WallAbrissProbe
{
    [BepInPlugin(Guid, "Wall Abriss Probe", "0.1.0")]
    [BepInDependency("APIShared_Serp", "0.84.0")]
    [BepInDependency("BugfixesAndQoL_Serp", "1.0.245")]
    [BepInDependency("DesyncTest_Serp")]
    public sealed partial class WallAbrissProbePlugin : BaseUnityPlugin
    {
        private const string Guid = "WallAbrissProbe_Serp";
        private const string AreaNamespace = "BugfixesAndQoL.AreaDemolition.";
        private const int PendingLimit = 1024;
        private const int DrainLimit = 64;

        private static readonly ConcurrentQueue<string> pending = new ConcurrentQueue<string>();
        private static readonly Harmony harmony = new Harmony(Guid);
        private static ManualLogSource log;
        private static SynchronizationContext main;
        private static MissionContext mission;
        private static ManagedContract contract;
        private static int queueSize, drainPosted, dropped, failures, initialized, firstTick;

        [ThreadStatic] private static Command areaCommand;

        private void Awake()
        {
            log = Logger;
            main = SynchronizationContext.Current;
            if (main == null)
            {
                log.LogError(Stamp("WALL_ABRISS_UNAVAILABLE no Unity synchronization context"));
                return;
            }

            try
            {
                var api = ApiShared.ForMod(Guid);
                if (!api.TryGetMissionLifecycle(out var lifecycle, out var diagnostic) ||
                    !lifecycle.TryRegisterObserver("wall-abriss", Started, Ended, null, out diagnostic))
                    throw new InvalidOperationException(diagnostic.ToString());
                if (!WallChoreObservation.TryRegister(ObserveChore))
                    throw new InvalidOperationException("DesyncTest refused the Chore 41 observer.");

                var assembly = Chainloader.PluginInfos["BugfixesAndQoL_Serp"].Instance.GetType().Assembly;
                contract = new ManagedContract(assembly);
                contract.Install(harmony);
                AttachCombatObservations();
                CrusaderLibrary.Instance.LibraryLoaded += NativeLoaded;
                Volatile.Write(ref initialized, 1);
                Emit("WALL_ABRISS_READY native=chore41 managed=chore106,gesture");
            }
            catch (Exception error)
            {
                log.LogError(Stamp("WALL_ABRISS_UNAVAILABLE " + error));
            }
        }

        private static void NativeLoaded(CrusaderLibraryLoadContext context)
        {
            WallState.InitializeRemainder(context);
            if (!SimulationTickEvents.TryRegister(Guid, "wall-abriss-first-tick", ObserveTick, out string error))
                Emit("WALL_ABRISS_TICK_UNAVAILABLE " + error);
        }

        private static void Started(MissionLifecycleNotification args)
        {
            if (!args.Context.Mode.IsRealMultiplayer) return;
            Volatile.Write(ref firstTick, 0);
            Volatile.Write(ref mission, args.Context);
            Emit($"WALL_ABRISS_MISSION session={args.Context.SessionId} host={args.Context.IsHost} " +
                 $"player={args.Context.LocalPlayerId} source={args.Context.FilePath}");
            Emit($"WALL_ABRISS_COMBAT_FOCUS session={args.Context.SessionId} slots=1072,1918,1936,3291");
        }

        private static void Ended(MissionLifecycleNotification args)
        {
            var current = Volatile.Read(ref mission);
            if (current?.SessionId == args.Context.SessionId)
                Interlocked.CompareExchange(ref mission, null, current);
        }

        private static MissionContext Active => Volatile.Read(ref initialized) == 1 ? Volatile.Read(ref mission) : null;

        private static void ObserveTick(int tick)
        {
            var current = Active;
            if (current == null) return;
            if (Volatile.Read(ref firstTick) == 0 && Interlocked.Exchange(ref firstTick, 1) == 0)
                Emit($"WALL_ABRISS_FIRST_TICK session={current.SessionId} tick={tick}");
            ObserveOxTether(current.SessionId, tick);
        }

        private static int? ActualTick() => SimulationTickEvents.TryGetCurrentTick(out int tick) ? tick : (int?)null;

        private static void ObserveChore(int tick, int player, int command, int plannedTick, int tile, bool after)
        {
            var current = Active;
            if (current == null) return;
            try
            {
                var context = new Command(current.SessionId, 41, tick, player, command, plannedTick);
                EmitTile(context, tile, after ? "after" : "before", null, WallState.ReadStock(player));
            }
            catch (Exception error) { ReportFailure("chore41", error); }
        }

        private static void ReceivePrefix(object __0, out Command __state)
        {
            __state = areaCommand;
            areaCommand = null;
            var current = Active;
            if (current == null) return;
            try
            {
                var packet = contract.Packet.GetValue(__0);
                if (packet == null || (byte)contract.PacketKind.GetValue(packet) != contract.ApplyPacketKind) return;
                var context = new Command(current.SessionId, 106, ActualTick(),
                    (int)contract.Sender.GetValue(__0), (int)contract.CommandId.GetValue(__0),
                    (int)contract.ScheduledTick.GetValue(__0));
                areaCommand = context;
                Emit($"WALL_ABRISS_COMMAND {context} stage=received operation={contract.Operation.GetValue(packet)} " +
                     $"batch={contract.Batch.GetValue(packet)} digest={contract.Digest.GetValue(packet)}");
            }
            catch (Exception error) { ReportFailure("chore106 receive", error); }
        }

        private static void ReceiveFinalizer(Command __state, Exception __exception)
        {
            var context = areaCommand;
            areaCommand = __state;
            if (context == null) return;
            Emit($"WALL_ABRISS_COMMAND {context} stage=finished apply={context.ApplyEntered} " +
                 $"exception={__exception?.GetType().Name ?? "-"}");
        }

        private static void ApplyPrefix(Array __1, out TileTarget[] __state)
        {
            __state = null;
            var context = areaCommand;
            if (context == null || __1 == null) return;
            try
            {
                context.ApplyEntered = true;
                var stock = WallState.ReadStock(context.Player);
                // The authenticated decoder bounds the array to 32 targets.
                var walls = new TileTarget[__1.Length];
                for (int i = 0; i < __1.Length; i++)
                {
                    var target = __1.GetValue(i);
                    if (target == null || !contract.WallKind.Equals(contract.TargetKind.GetValue(target))) continue;
                    var wall = new TileTarget((int)contract.TargetTile.GetValue(target), i);
                    walls[i] = wall;
                    EmitTile(context, wall.Tile, "before", null, stock);
                }
                __state = walls;
            }
            catch (Exception error) { ReportFailure("chore106 before", error); }
        }

        private static void ApplyPostfix(Array __result, TileTarget[] __state)
        {
            var context = areaCommand;
            if (context == null || __state == null) return;
            try
            {
                var stock = WallState.ReadStock(context.Player);
                foreach (var wall in __state)
                {
                    if (wall == null) continue;
                    var result = __result != null && wall.Index < __result.Length ? __result.GetValue(wall.Index) : null;
                    string status = result != null ? contract.ResultStatus.GetValue(result)?.ToString() : "missing-result";
                    EmitTile(context, wall.Tile, "after", status, stock);
                }
            }
            catch (Exception error) { ReportFailure("chore106 after", error); }
        }

        private static void SinglePostfix(int __0, int __1, int __2, bool __result)
        {
            var current = Active;
            if (current == null) return;
            try
            {
                Emit($"WALL_ABRISS_GESTURE session={current.SessionId} kind=single shift={InputState.PhysicalShiftHeld} " +
                     $"player={__2} x={__0} y={__1} passedToVanilla={__result}");
            }
            catch (Exception error) { ReportFailure("single gesture", error); }
        }

        private static void AreaPrefix(object __1)
        {
            var current = Active;
            if (current == null) return;
            try
            {
                var start = contract.SelectionStart.GetValue(__1);
                int? tile = start == null ? null : (int?)contract.TargetTile.GetValue(start);
                Emit($"WALL_ABRISS_GESTURE session={current.SessionId} kind=area " +
                     $"shift={contract.SelectionShift.GetValue(__1)} player={current.LocalPlayerId} startTile={tile}");
            }
            catch (Exception error) { ReportFailure("area gesture", error); }
        }

        private static void EmitTile(Command command, int tile, string stage, string result, string stock)
        {
            Emit($"WALL_ABRISS_TILE {command} stage={stage} tile={tile} result={result ?? "-"} {WallState.ReadTile(tile)} {stock}");
        }

        internal static void Emit(string message)
        {
            if (Interlocked.Increment(ref queueSize) > PendingLimit)
            {
                Interlocked.Decrement(ref queueSize);
                Interlocked.Increment(ref dropped);
                return;
            }
            pending.Enqueue(Stamp(message));
            RequestDrain();
        }

        private static string Stamp(string message) => $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";

        private static void RequestDrain()
        {
            if (Interlocked.Exchange(ref drainPosted, 1) != 0) return;
            try { main.Post(Drain, null); }
            catch
            {
                Interlocked.Exchange(ref drainPosted, 0);
                Interlocked.Increment(ref failures);
            }
        }

        private static void Drain(object ignored)
        {
            try
            {
                int loss = Interlocked.Exchange(ref dropped, 0);
                if (loss != 0) log.LogWarning(Stamp($"WALL_ABRISS_DROPPED records={loss}"));
                for (int i = 0; i < DrainLimit && pending.TryDequeue(out var line); i++)
                {
                    Interlocked.Decrement(ref queueSize);
                    log.LogInfo(line);
                }
            }
            finally
            {
                Interlocked.Exchange(ref drainPosted, 0);
                if (!pending.IsEmpty || Volatile.Read(ref dropped) != 0) RequestDrain();
            }
        }

        private static void ReportFailure(string source, Exception error)
        {
            int count = Interlocked.Increment(ref failures);
            if (count <= 4) Emit($"WALL_ABRISS_OBSERVATION_FAILED source={source} count={count} exception={error.GetType().Name}");
        }

        private sealed class Command
        {
            private readonly string label;

            internal Command(long session, int opcode, int? tick, int player, int command, int plannedTick)
            {
                Player = player;
                label = $"session={session} opcode={opcode} tick={tick?.ToString() ?? "-"} " +
                        $"player={player} command={command} planned={plannedTick}";
            }

            internal int Player { get; }
            internal bool ApplyEntered { get; set; }
            public override string ToString() => label;
        }

        private sealed class TileTarget
        {
            internal TileTarget(int tile, int index) { Tile = tile; Index = index; }
            internal int Tile { get; }
            internal int Index { get; }
        }

        private sealed class ManagedContract
        {
            internal readonly PropertyInfo Packet, Sender, CommandId, ScheduledTick;
            internal readonly FieldInfo PacketKind, Operation, Batch, Digest, TargetKind, TargetTile, ResultStatus, SelectionStart, SelectionShift;
            internal readonly byte ApplyPacketKind;
            internal readonly object WallKind;
            private readonly MethodInfo receive, apply, single, area;

            internal ManagedContract(Assembly mod)
            {
                Type GetType(string name) => mod.GetType(AreaNamespace + name, throwOnError: true);
                var native = GetType("NativeDemolition");
                var runtime = GetType("Runtime");
                var target = GetType("DemolitionTarget");
                var result = GetType("ApplyResult");
                var packet = GetType("DemolitionSimulationPacket");
                var selection = GetType("SelectionSpec");
                var message = typeof(AuthenticatedChoreMessage<>).MakeGenericType(packet);
                const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

                receive = RequireMethod(GetType("DemolitionNetwork"), "ReceiveSimulation", typeof(void), message);
                Type targets = target.MakeArrayType();
                Type results = result.MakeArrayType();
                apply = native.GetMethod("Apply", members, null, new[] { typeof(int), targets, typeof(bool) }, null)
                    ?? RequireMethod(native, "Apply", results, typeof(int), targets);
                if (apply.ReturnType != results) throw new MissingMethodException(native.FullName, "Apply");
                single = RequireMethod(native, "VanillaSingle", typeof(bool), typeof(int), typeof(int), typeof(int),
                    typeof(int), typeof(int), typeof(int), typeof(bool), typeof(Action));
                area = RequireMethod(runtime, "Commit", typeof(void), GetType("ScreenRect"), selection);
                Packet = message.GetProperty("Packet");
                Sender = message.GetProperty("SenderPlayerId");
                CommandId = message.GetProperty("CommandId");
                ScheduledTick = message.GetProperty("ScheduledTick");
                PacketKind = packet.GetField("Kind", members);
                Operation = packet.GetField("Operation", members);
                Batch = packet.GetField("Batch", members);
                Digest = packet.GetField("Digest", members);
                TargetKind = target.GetField("Kind", members);
                TargetTile = target.GetField("TileId", members);
                ResultStatus = result.GetField("Status", members);
                SelectionStart = selection.GetField("Start", members);
                SelectionShift = selection.GetField("SameType", members);
                if (Packet?.PropertyType != packet || Sender?.PropertyType != typeof(int) ||
                    CommandId?.PropertyType != typeof(int) || ScheduledTick?.PropertyType != typeof(int) ||
                    PacketKind?.FieldType != typeof(byte) || Operation?.FieldType != typeof(long) ||
                    Batch?.FieldType != typeof(int) || Digest?.FieldType != typeof(string) ||
                    TargetKind?.FieldType != GetType("TargetKind") || TargetTile?.FieldType != typeof(int) ||
                    ResultStatus?.FieldType != GetType("ApplyStatus") || SelectionStart?.FieldType != target ||
                    SelectionShift?.FieldType != typeof(bool))
                    throw new MissingMemberException("Unexpected demolition observation data contract.");
                WallKind = Enum.Parse(TargetKind.FieldType, "Wall");
                ApplyPacketKind = Convert.ToByte(Enum.Parse(GetType("SimulationPacketKind"), "ApplyBatch"));
            }

            private static MethodInfo RequireMethod(Type type, string name, Type result, params Type[] parameters)
            {
                const BindingFlags methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                var method = type.GetMethod(name, methods, null, parameters, null);
                if (method?.ReturnType != result) throw new MissingMethodException(type.FullName, name);
                return method;
            }

            internal void Install(Harmony patcher)
            {
                HarmonyMethod Observe(string name) => new HarmonyMethod(typeof(WallAbrissProbePlugin), name);
                patcher.Patch(receive, prefix: Observe(nameof(ReceivePrefix)), finalizer: Observe(nameof(ReceiveFinalizer)));
                patcher.Patch(apply, prefix: Observe(nameof(ApplyPrefix)), postfix: Observe(nameof(ApplyPostfix)));
                patcher.Patch(single, postfix: Observe(nameof(SinglePostfix)));
                patcher.Patch(area, prefix: Observe(nameof(AreaPrefix)));
            }
        }
    }
}
