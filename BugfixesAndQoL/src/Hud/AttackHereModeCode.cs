using Iced.Intel;
using System;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL
{
    internal static class AttackHereModeCode
    {
        internal const int Arm = 0x90729;
        internal const int Stop = 0x905BA;
        internal const int Building = 0x8FA31;
        internal const int Wall = 0x8FC08;
        internal const int CurrentMode = 0x67E8410;
        internal const int SavedMode = 0x67E8414;
        internal const int CursorImage = 0x60AD548;
        internal const int CursorResource = 0x60AD54C;
        internal const int AttackMode = 5;
        internal const int OrdinaryMode = 1;
        private const int ArmExit = 0x9075B;
        private const int CursorImageDefault = 0;
        private const int CursorResourceDefault = 0x6B;

        internal static (int Rva, byte[] Bytes, int InstructionCount)[] Sites { get; } =
            new (int, byte[], int)[]
        {
            (Arm, new byte[] { 0xC7, 0x05, 0xE1, 0x7C, 0x75, 0x06, 5, 0, 0, 0,
                              0xC7, 0x05, 0xD3, 0x7C, 0x75, 0x06, 5, 0, 0, 0 }, 2),
            (Stop, new byte[] { 0xE8, 0x91, 0x95, 0x10, 0, 0x33, 0xC0, 0x48, 0x8B,
                               0x5C, 0x24, 0x30, 0x48, 0x8B, 0x74, 0x24, 0x38 }, 4),
            (Building, new byte[] { 0x85, 0xDB, 0x74, 0x0C, 0x66, 0x42, 0x83, 0xBC,
                                   0x27, 0x2E, 1, 0, 0, 0x44, 0x74, 0x9D }, 4),
            (Wall, new byte[] { 0x8B, 0x15, 0x12, 0x6B, 0xC3, 0x07, 0x48, 0x8D, 0x0D,
                               0x0B, 0x6B, 0xC3, 0x07, 0xE8, 0x76, 0xC8, 0x08, 0 }, 3)
        };

        internal static void Emit(Assembler assembler, ReadOnlySpan<Instruction> original,
            ulong continuation, ulong image, ulong enabled, int rva, int length, int instructionCount)
        {
            if (continuation != image + (uint)(rva + length) || original.Length != instructionCount)
                throw new InvalidOperationException($"Unexpected Attack Here hook boundary at RVA 0x{rva:X}.");

            // The Stop branch has already passed Vanilla's command guards. Replay its call with the
            // original stack and arguments before inspecting the cursor mode.
            if (rva == Stop) assembler.AddInstruction(original[0]);

            var replay = assembler.CreateLabel();
            assembler.pushfq();
            assembler.push(rax);
            assembler.mov(rax, enabled);
            assembler.cmp(__dword_ptr[rax], 0);
            assembler.je(replay);
            assembler.mov(rax, image + CurrentMode);
            assembler.cmp(__dword_ptr[rax], AttackMode);
            assembler.jne(replay);

            // Same local mode and cursor stores as Vanilla's accepted ground attack.
            assembler.mov(__dword_ptr[rax + (SavedMode - CurrentMode)], OrdinaryMode);
            assembler.mov(__dword_ptr[rax], OrdinaryMode);
            assembler.mov(rax, image + CursorImage);
            assembler.mov(__dword_ptr[rax], CursorImageDefault);
            assembler.mov(__dword_ptr[rax + (CursorResource - CursorImage)], CursorResourceDefault);

            if (rva == Arm)
            {
                assembler.pop(rax);
                assembler.popfq();
                assembler.jmp(image + ArmExit);
            }

            assembler.Label(ref replay);
            assembler.pop(rax);
            assembler.popfq();
            for (int index = rva == Stop ? 1 : 0; index < original.Length; index++)
                assembler.AddInstruction(original[index]);
        }
    }
}
