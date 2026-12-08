using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using APIShared.DependencyBootstrap;
using APIShared.Patching;
using BepInEx;
using BepInEx.Logging;
using Iced.Intel;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using RedBird.X64.Extensions;
using SHCDESE.API.LowLevel;
using static Iced.Intel.AssemblerRegisters;
using NativeInstruction = Iced.Intel.Instruction;

[assembly: EarlyPluginActivationProvider("BugfixesAndQoL_Serp", "harassment-order-arguments", "fixes",
    "BugfixesAndQoL.SiegeCrew.FixesHarassmentOrderCorrection", "BeforeFixes")]

namespace BugfixesAndQoL.SiegeCrew
{
    public static class FixesHarassmentOrderCorrection
    {
        private const string HookId = "BugfixesAndQoL.FixesHarassmentOrder";
        private const string GeneratorBody = "C2207FFA99D98028D89B0710B8D603171F4AD00E1AFE2A308EF148F3096D98F8";
        private const string NativeSha256 = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int SiteRva = 0x2EFCB;
        private static readonly byte[] SiteBytes =
        {
            0x42, 0x89, 0xBC, 0x29, 0xB8, 0xCE, 0x4C, 0x06,
            0x48, 0x8D, 0x0D, 0x46, 0x77, 0xC9, 0x07,
            0x89, 0x44, 0x24, 0x20, 0xE8, 0x7D, 0xF9, 0x0E, 0x00
        };
        private static readonly MethodInfo EmitMethod = typeof(FixesHarassmentOrderCorrection)
            .GetMethod(nameof(Emit), BindingFlags.Static | BindingFlags.NonPublic);
        private static SafeIlHook hook;
        private static ManualLogSource log;
        private static IntPtr activation;
        private static bool fixesOptionEnabled;

        public static void BeforeFixes(EarlyPluginActivationContext context)
        {
            if (hook != null) return;
            log = Logger.CreateLogSource("FixesHarassmentOrder");
            try
            {
                if (context?.Target.Guid != "fixes" || context.Owner.Guid != "BugfixesAndQoL_Serp" ||
                    context.LoadedType.Assembly.ManifestModule.ModuleVersionId != context.LoadedModuleVersionId)
                    throw new InvalidOperationException("The selected Fixes plugin identity is unavailable.");
                var type = context.LoadedType.Assembly.GetType("Fixes.Detours.FixesAIDetours+<>c", true);
                var generator = type.GetMethod("<.ctor>b__7_0", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new[] { typeof(Assembler), typeof(ReadOnlySpan<NativeInstruction>), typeof(ulong) }, null);
                if (generator == null || generator.ReturnType != typeof(void) || !IsKnownGenerator(generator))
                    throw new InvalidOperationException("The Fixes 1.31.1 harassment order generator has changed.");

                activation = Marshal.AllocHGlobal(sizeof(int));
                SetEnabled(false);
                if (!SafeIlHook.TryInstall(context.Owner.Guid, HookId, generator, CorrectGenerator,
                    log, out hook, out string reason))
                    throw new InvalidOperationException(reason);
            }
            catch (Exception error)
            {
                SetEnabled(false);
                Shared.DebugLogHelper.LogError(log, "FIXES_HARASSMENT_ORDER_UNAVAILABLE: " + error.Message);
            }
        }

        internal static void ApplyInitialSettings(PluginInfo fixes, bool enabled, ManualLogSource logger)
        {
            fixesOptionEnabled = fixes.Instance.Config.TryGetEntry<bool>("HarassingTentIdleEngineersFix", "Enabled", out var option) && option.Value;
            SetEnabled(enabled);
            if (enabled && fixesOptionEnabled && log == null)
                Shared.DebugLogHelper.LogError(logger, "FIXES_HARASSMENT_ORDER_UNAVAILABLE: early provider did not run. Verify the APIShared plugin and patcher pair.");
        }

        internal static unsafe void SetEnabled(bool enabled)
        {
            if (activation != IntPtr.Zero) Volatile.Write(ref *(int*)activation, enabled && fixesOptionEnabled ? 1 : 0);
        }

        internal static bool IsKnownGenerator(MethodInfo method)
        {
            var body = method.GetMethodBody()?.GetILAsByteArray();
            if (body == null) return false;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(body)).Replace("-", "") == GeneratorBody;
        }

