using System;
using System.Runtime.InteropServices;
using APIShared.NativeSites;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API.LowLevel;
using Shared;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL
{
    internal sealed unsafe class AiEngageWallNative
    {
        internal const string Feature = "ai-engage-wall-fallback";
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int Site = 0x122DEA, UnitSearch = 0x111AF0, TaskResult = 0x2E76F10;
        private static readonly byte[] Reference =
        {
            0x8B, 0xD5, 0x48, 0x8D, 0x0D, 0x1D, 0x41, 0xD5, 0x02, 0xE8, 0xF8, 0xEC, 0xFE, 0xFF
        };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void OnUnitTargetMiss(int tribe, int unit);

        private HookTransaction transaction;
        private readonly HookHandle<X64InlineHook> handle = new HookHandle<X64InlineHook>();
        private Func<bool> integrity;

        internal bool IsAvailable => integrity != null;
        internal bool CheckIntegrity() => integrity?.Invoke() == true;

        internal void Install(CrusaderLibraryLoadContext context, OnUnitTargetMiss callback)
        {
            if (context == null || context.ModuleHandle == IntPtr.Zero ||
                !string.Equals(DebugLogHelper.InstalledNativeSha256(), NativeHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Requires the audited CrusaderDE.dll image.");
            if (!context.Memory.Slice(Site, Reference.Length).SequenceEqual(Reference))
                throw new InvalidOperationException("Engage Units selector call differs from its reference bytes.");
            ulong image = unchecked((ulong)context.ModuleHandle.ToInt64());
            ulong address = image + Site;
            NativePatchGuard.RequireUnpatched(address, Reference.Length, "Engage Units selector call", Feature);
            var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature,
                new[] { new NativeSiteSpan(Site, Reference.Length, NativeSiteMode.Exclusive) });
            if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);

            bool attemptedPublish = false;
            try
            {
                ulong callbackAddress = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(callback).ToInt64());
                transaction = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region, installOnCommit: false);
                transaction.AddInline(handle, HookTarget.FromAddress(address),
                    (assembler, original, resume) => Emit(assembler, original, resume, image, callbackAddress),
                    hookSize: Reference.Length, name: "EngageUnitTargetMiss");
                var result = transaction.Commit();
                var hook = handle.Hook;
                if (!result.IsCompleteSuccess || !handle.Success || hook == null || hook.IsInstalled ||
                    hook.TargetAddress != address || hook.DisplacedByteCount != Reference.Length ||
                    hook.StubAddress == IntPtr.Zero)
                    throw new InvalidOperationException("Unable to prepare the exact Engage Units call span: " + result);

                NativePatchGuard.RequireUnpatched(hook, Feature);
                attemptedPublish = true;
                hook.Enable();
                byte* live = (byte*)address;
                if (!hook.IsInstalled || live[0] != 0xFF || live[1] != 0x25 ||
                    *(int*)(live + 2) != 0 || *(long*)(live + 6) != hook.StubAddress.ToInt64())
                    throw new InvalidOperationException("The Engage Units call did not publish its audited indirect jump.");
                NativePatchGuard.Watch(hook, Feature);
                integrity = NativePatchGuard.CaptureIntegrity(new[] { hook }, Feature);
            }
            catch
            {
                if (!attemptedPublish)
                {
                    transaction?.Dispose();
                    transaction = null;
                    NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
                throw;
            }
        }

        private static void Emit(Assembler a, ReadOnlySpan<Instruction> original, ulong resume, ulong image, ulong callback)
        {
            if (resume != image + Site + (uint)Reference.Length || original.Length != 3 ||
                original[1].IPRelativeMemoryAddress != image + TaskResult ||
                original[2].NearBranchTarget != image + UnitSearch)
                throw new InvalidOperationException("Engage Units call ABI differs.");

            foreach (Instruction instruction in original) a.AddInstruction(instruction);
            Label vanilla = a.CreateLabel();
            a.pushfq();
            a.test(eax, eax);
            a.jne(vanilla);

            // Native 122B40 stores the group ID in r12d and the selected live member in ebp.
            // Entry is 16-byte aligned here. The remaining pushes restore the alignment.
            a.push(rax);
            a.push(rcx);
            a.push(rdx);
            a.push(r8);
            a.push(r9);
            a.push(r10);
            a.push(r11);
            a.sub(rsp, 0x80);
            a.movdqu(__xmmword_ptr[rsp + 0x20], xmm0);
            a.movdqu(__xmmword_ptr[rsp + 0x30], xmm1);
            a.movdqu(__xmmword_ptr[rsp + 0x40], xmm2);
            a.movdqu(__xmmword_ptr[rsp + 0x50], xmm3);
            a.movdqu(__xmmword_ptr[rsp + 0x60], xmm4);
            a.movdqu(__xmmword_ptr[rsp + 0x70], xmm5);
            a.mov(ecx, r12d);
            a.mov(edx, ebp);
            a.mov(rax, callback);
            a.call(rax);
            a.movdqu(xmm0, __xmmword_ptr[rsp + 0x20]);
            a.movdqu(xmm1, __xmmword_ptr[rsp + 0x30]);
            a.movdqu(xmm2, __xmmword_ptr[rsp + 0x40]);
            a.movdqu(xmm3, __xmmword_ptr[rsp + 0x50]);
            a.movdqu(xmm4, __xmmword_ptr[rsp + 0x60]);
            a.movdqu(xmm5, __xmmword_ptr[rsp + 0x70]);
            a.add(rsp, 0x80);
            a.pop(r11);
            a.pop(r10);
            a.pop(r9);
            a.pop(r8);
            a.pop(rdx);
            a.pop(rcx);
            a.pop(rax);

            // Keep the genuine zero. Vanilla continues its member loop without taking the
            // group path whose failed native MoveHere marks the unit for deletion.
            a.Label(ref vanilla);
            a.popfq();
            a.AddUnrestrictedJmp(resume);
        }
    }
}
