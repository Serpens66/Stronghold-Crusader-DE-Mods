using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using APIShared.Patching;
using APIShared.Simulation;
using BepInEx.Bootstrap;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using MonoMod.Utils;
using SHCDESE.API;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string SiegeCandidateHookId = "InGameTestFramework.FixesSiegeTentCandidates";
        private static SafeIlHook siegeCandidateGuard, siegeCandidateProductionHook;
        private static ILHook siegeCandidateHook;
        private static ILHook callbackProbeCorrection, callbackProbeObserver;
        private static string siegeCandidateStartupFailure;
        private static SiegeCandidateCapture siegeCandidateCapture;

        internal static bool WantsSiegeTentCandidates(Step step) =>
            string.Equals(step.Do, "SiegeTent.Observe", StringComparison.OrdinalIgnoreCase) && step.Arg(0, "") == "candidates";

        internal static void PrepareSiegeTentCandidates()
        {
            try
            {
                Runner.Require(Chainloader.PluginInfos.TryGetValue("fixes", out var fixes), "Fixes is missing");
                var module = fixes.Instance.GetType().Assembly.ManifestModule;
                using (var file = File.OpenRead(fixes.Location))
                using (var sha = SHA256.Create())
                    Runner.Require(module.ModuleVersionId == SiegeDirectionFixesModule &&
                        BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == SiegeDirectionFixesSha,
                        "the candidate observer requires the reviewed Fixes 1.31.1 assembly");
                var target = module.ResolveMethod(0x060001C1) as MethodInfo;
                Runner.Require(target != null && !target.IsStatic && target.ReturnType == typeof(int) &&
                    target.GetParameters().Select(parameter => parameter.ParameterType)
                        .SequenceEqual(new[] { typeof(int), typeof(int), typeof(int) }), "the Fixes footprint callback ABI changed");

                Runner.Require(Chainloader.PluginInfos.TryGetValue(SiegeDirectionOwner, out var bugfixes), "BugfixesAndQoL is missing");
                var correction = bugfixes.Instance.GetType().Assembly.GetType(
                    "BugfixesAndQoL.SiegeCrew.FixesSiegeTentDirectionCorrection", true);
                siegeCandidateProductionHook = ReadSiegeDirectionField(null, correction, "hook") as SafeIlHook;
                Runner.Require(siegeCandidateProductionHook?.IsApplied == true && Equals(siegeCandidateProductionHook.Target, target),
                    "the production direction hook must be applied before the test observer");
                VerifyPublishedCallbackComposition();

                siegeCandidateGuard = SafeIlHook.Wrap(FrameworkPlugin.Guid, SiegeCandidateHookId, target, ObserveCandidateReturns,
                    FrameworkPlugin.Log);
                using (var definition = new DynamicMethodDefinition(target))
                {
                    using (var il = new ILContext(definition.Definition))
                    {
                        il.ReferenceBag = RuntimeILReferenceBag.Instance;
                        il.Invoke(siegeCandidateGuard.Manipulator);
                    }
                    Runner.Require(siegeCandidateGuard.IsApplied && DetourHelper.GetNativeStart(definition.Generate()) != IntPtr.Zero,
                        "the Fixes footprint observer failed validation on the original IL copy");
                }

                siegeCandidateHook = new ILHook(target, siegeCandidateGuard.Manipulator,
                    new ILHookConfig { ManualApply = true, ID = SiegeCandidateHookId, After = new[] { siegeCandidateProductionHook.Id } });
                long validationRuns = siegeCandidateGuard.Runs;
                long productionRuns = siegeCandidateProductionHook.Runs;
                siegeCandidateHook.Apply();
                Runner.Require(siegeCandidateGuard.Runs > validationRuns && siegeCandidateGuard.IsApplied && siegeCandidateProductionHook.IsApplied &&
                    siegeCandidateProductionHook.Runs > productionRuns,
                    "the managed Fixes callback did not retain both the correction and the observer");
                AcceptLog.Info("SIEGE_TENT_CANDIDATE_HOOK token=060001C1 order=after-production marshalledCallbackVerified=True");
            }
            catch (Exception error)
            {
                siegeCandidateStartupFailure = error.Message;
                AcceptLog.Warn("SIEGE_TENT_CANDIDATE_UNAVAILABLE " + error.Message);
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CallbackProbe(int footprint, int center, int owner);
        private delegate int InvokeCallbackProbe(IntPtr callback, int footprint, int center, int owner);

        private sealed class CallbackProbeTarget
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal int Invoke(int footprint, int center, int owner) => footprint * 10000 + center * 100 + owner;
        }

        private static void VerifyPublishedCallbackComposition()
        {
            const string correctionId = SiegeCandidateHookId + ".ProbeCorrection";
            CallbackProbe callback = new CallbackProbeTarget().Invoke;
            IntPtr published = Marshal.GetFunctionPointerForDelegate(callback);
            InvokeCallbackProbe invoke;
            using (var definition = new DynamicMethodDefinition("InvokePublishedSiegeProbe", typeof(int),
                       new[] { typeof(IntPtr), typeof(int), typeof(int), typeof(int) }))
            {
                var types = definition.Definition.Module.TypeSystem;
                var signature = new Mono.Cecil.CallSite(types.Int32) { CallingConvention = Mono.Cecil.MethodCallingConvention.C };
                for (int i = 0; i < 3; ++i) signature.Parameters.Add(new Mono.Cecil.ParameterDefinition(types.Int32));
                var il = definition.Definition.Body.GetILProcessor();
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldarg_3);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Calli, signature);
                il.Emit(OpCodes.Ret);
                // Force the unmanaged call path. Marshal round-tripping can return the original managed delegate.
                var caller = DMDGenerator<DMDEmitMethodBuilderGenerator>.Generate(definition, null);
                invoke = (InvokeCallbackProbe)Delegate.CreateDelegate(typeof(InvokeCallbackProbe), caller);
            }

            Runner.Require(invoke(published, 3, 5, 7) == 30507, "the baseline marshalled footprint callback returned the wrong value");
            callbackProbeCorrection = new ILHook(callback.Method, il =>
            {
                var cursor = new ILCursor(il).Goto(il.Body.Instructions.Last(), MoveType.AfterLabel);
                cursor.Emit(OpCodes.Ldc_I4, 13);
                cursor.Emit(OpCodes.Add);
            }, new ILHookConfig { ID = correctionId, ManualApply = true });
            callbackProbeCorrection.Apply();
            Runner.Require(invoke(published, 3, 5, 7) == 30520, "the published callback bypassed the first managed IL hook");
            int observed = 0;
            callbackProbeObserver = new ILHook(callback.Method, il =>
            {
                var cursor = new ILCursor(il).Goto(il.Body.Instructions.Last(), MoveType.AfterLabel);
                cursor.Emit(OpCodes.Dup);
                cursor.EmitDelegate<Action<int>>(result => observed = result);
            }, new ILHookConfig { ID = SiegeCandidateHookId + ".ProbeObserver", After = new[] { correctionId }, ManualApply = true });
            callbackProbeObserver.Apply();
            Runner.Require(invoke(published, 3, 5, 7) == 30520 && observed == 30520,
                "the published callback bypassed the composed observer or the observer ran before the correction");
            GC.KeepAlive(callback);
        }

        private static void ObserveCandidateReturns(ILContext il)
        {
            var returns = il.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToArray();
            Runner.Require(returns.Length == 9, "the nine reviewed Fixes returns changed");
            // This return is IL_024E in the original assembly. Earlier edits can shift the offsets.
            var directionRejected = returns[7];
            var branch = directionRejected.Previous?.Previous;
            var advance = branch?.Operand is ILLabel label ? label.Target : branch?.Operand as Instruction;
            Runner.Require(directionRejected.Previous?.OpCode == OpCodes.Ldc_I4_0 &&
                (branch?.OpCode == OpCodes.Ble || branch?.OpCode == OpCodes.Ble_S) &&
                advance?.OpCode == OpCodes.Ldloc_S && advance.Operand is Mono.Cecil.Cil.VariableDefinition index && index.Index == 18,
                "the Fixes direction rejection and scan-advance contract changed");

            var cursor = new ILCursor(il);
            foreach (var instruction in returns)
            {
                // This is an instance callback on Fixes' compiler-generated singleton. Ret still consumes the original result.
                cursor.Goto(instruction, MoveType.AfterLabel);
                cursor.Emit(OpCodes.Dup);
                cursor.Emit(OpCodes.Ldarg_1);
                cursor.Emit(OpCodes.Ldarg_2);
                cursor.Emit(OpCodes.Ldarg_3);
                cursor.Emit(ReferenceEquals(instruction, directionRejected) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                cursor.EmitDelegate<Action<int, int, int, int, bool>>(RecordCandidateFootprint);
            }
        }

        private static void RecordCandidateFootprint(int decision, int footprint, int center, int owner, bool directionRejected)
        {
            var capture = Volatile.Read(ref siegeCandidateCapture);
            if (capture == null || capture.Owner != owner || capture.Finished) return;
            try { capture.Record(decision, footprint, center, directionRejected); }
            catch (Exception error) { capture.Fault(error); }
        }

        private static SiegeCandidateCapture StartSiegeCandidateCapture(long session, int owner, int enemy)
        {
            Runner.Require(siegeCandidateStartupFailure == null && siegeCandidateHook != null &&
                siegeCandidateGuard?.IsApplied == true && siegeCandidateProductionHook?.IsApplied == true,
                siegeCandidateStartupFailure ?? "the Fixes footprint observer was not installed at startup");
            var capture = new SiegeCandidateCapture(session, owner, enemy);
            Runner.Require(Interlocked.CompareExchange(ref siegeCandidateCapture, capture, null) == null,
                "an earlier Fixes candidate capture is still open");
            return capture;
        }

        private sealed unsafe class SiegeCandidateCapture
        {
            private const int FootprintsPerCenter = 8;
            private readonly Sample[] samples = new Sample[32];
            private readonly long session;
            private readonly int enemy;
            private int observedCenters;
            private int forwardTile = -1, forwardAccepted, forwardRejected, forwardDirectionRejected;
            private string failure;
            private bool firstBuild;

            internal SiegeCandidateCapture(long session, int owner, int enemy)
            { this.session = session; Owner = owner; this.enemy = enemy; }
            internal int Owner { get; }
            internal bool Finished => firstBuild || Failure != null;
            internal string Failure => Volatile.Read(ref failure);
            internal bool FirstBuildMatched { get; private set; }

            internal void Fault(Exception error) => Volatile.Write(ref failure, error.Message);
            internal void SetForwardTile(int tile) => forwardTile = tile;

            internal void Record(int decision, int footprint, int center, bool directionRejected)
            {
                if (FrameworkPlugin.Missions.Current?.SessionId != session || !SimulationTickEvents.TryGetCurrentTick(out int tick)) return;
                var players = GamePlayerManagerAPI.Instance;
                if (!players.TryGetPlayerResourcesById(Owner, out var attacker) || attacker->r_AISiegeState < 2 ||
                    attacker->r_AISiegeState > 6 || attacker->r_SiegeAttackTargetPlayerId != enemy) return;
                int index = observedCenters == 0 ? 0 : (observedCenters - 1) % samples.Length;
                if (observedCenters == 0 || samples[index].Center != center || samples[index].Tick != tick ||
                    samples[index].Rejected > 0 || samples[index].Accepted == FootprintsPerCenter)
                {
                    if (!players.TryGetPlayerResourcesById(enemy, out var target)) return;
                    index = observedCenters++ % samples.Length;
                    samples[index] = new Sample { Tick = tick, Center = center, FirstFootprint = footprint,
                        EnemyX = (int)target->r_KeepDoorTilePositionX, EnemyY = (int)target->r_KeepDoorTilePositionY,
                        RejectedFootprint = -1 };
                }

                ref var sample = ref samples[index];
                if (decision == 1) ++sample.Accepted;
                else if (decision == 0)
                {
                    ++sample.Rejected;
                    if (sample.RejectedFootprint < 0) sample.RejectedFootprint = footprint;
                    if (directionRejected) ++sample.DirectionRejected;
                }
                else throw new InvalidOperationException("unexpected Fixes footprint return value " + decision);
                if (center != forwardTile) return;
                if (decision == 1) ++forwardAccepted;
                else ++forwardRejected;
                if (directionRejected) ++forwardDirectionRejected;
            }

            internal void RecordFirstBuild(int id, uint global, int x, int y, bool referenceLive)
            {
                if (Finished) return;
                firstBuild = true;
                try
                {
                    var tiles = GameTileManagerAPI.Instance;
                    Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int tick) && tiles.IsTileInsideMapBounds(x + 1, y + 1),
                        "the first native tent did not expose a valid simulation tick and center");
                    int builtCenter = tiles.GetTileId(x + 1, y + 1);
                    int first = Math.Max(0, observedCenters - samples.Length);
                    for (int i = first; i < observedCenters; ++i)
                    {
                        var sample = samples[i % samples.Length];
                        bool built = sample.Center == builtCenter && sample.Tick == tick && sample.Accepted > 0 && sample.Rejected == 0;
                        FirstBuildMatched |= built;
                        var center = tiles.IsValidTileId(sample.Center) ? tiles.GetTileVectorFromId(sample.Center) : default;
                        AcceptLog.Info($"SIEGE_TENT_CANDIDATE tick={sample.Tick} row={i + 1} owner={Owner} " +
                            $"enemy={enemy}@{sample.EnemyX},{sample.EnemyY} center={sample.Center}@{center.X},{center.Y} " +
                            $"firstFootprint={sample.FirstFootprint} rejectedFootprint={sample.RejectedFootprint} " +
                            $"accept={sample.Accepted} reject={sample.Rejected} directionReject={sample.DirectionRejected} built={built}");
                    }
                    AcceptLog.Info($"SIEGE_TENT_CANDIDATE_BUILD tick={tick} owner={Owner} enemy={enemy} id={id}/{global} " +
                        $"origin={x},{y} center={builtCenter} matched={FirstBuildMatched} retained={observedCenters - first} omitted={first}");
                    if (forwardTile >= 0)
                    {
                        string evidence = !referenceLive ? "reference-missing" :
                            forwardDirectionRejected > 0 ? "direction-rejected" :
                            forwardRejected > 0 ? "other-rejection" :
                            forwardAccepted == 0 ? "forward-not-visited" :
                            builtCenter == forwardTile ? "forward-built" : "footprints-accepted-without-build";
                        AcceptLog.Info($"SIEGE_TENT_FORWARD tick={tick} owner={Owner} enemy={enemy} tile={forwardTile} " +
                            $"accepted={forwardAccepted} rejected={forwardRejected} directionReject={forwardDirectionRejected} " +
                            $"built={builtCenter == forwardTile} referenceLive={referenceLive} evidence={evidence}");
                    }
                }
                catch (Exception error) { Fault(error); }
            }

            private struct Sample
            {
                internal int Tick, Center, EnemyX, EnemyY, FirstFootprint, RejectedFootprint, Accepted, Rejected, DirectionRejected;
            }
        }
    }
}