        internal static void CorrectGenerator(ILContext il)
        {
            var target = il.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Call &&
                instruction.Operand is MethodReference called &&
                called.DeclaringType.FullName == typeof(AssemblerExtensions).FullName &&
                called.Name == nameof(AssemblerExtensions.X64FastcallSafe) && called.Parameters.Count == 7);
            if (target.Next?.OpCode != OpCodes.Ret)
                throw new InvalidOperationException("Unexpected instructions after the Fixes order call.");
            // Leave the original call instruction in place as a possible incoming IL boundary.
            target.OpCode = OpCodes.Ldarg_2;
            target.Operand = null;
            new ILCursor(il).Goto(target, MoveType.After).Emit(OpCodes.Call, EmitMethod);
        }

        private static void Emit(Assembler assembler, ulong target, int count, Action<Assembler> prepare,
            bool preserveRax, bool preserveXmm, AssemblerExtensions.X64StackArgument[] arguments,
            ReadOnlySpan<NativeInstruction> displaced)
        {
            bool knownArguments = count == 6 && prepare == null && preserveRax && !preserveXmm &&
                arguments?.Length == 2 &&
                arguments[0]?.SourceType == AssemblerExtensions.X64ArgumentSourceType.FromOriginalStack &&
                arguments[0].Value == 0 &&
                arguments[1]?.SourceType == AssemblerExtensions.X64ArgumentSourceType.FromOriginalStack &&
                arguments[1].Value == 1;
            string reason = "The Fixes generator's argument descriptors have changed.";
            if (!knownArguments || !TryValidateNativeSite(displaced, out reason))
            {
                Shared.DebugLogHelper.LogError(log, "FIXES_HARASSMENT_ORDER_UNAVAILABLE: " + reason);
                assembler.X64FastcallSafe(target, count, prepare, preserveRax, preserveXmm, arguments);
                return;
            }

            EmitVerifiedCall(assembler, target, unchecked((ulong)activation.ToInt64()), displaced[2]);
            Shared.DebugLogHelper.LogInfo(log, "FIXES_HARASSMENT_ORDER_EMITTED: verified RVA 0x2EFCB, 8/7/4/5 bytes, restored caller-stack arguments.");
        }

        internal static void EmitVerifiedCall(Assembler assembler, ulong target, ulong gate, NativeInstruction argumentStore)
        {
            var arguments = new[]
            {
                new AssemblerExtensions.X64StackArgument(AssemblerExtensions.X64ArgumentSourceType.FromOriginalStack, 0),
                new AssemblerExtensions.X64StackArgument(AssemblerExtensions.X64ArgumentSourceType.FromOriginalStack, 1)
            };
            var original = assembler.CreateLabel();
            var done = assembler.CreateLabel();
            assembler.pushfq();
            assembler.push(rax);
            assembler.mov(rax, gate);
            assembler.cmp(__byte_ptr[rax], 0);
            assembler.pop(rax);
            assembler.je(original);
            assembler.popfq();
            assembler.AddInstruction(argumentStore);
            // RedBird reads at entry-SP+28h and +30h. This inline site is before
            // CALL, so its fifth and sixth arguments live at caller-SP+20h and +28h.
            assembler.lea(rsp, __[rsp - 8]);
            assembler.X64FastcallSafe(target, 6, null, true, false, arguments);
            assembler.lea(rsp, __[rsp + 8]);
            assembler.jmp(done);
            assembler.Label(ref original);
            assembler.popfq();
            assembler.X64FastcallSafe(target, 6, null, true, false, arguments);
            assembler.Label(ref done);
            assembler.nop();
        }

        private static bool TryValidateNativeSite(ReadOnlySpan<NativeInstruction> displaced, out string reason)
        {
            try
            {
                var library = CrusaderLibrary.Instance;
                if (!library.IsLibraryLoaded())
                    throw new InvalidOperationException("Native library is unavailable.");
                CrusaderLibraryLoadContext context = null;
                library.LibraryLoaded += loaded => context = loaded; // Already loaded: runs synchronously.
                if (context == null || context.Memory.Length < SiteRva + SiteBytes.Length)
                    throw new InvalidOperationException("Native snapshot is unavailable.");
                using (var process = Process.GetCurrentProcess())
                {
                    var module = process.Modules.Cast<ProcessModule>().Single(entry => entry.BaseAddress == context.ModuleHandle &&
                        string.Equals(entry.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase));
                    if (module.ModuleMemorySize < SiteRva + SiteBytes.Length ||
                        Shared.DebugLogHelper.GetFileSha256(module.FileName) != NativeSha256)
                        throw new InvalidOperationException("Native image does not match the audited DLL.");
                }
                var address = context.ModuleHandle + SiteRva;
                ulong ip = unchecked((ulong)address.ToInt64());
                if (displaced.Length != 4 || displaced[0].IP != ip || displaced[0].Length != 8 ||
                    displaced[1].IP != ip + 8 || displaced[1].Length != 7 ||
                    displaced[2].IP != ip + 15 || displaced[2].Length != 4 ||
                    displaced[2].Code != Iced.Intel.Code.Mov_rm32_r32 || displaced[2].MemoryBase != Register.RSP ||
                    displaced[2].MemoryDisplacement64 != 0x20 || displaced[2].Op1Register != Register.EAX ||
                    displaced[3].IP != ip + 19 || displaced[3].Length != 5 ||
                    displaced[3].NearBranchTarget != ip - SiteRva + 0x11E960 ||
                    !context.Memory.Slice(SiteRva, SiteBytes.Length).SequenceEqual(SiteBytes))
                    throw new InvalidOperationException("The 0x2EFCB displaced instructions or target have changed.");
                var live = new byte[SiteBytes.Length];
                Marshal.Copy(address, live, 0, live.Length);
                if (!SiteBytes.SequenceEqual(live))
                    throw new InvalidOperationException("A foreign patch changed RVA 0x2EFCB. Expected " +
                        BitConverter.ToString(SiteBytes) + ", found " + BitConverter.ToString(live) + ".");
                reason = string.Empty;
                return true;
            }
            catch (Exception error)
            {
                reason = error.Message;
                return false;
            }
        }
    }
}
