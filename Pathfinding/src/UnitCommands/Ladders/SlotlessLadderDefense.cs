using System;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.X64.Assembly;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Context;
using SHCDESE.Interop;
using Shared;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.UnitCommands
{
    // Ladder defence for slotless ladders (FBCB9319, PORTAL_TABLE.md "Spearman ladder search"). Spearman
    // handler 0x143400 state 0 calls the search 0x18E760 (only on a wall tile, flag 0x100). It walks its
    // player's unit list and, for every Ladderman (type 0x1D) in installed state 3, calls
    // 0xE2C60(pathManager, spearman component, ladderman +0x8EA portal id) at 0x18E86B. A slotless ladder has
    // portal id 0, so the stock answer is always 0 and the spearman never walks to the ladder, which the push
    // 0x18CD10 needs (adjacent hostile Ladderman in state 3, no portal read). This hook answers that one call
    // for portal id 0 with the record Vanilla would have allocated (SlotlessLadderRuntime.IsDefendable);
    // a nonzero portal id, any other ladderman and a disabled hook keep the stock call unchanged.
    internal sealed unsafe partial class NativeLadderHooks
    {
        // [0x18E859, 0x18E86B): MOVSX R8D,[RBX+RSI+8EA] (9), MOV EDX,ECX (2), LEA RCX,[path manager] (7).
        // No direct edge of the executable section targets the interior (byte-wise rel8/rel32 scan,
        // 12.12.2026); the enclosing loop head is 0x18E830, the call stays at 0x18E86B.
        private const int DefenseRva = 0x18E859, DefenseCall = 0x18E86B, DefenseAccepted = 0x18E870;
        // A constant: the static Sites table of the other partial file may initialize before DefenseSpan.
        private const int DefenseSpanLength = 18;
        private const int PathManagerRva = 0x60AD660, LaddermanPortalIdOffset = 0x8EA;
        private static readonly byte[] DefenseSpan =
            { 0x44, 0x0F, 0xBF, 0x84, 0x33, 0xEA, 0x08, 0x00, 0x00, 0x8B, 0xD1,
              0x48, 0x8D, 0x0D, 0xF5, 0xED, 0xF1, 0x05 };

        private ContextHookDelegate defenseCallback;
        private X64InlineHook defenseHook;

        // Live registers at 0x18E859 (full loop disassembly): RSI unit manager, RBX = ladderman id * 0x490,
        // R14 = ladderman id (MOVSX R14,[RDI] at 0x18E830), ECX = spearman component (0x18E7C3 / 0x18E91A).
        private void AnswerDefense(int laddermanId, int component, out bool defendable)
        {
            defendable = false;
            if (!ready) return;
            try { defendable = runtime.IsDefendable(laddermanId, component); }
            catch (Exception ex) { LogRuntimeFault("defence", ex); }
        }

        private static void ValidateDefenseLayout()
        {
            // TryReadPortalRecord reads these typed fields for 0xD7D50's native +0x6F0/+0x918/+0x8F8/+0x90C.
            if (Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_GlobalId)).ToInt32() != 0x94 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_AIState)).ToInt32() != 0x2BC ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_IsKilledByProjectile)).ToInt32() != 0x29C ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_MovementDirection)).ToInt32() != 0x2B0)
                throw new InvalidOperationException("The Ladderman fields differ from the audited portal handler layout.");
        }

        internal static X64InlineHook PrepareDefense(ulong module, Func<X64InlineHook, InlineHookGenerator> bodyFactory)
        {
            ulong target = module + DefenseRva;
            var hook = new X64InlineHook(target, DefenseSpan.Length, NullLogger.Instance, Feature + " defence");
            try
            {
                if (hook.TargetAddress != target || hook.DisplacedByteCount != DefenseSpan.Length || hook.IsInstalled)
                    throw new InvalidOperationException("The ladder defence overwrite span differs from the audited 18 bytes.");
                InlineHookGenerator body = bodyFactory(hook);
                hook.Generate((a, original, next) =>
                {
                    var stock = a.CreateLabel();
                    // The first two displaced instructions; the RIP-relative LEA is re-emitted on the stock path.
                    a.movsx(r8d, __word_ptr[rbx + rsi + LaddermanPortalIdOffset]);
                    a.mov(edx, ecx);
                    a.test(r8d, r8d);
                    a.jne(stock);
                    // Portal id 0: the context body restores every register except the answer in RAX.
                    body(a, original, next);
                    a.test(eax, eax);
                    a.je(stock);
                    // Accepted: continue at the stock TEST EAX,EAX after the call with EAX = 1.
                    a.jmp(module + DefenseAccepted);
                    a.Label(ref stock);
                    a.mov(rcx, module + PathManagerRva);
                    a.jmp(module + DefenseCall);
                });
                if (hook.State != HookState.Prepared || hook.StubAddress == IntPtr.Zero)
                    throw new InvalidOperationException("The ladder defence stub was not prepared.");
                return hook;
            }
            catch
            {
                hook.Dispose();
                throw;
            }
        }

        private void PrepareDefenseHook()
        {
            ValidateDefenseLayout();
            defenseCallback = cpu =>
            {
                AnswerDefense(unchecked((int)cpu.Pointer->R14), unchecked((int)cpu.Pointer->RCX), out bool defendable);
                cpu.Pointer->RAX = defendable ? 1UL : 0UL;
            };
            var options = new ContextHookOptions
            {
                HookSize = DefenseSpan.Length,
                Registers = X64SmartCPUContextRegs.All,
                Placement = OverwrittenInstructionPlacement.Suppress
            };
            defenseHook = PrepareDefense(module, hook => ContextStub.CreateGenerator(hook,
                ContextStub.Guard(defenseCallback, options, module + DefenseRva, NullLogger.Instance, Feature + " defence"), options));
        }

        private void PublishDefenseHook()
        {
            NativePatchGuard.RequireUnpatched(defenseHook, Feature);
            defenseHook.Enable();
            var patch = new byte[DefenseSpan.Length];
            Marshal.Copy(new IntPtr(unchecked((long)defenseHook.TargetAddress)), patch, 0, patch.Length);
            if (!defenseHook.IsInstalled || patch[0] != 0xFF || patch[1] != 0x25 || BitConverter.ToInt32(patch, 2) != 0 ||
                BitConverter.ToInt64(patch, 6) != defenseHook.StubAddress.ToInt64())
                throw new InvalidOperationException("The published ladder defence jump differs from the audited Inline/14 contract.");
            NativePatchGuard.Watch(defenseHook, Feature);
        }
    }
}
