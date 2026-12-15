using Iced.Intel;
using RedBird.X64.Extensions;
using System;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding
{
    internal static class NativeInstructionReplayEmitter
    {
        internal static void EmitConditionalWorkerBreak(
            Assembler assembler,
            ReadOnlySpan<Instruction> overwrittenInstructions,
            ulong enabledFlagAddress,
            ulong target)
        {
            if (overwrittenInstructions.Length < 2 ||
                overwrittenInstructions[0].FlowControl != FlowControl.ConditionalBranch)
                throw new InvalidOperationException("Worker-break hook did not capture the Vanilla branch.");

            Instruction[] vanillaReplay = overwrittenInstructions.CloneInstructionsWithoutIP();
            Label vanilla = assembler.CreateLabel("workerBreakVanilla");
            assembler.pushfq();
            assembler.push(rax);
            assembler.mov(rax, enabledFlagAddress);
            assembler.cmp(__dword_ptr[rax], 0);
            assembler.je(vanilla);
            assembler.pop(rax);
            assembler.popfq();
            assembler.jmp(target);
            assembler.Label(ref vanilla);
            assembler.pop(rax);
            assembler.popfq();
            foreach (Instruction instruction in vanillaReplay)
                assembler.AddInstruction(instruction);
        }

        internal static void EmitClassifier(
            Assembler assembler,
            ReadOnlySpan<Instruction> overwrittenInstructions,
            ulong enabledFlagAddress,
            int prefixInstructionCount,
            int sourceIndex,
            int replacementIndex)
        {
            if (overwrittenInstructions.Length < prefixInstructionCount)
                throw new InvalidOperationException("Unexpected classifier hook boundary.");

            Instruction[] mappedReplay = overwrittenInstructions.CloneInstructionsWithoutIP();
            Label vanilla = assembler.CreateLabel("classifierVanilla");
            Label mapped = assembler.CreateLabel("classifierMapped");
            Label done = assembler.CreateLabel("classifierDone");
            assembler.pushfq();
            assembler.push(rax);
            assembler.mov(rax, enabledFlagAddress);
            assembler.cmp(__dword_ptr[rax], 0);
            assembler.je(vanilla);
            assembler.pop(rax);
            assembler.popfq();

            for (int index = 0; index < prefixInstructionCount; index++)
                assembler.AddInstruction(mappedReplay[index]);
            assembler.cmp(eax, sourceIndex);
            assembler.jne(mapped);
            assembler.mov(eax, replacementIndex);

            assembler.Label(ref mapped);
            for (int index = prefixInstructionCount; index < mappedReplay.Length; index++)
                assembler.AddInstruction(mappedReplay[index]);
            assembler.jmp(done);

            assembler.Label(ref vanilla);
            assembler.pop(rax);
            assembler.popfq();
            foreach (Instruction instruction in overwrittenInstructions)
                assembler.AddInstruction(instruction);

            assembler.Label(ref done);
            assembler.nop();
        }
    }
}
