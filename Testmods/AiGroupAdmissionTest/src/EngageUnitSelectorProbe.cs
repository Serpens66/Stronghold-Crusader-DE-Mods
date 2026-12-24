#if ENGAGE_MELEE_OBSERVATION
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using APIShared.NativeSites;
using BepInEx.Logging;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API.LowLevel;
using static Iced.Intel.AssemblerRegisters;

namespace AiGroupAdmissionTest
{
    internal static class EngageUnitSelectorProbe
    {
        private const string Name = "Engage phase 4/5 unit selector observation";
        private const int Site = 0x122DEA, Selector = 0x111AF0, Tasks = 0x2E76F10;
        private static readonly byte[] Bytes = { 0x8B, 0xD5, 0x48, 0x8D, 0x0D, 0x1D, 0x41, 0xD5, 0x02, 0xE8, 0xF8, 0xEC, 0xFE, 0xFF };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Observation(int unit, int result);

        private static readonly Observation Callback = ReportResult;
        private static HookTransaction retained;
        private static Func<Fixture> fixture;
        private static ManualLogSource log;
        internal static bool Available { get; private set; }

        internal static void Install(CrusaderLibraryLoadContext context, ManualLogSource logger, Func<Fixture> current)
        {
            bool reserved = false;
            HookTransaction candidate = null;
            try
            {
                string image = Path.Combine(BepInEx.Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                    "Plugins", "x86_64", "CrusaderDE.dll");
                using (var input = File.OpenRead(image))
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != Fixture.EngageImageHash)
                        throw new InvalidOperationException("Unsupported native image.");
                ulong start = unchecked((ulong)context.ModuleHandle.ToInt64());
                if (!context.Memory.Slice(Site, Bytes.Length).SequenceEqual(Bytes))
                    throw new InvalidOperationException("The reference unit-selector span changed.");
                Shared.NativePatchGuard.Bind(context, logger);
                Shared.NativePatchGuard.RequireUnpatched(start + Site, Bytes.Length, Name, Name);
                var registration = NativeSiteRegistry.Register(Plugin.Guid, Name,
                    new[] { new NativeSiteSpan(Site, Bytes.Length, NativeSiteMode.Exclusive) });
                if (!registration.Succeeded) throw new InvalidOperationException(registration.Reason);
                reserved = true;
                candidate = new HookTransaction(context.Region,
                    SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                    new HookTransactionOptions
                    {
                        FailureMode = TransactionFailureMode.RollbackAndThrow,
                        OwnsHooks = false,
                        InstallOnCommit = false
                    });
                var handle = new HookHandle<X64InlineHook>();
                ulong observer = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(Callback).ToInt64());
                candidate.AddInline(handle, HookTarget.FromAddress(start + Site),
                    (a, code, resume) => Emit(a, code, resume, start, observer), hookSize: Bytes.Length, name: Name);
                var commit = candidate.Commit();
                if (!commit.IsCompleteSuccess || !handle.Success || handle.Hook == null ||
                    handle.Hook.DisplacedByteCount != Bytes.Length || handle.Hook.TargetAddress != start + Site)
                    throw new InvalidOperationException("The prepared unit-selector span differs.");
                Shared.NativePatchGuard.RequireUnpatched(handle.Hook, Name);
                fixture = current;
                log = logger;
                retained = candidate;
                handle.Hook.Enable();
                Shared.NativePatchGuard.Watch(handle.Hook, Name);
                Available = handle.Hook.IsInstalled;
            }
            catch (Exception error)
            {
                if (retained == null)
                {
                    candidate?.Dispose();
                    if (reserved) NativeSiteRegistry.Unregister(Plugin.Guid, Name);
                }
                logger.LogError("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] ENGAGE_UNIT_SELECTOR " + error);
            }
        }

        private static void Emit(Assembler a, ReadOnlySpan<Instruction> code, ulong resume, ulong image, ulong observer)
        {
            if (code.Length != 3 || code[1].IPRelativeMemoryAddress != image + Tasks ||
                code[2].NearBranchTarget != image + Selector || resume != image + Site + (uint)Bytes.Length)
                throw new InvalidOperationException("Unexpected selector call boundaries.");
            foreach (var instruction in code) a.AddInstruction(instruction);
            a.pushfq();
            a.push(rax);
            a.push(rcx);
            a.push(rdx);
            a.push(r8);
            a.push(r9);
            a.push(r10);
            a.push(r11);
            // Keep the call aligned and retain the Win64 shadow area and volatile vectors.
            a.sub(rsp, 128);
            a.movdqu(__xmmword_ptr[rsp + 32], xmm0);
            a.movdqu(__xmmword_ptr[rsp + 48], xmm1);
            a.movdqu(__xmmword_ptr[rsp + 64], xmm2);
            a.movdqu(__xmmword_ptr[rsp + 80], xmm3);
            a.movdqu(__xmmword_ptr[rsp + 96], xmm4);
            a.movdqu(__xmmword_ptr[rsp + 112], xmm5);
            a.mov(ecx, ebp);
            a.mov(edx, eax);
            a.mov(rax, observer);
            a.call(rax);
            a.movdqu(xmm0, __xmmword_ptr[rsp + 32]);
            a.movdqu(xmm1, __xmmword_ptr[rsp + 48]);
            a.movdqu(xmm2, __xmmword_ptr[rsp + 64]);
            a.movdqu(xmm3, __xmmword_ptr[rsp + 80]);
            a.movdqu(xmm4, __xmmword_ptr[rsp + 96]);
            a.movdqu(xmm5, __xmmword_ptr[rsp + 112]);
            a.add(rsp, 128);
            a.pop(r11);
            a.pop(r10);
            a.pop(r9);
            a.pop(r8);
            a.pop(rdx);
            a.pop(rcx);
            a.pop(rax);
            a.popfq();
            a.AddUnrestrictedJmp(resume);
        }

        private static void ReportResult(int unit, int result)
        {
            try { fixture()?.RecordEngageUnitSelector(unit, result); }
            catch (Exception error)
            {
                log.LogError("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] ENGAGE_UNIT_SELECTOR " + error);
            }
        }
    }
}
#endif
