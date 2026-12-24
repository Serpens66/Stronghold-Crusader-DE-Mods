using System;
using System.Collections.Generic;

namespace Pathfinding.UnitCommands
{
    // Alternate Win64 entries for placement and (unitManager, unitId, PathConnectionRecord*) climbing.
    // The test harness emits these into private memory. A live caller must validate the
    // audited native image, choose a record for this unit, and check its lifetime first.
    internal static class NativeLadderBridge
    {
        private const long FirstRecordAddress = 0x60AF684;
        private const long PlacementTail = 0x1950FD;
        private const long EnterRecordRead = 0x19895C;
        private const long TickRecordRead = 0x19AB4A;

        internal static byte[] BuildPlacement(long module)
        {
            var code = new List<byte>();
            // Copy 1950B0..1950EA apart from module-base setup and allocator arguments.
            Emit(code, "48895C2408574883EC304863C1");
            EmitImmediate(code, "48BF", module);    // mov rdi,module
            Emit(code, "4869D8900400004863843B2C8B7E06818C87B0718F0400008000");
            Jump(code, module + PlacementTail);
            return code.ToArray();
        }

        internal static byte[] BuildEnter(long module)
        {
            var code = new List<byte>();
            // External records remain readable after retirement for actors already climbing.
            Emit(code, "41833800750331C0C3");       // if (record->state == 0) return 0
            // 1988F0..19890D and the nonzero-ID branch's three nonvolatile saves.
            Emit(code, "48895C242057415641574883EC304C63F2488BF94969DE900400004803D9");
            Emit(code, "48896C245048897424584C89642460");
            Emit(code, "498BE8");                   // mov rbp,r8
            EmitImmediate(code, "49BC", module);    // mov r12,module
            EmitImmediate(code, "49BB", module + FirstRecordAddress);
            Emit(code, "492BEB");                   // sub rbp,r11
            Emit(code, "8B83F0080000");             // mov eax,[rbx+8F0h]
            Jump(code, module + EnterRecordRead);
            return code.ToArray();
        }

        internal static byte[] BuildTick(long module)
        {
            var code = new List<byte>();
            // 19AB10..19AB3A; replace the RIP-relative module-base calculation.
            Emit(code, "48895C240848896C24104889742418574883EC304863F2");
            EmitImmediate(code, "49BA", module);    // mov r10,module
            Emit(code, "4869DE90040000488BE94803D9");
            EmitImmediate(code, "49BB", module + FirstRecordAddress);
            Emit(code, "4D2BC3");                   // sub r8,r11
            Jump(code, module + TickRecordRead);
            return code.ToArray();
        }

        private static void Jump(List<byte> code, long target)
        {
            EmitImmediate(code, "49BB", target);
            Emit(code, "41FFE3");                   // jmp r11
        }

        private static void EmitImmediate(List<byte> code, string opcode, long value)
        {
            Emit(code, opcode);
            code.AddRange(BitConverter.GetBytes(value));
        }

        private static void Emit(List<byte> code, string bytes)
        {
            for (int offset = 0; offset < bytes.Length; offset += 2)
                code.Add(Convert.ToByte(bytes.Substring(offset, 2), 16));
        }
    }
}
