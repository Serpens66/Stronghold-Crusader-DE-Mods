using System;
using System.IO;
using System.Runtime.InteropServices;
using APIShared.NativeSites;
using BepInEx;
using BepInEx.Logging;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL.EditorRegions
{
    internal sealed class EditorMoatTaskRemoval
    {
        private const string Feature = "Editor moat task removal";
        private const int RemoveByTileRva = 0x61ED0, RemoveBySlotRva = 0x61E70;
        private const int TaskLookup = 0x1EA23F0, TaskRecords = 0x1F3EE30, TaskOwner = 0xC;
        private static readonly byte[] Entry = { 0x49, 0x63, 0xC0, 0x4C, 0x8D, 0x04, 0x40,
            0x48, 0x8D, 0x05, 0x4E, 0xE0, 0xFC, 0x03, 0x42, 0x8B, 0x04, 0x80 };
        private static readonly byte[] Tail = { 0x03, 0xD0, 0xE9, 0x87, 0xFF, 0xFF, 0xFF };
        private readonly HookHandle<X64InlineHook> hook = new HookHandle<X64InlineHook>();
        private HookTransaction transaction;
        private IntPtr enabled;
        private bool ready;

        internal void Install(CrusaderLibraryLoadContext context, ManualLogSource log)
        {
            bool claimed = false, enableAttempted = false;
            try
            {
                var dll = Path.Combine(Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                    "Plugins", "x86_64", "CrusaderDE.dll");
                if (Shared.DebugLogHelper.GetFileSha256(dll) != MoatTerrain.NativeDefinition.Hash ||
                    !context.Memory.Slice(RemoveByTileRva, Entry.Length).SequenceEqual(Entry) ||
                    !context.Memory.Slice(RemoveByTileRva + Entry.Length, Tail.Length).SequenceEqual(Tail))
                    throw new InvalidOperationException("Unaudited native removal wrapper.");

                var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature, new[] {
                    new NativeSiteSpan(RemoveByTileRva, Entry.Length, NativeSiteMode.Exclusive),
                    new NativeSiteSpan(RemoveBySlotRva, 1, NativeSiteMode.CallOnly)
                });
                if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);
                claimed = true;
                enabled = Marshal.AllocHGlobal(1);
                Marshal.WriteByte(enabled, 0);
                ulong image = unchecked((ulong)context.ModuleHandle.ToInt64());
                Shared.NativePatchGuard.RequireUnpatched(image + RemoveByTileRva, Entry.Length + Tail.Length,
                    "Vanilla removal wrapper", Feature);
                Shared.NativePatchGuard.RequireUnpatched(image + RemoveBySlotRva, 16, "Moat slot removal", Feature);
                using (var probe = new X64InlineHook(image + RemoveByTileRva, Entry.Length))
                    if (probe.DisplacedByteCount != Entry.Length)
                        throw new InvalidOperationException("Unexpected removal wrapper displacement.");
                transaction = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region, installOnCommit: false);
                transaction.AddInline(hook, HookTarget.FromAddress(image + RemoveByTileRva), (a, original, ret) =>
                {
                    a.AddInstructions(original);
                    Emit(a, unchecked((ulong)enabled.ToInt64()), image + RemoveBySlotRva);
                }, hookSize: Entry.Length, name: Feature);
                enableAttempted = true;
                var result = Shared.NativePatchGuard.Commit(transaction, Feature);
                enableAttempted = result.IsCompleteSuccess;
                if (!enableAttempted || !hook.Success || !hook.Hook.IsInstalled ||
                    hook.Hook.DisplacedByteCount != Entry.Length)
                    throw new InvalidOperationException("Removal wrapper hook could not be installed: " + result);
                ready = true;
            }
            catch (Exception error)
            {
                if (!enableAttempted)
                {
                    transaction?.Dispose();
                    if (enabled != IntPtr.Zero) Marshal.FreeHGlobal(enabled);
                    if (claimed) NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
                Shared.DebugLogHelper.LogError(log, "EDITOR_MOAT_TASK_REMOVAL_UNAVAILABLE: " + error);
            }
        }

        internal void SetEnabled(bool active)
        {
            if (ready) Marshal.WriteByte(enabled, active ? (byte)1 : (byte)0);
        }

        // The relocated entry leaves the row offset in EAX and ordinary X in EDX.
        // The unmodified tail adds them and passes a packed tile ID to RemoveBySlot.
        private static void Emit(Assembler a, ulong gate, ulong removeBySlot)
        {
            Label vanilla = a.CreateLabel(), clearLookup = a.CreateLabel(), done = a.CreateLabel();
            a.push(r9);
            a.mov(r9, gate);
            a.cmp(__byte_ptr[r9], 0);
            a.je(vanilla);
            a.push(r10);
            a.lea(r9d, __dword_ptr[rax + rdx]);
            a.cmp(r9d, GameTileManagerView.NativePackedTileCapacity);
            a.jae(done);
            a.movzx(r10d, __word_ptr[rcx + r9 * 2 + TaskLookup]);
            a.test(r10d, r10d);
            a.jz(done);
            a.cmp(r10d, GameTileManagerView.MoatWorkTaskSlotCapacity);
            a.jae(clearLookup);
            a.mov(eax, r10d);
            a.shl(rax, 4);
            a.cmp(__dword_ptr[rcx + rax + TaskRecords], r9d);
            a.jne(clearLookup);
            a.movzx(eax, __byte_ptr[rcx + rax + TaskRecords + TaskOwner]);
            a.test(eax, eax);
            a.jz(clearLookup);
            a.cmp(eax, GamePlayerManagerAPI.MAX_PLAYERS);
            a.ja(done);
            a.mov(edx, r10d);
            a.pop(r10);
            a.pop(r9);
            a.mov(rax, removeBySlot);
            a.jmp(rax);
            a.Label(ref clearLookup);
            a.mov(__word_ptr[rcx + r9 * 2 + TaskLookup], 0);
            a.Label(ref done);
            a.pop(r10);
            a.pop(r9);
            a.ret();
            a.Label(ref vanilla);
            a.pop(r9);
        }
    }
}
