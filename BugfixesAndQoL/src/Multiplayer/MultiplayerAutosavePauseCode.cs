using System;
using Iced.Intel;
using RedBird.X64.Extensions;
using SHCDESE.Interop.Enums;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL.Multiplayer
{
    internal static class MultiplayerAutosavePauseCode
    {
        private const int LastAutosaveTime = 0x279F9C;
        private const int FirstPendingSlot = 0x370BF0;
        private const int PendingSlots = 0xB0BF8;
        private const int SlotSize = 0x500;
        private const int SlotCount = 500;
        private const int OpcodeOffset = 8;
        private const int StateOffset = 9;
        private const int ExecutedState = 10;
        private const int SaveChore = (int)ChoreType.SaveGame;
        internal static readonly byte[] Original = {
            0x89, 0x83, 0xFC, 0x0D, 0, 0,
            0x48, 0x8D, 0x0D, 0xA6, 0x4B, 0x55, 0x08,
            0x89, 0x83, 0x9C, 0x9F, 0x27, 0
        };

        internal static void Emit(Assembler asm, ReadOnlySpan<Instruction> instructions, ulong state, ulong pause, ulong exit)
        {
            var scan = asm.CreateLabel();
            var next = asm.CreateLabel();
            var resume = asm.CreateLabel();
            var coalesce = asm.CreateLabel();
            var defer = asm.CreateLabel();

            // Vanilla has already verified the host and the wall-clock deadline.
            // EAX holds the timestamp, RBX the network state. R10/R11 and flags are dead.
            asm.mov(r10, state);
            asm.cmp(__dword_ptr[r10], 0);
            asm.je(resume);
            asm.mov(r10, pause);
            asm.cmp(__dword_ptr[r10], 0);
            asm.jne(defer);
            asm.mov(r11d, __dword_ptr[rbx + FirstPendingSlot]);
            asm.cmp(r11d, SlotCount);
            asm.jae(resume);
            asm.imul(r10d, r11d, SlotSize);
            asm.lea(r10, __qword_ptr[rbx + r10 + PendingSlots]);

            // A save queued before pausing may still be pending when the timer
            // becomes due again. Let the original queue finish it first.
            asm.Label(ref scan);
            asm.cmp(__byte_ptr[r10 + OpcodeOffset], SaveChore);
            asm.jne(next);
            asm.movzx(ecx, __byte_ptr[r10 + StateOffset]);
            asm.dec(ecx);
            asm.cmp(ecx, ExecutedState - 1);
            asm.jb(coalesce);
            asm.Label(ref next);
            asm.add(r10, SlotSize);
            asm.inc(r11d);
            asm.cmp(r11d, SlotCount);
            asm.jb(scan);
            asm.jmp(resume);

            // The pending save covers this deadline too. Start the next
            // interval here, without touching Vanilla's request timestamp.
            asm.Label(ref coalesce);
            asm.mov(__dword_ptr[rbx + LastAutosaveTime], eax);
            asm.Label(ref defer);
            asm.mov(r10, exit);
            asm.jmp(r10);
            asm.Label(ref resume);
            asm.AddInstructions(instructions);
        }
    }
}
