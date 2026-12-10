using System;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared.NativeSites;
using BepInEx.Logging;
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
    internal static unsafe class RuinTerrainSidePatch
    {
        private const string Feature = "Ruin terrain side";
        private const int Rva = 0x65D3C;
        private const int Height = 0xD7E5A0, DefaultHeight = 0xDCCAC0, ShowHi = 0xEB7A20, Pillar = 0x4EC680;
        private const int NormalHeight = 8, GroundPillarGraphic = 0x90000;
        private static readonly byte[] Entry =
        {
            0x81, 0xCA, 0x00, 0x00, 0x95, 0x00, // or edx, 0x950000
            0x03, 0xD0,                         // add edx, eax
            0x89, 0x94, 0xBB, 0x00, 0x09, 0x14, 0x00 // mov [rbx+rdi*4+0x140900], edx
        };

        private static HookTransaction retainedTransaction;
        private static IntPtr enabledFlag;

        internal static void Install(CrusaderLibraryLoadContext context, bool referenceHashMatches, ManualLogSource log)
        {
            if (retainedTransaction != null) return;
            if (!referenceHashMatches || !context.Memory.Slice(Rva, Entry.Length).SequenceEqual(Entry))
                throw new InvalidOperationException("The audited ruin graphics store is unavailable on this image.");

            ulong address = unchecked((ulong)context.ModuleHandle.ToInt64()) + Rva;
            NativePatchGuard.RequireUnpatched(address, Entry.Length, Feature, Feature);
            var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature, Rva, Entry.Length,
                NativeSiteMode.Exclusive);
            if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);

            HookTransaction candidate = null;
            IntPtr flag = IntPtr.Zero;
            try
            {
                flag = Marshal.AllocHGlobal(sizeof(int));
                Marshal.WriteInt32(flag, 0);
                candidate = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region);
                var handle = new HookHandle<X64InlineHook>();
                ulong flagAddress = unchecked((ulong)flag.ToInt64());
                candidate.AddInline(handle, HookTarget.FromAddress(address),
                    (assembler, original, _) => Emit(assembler, original, flagAddress),
                    hookSize: Entry.Length, name: Feature);
                var result = candidate.Commit();
                var hook = handle.Hook;
                if (!result.IsCompleteSuccess || !handle.Success || hook == null || hook.IsInstalled ||
                    hook.DisplacedByteCount != Entry.Length || hook.TargetAddress != address)
                    throw new InvalidOperationException("The prepared hook does not match the audited ruin graphics span.");

                NativePatchGuard.RequireUnpatched(hook, Feature);
                retainedTransaction = candidate;
                hook.Enable();
                var patch = new ReadOnlySpan<byte>((void*)address, Entry.Length);
                if (!hook.IsInstalled || patch[0] != 0xFF || patch[1] != 0x25 ||
                    *(int*)(address + 2) != 0 || *(long*)(address + 6) != hook.StubAddress.ToInt64())
                    throw new InvalidOperationException("The ruin graphics hook was not published at the audited span.");

                NativePatchGuard.Watch(hook, Feature);
                enabledFlag = flag;
                DebugLogHelper.LogInfo(log, "Ruin terrain side ready: method=reference-rva rva=0x65D3C.");
            }
            finally
            {
                if (retainedTransaction == null)
                {
                    candidate?.Dispose();
                    if (flag != IntPtr.Zero) Marshal.FreeHGlobal(flag);
                    NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
            }
        }

        internal static void SetEnabled(bool enabled)
        {
            if (enabledFlag != IntPtr.Zero) Volatile.Write(ref *(int*)enabledFlag, enabled ? 1 : 0);
        }

        private static void Emit(Assembler a, ReadOnlySpan<Instruction> original, ulong flag)
        {
            // RBX is TileManager and RDI is the validated packed tile index.
            // Ruins skip the ordinary ground pass, which supplies the standard side sprite.
            a.AddInstructions(original);
            var done = a.CreateLabel();
            a.pushfq();
            a.push(rax);
            a.mov(rax, flag);
            a.cmp(__dword_ptr[rax], 0);
            a.je(done);
            a.cmp(__byte_ptr[rbx + rdi + Height], NormalHeight);
            a.jne(done);
            a.cmp(__byte_ptr[rbx + rdi + DefaultHeight], NormalHeight);
            a.jne(done);
            a.cmp(__byte_ptr[rbx + rdi + ShowHi], NormalHeight);
            a.jne(done);
            a.cmp(__dword_ptr[rbx + rdi * 4 + Pillar], 0);
            a.jne(done);
            a.mov(__dword_ptr[rbx + rdi * 4 + Pillar], GroundPillarGraphic);
            a.Label(ref done);
            a.pop(rax);
            a.popfq();
        }
    }
}
