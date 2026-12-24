using Iced.Intel;
using Pathfinding.UnitCommands;
using RedBird.X64.Assembly;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using static Iced.Intel.AssemblerRegisters;

// GRP-01 fighting members: a forced member dispatch (118E00) must order an admitted member in melee
// (AI state 0x6A) exactly like Vanilla's ordinary group move 11B520. The test executes the installed
// DLL's own predicate and write instructions (re-encoded with local branch labels) against synthetic
// unit rows, so a deviating managed copy of either native contract fails here.
internal static unsafe class CombatMemberAdmissionTests
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Predicates(IntPtr units, long id);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void MeleeWrites(IntPtr units, long id, long state);
    private static readonly List<object> roots = new();
    private const int Stride = 0x490, Tribe = 77, Id = 5;
    private const uint Global = 905;

    internal static void Validate()
    {
        using var native = File.OpenRead(@"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll");
        using var pe = new PEReader(native);
        byte[] Read(int rva, int length) => pe.GetSectionData(rva).GetContent(0, length).ToArray();
        int assertions = 0;
        void Check(bool result, string name) { assertions++; if (!result) throw new Exception("Combat member admission: " + name); }

        Check(Read(ManualRegionAdmissionBatch.CommonMovePredicatesRva, ManualRegionAdmissionBatch.CommonMovePredicateBytes.Length)
            .SequenceEqual(ManualRegionAdmissionBatch.CommonMovePredicateBytes), "118E00 predicate bytes match the installed DLL");
        Check(Read(ManualRegionAdmissionBatch.MeleeMemberWritesRva, ManualRegionAdmissionBatch.MeleeMemberWriteBytes.Length)
            .SequenceEqual(ManualRegionAdmissionBatch.MeleeMemberWriteBytes), "11B520 melee write bytes match the installed DLL");

        // Between 119F90's return (0x118EDD) and the order gate (0x118F50) every exit to the skip target
        // 0x118FBE is one of the mirrored predicates: no other member filter precedes the first order write.
        const int loopBody = 0x118EDD, skip = 0x118FBE;
        var decoder = Decoder.Create(64, new ByteArrayCodeReader(Read(loopBody, ManualGroupAdmissionGate.Rva - loopBody)));
        decoder.IP = (ulong)loopBody;
        var predicates = new List<Instruction>();
        int exits = 0;
        while (decoder.IP < (ulong)ManualGroupAdmissionGate.Rva)
        {
            Instruction instruction = decoder.Decode();
            Check(!instruction.IsInvalid, "118E00 loop body decodes");
            if (instruction.FlowControl == FlowControl.ConditionalBranch) { Check(instruction.NearBranchTarget == skip, "only skip exits"); exits++; }
            else Check(instruction.FlowControl == FlowControl.Next, "no call or jump before the gate");
            if (instruction.IP >= (ulong)ManualRegionAdmissionBatch.CommonMovePredicatesRva) predicates.Add(instruction);
        }
        Check(decoder.IP == (ulong)ManualGroupAdmissionGate.Rva && exits == 7, "seven predicates end at the gate");

        // The installed predicates as a callable (units, id) -> 1 admitted / 0 skipped.
        var predicateFunction = ExecutableFunction.Create(a =>
        {
            var reject = a.CreateLabel();
            a.push(r13); a.mov(r13, rcx); a.imul(rcx, rdx, Stride);
            foreach (Instruction instruction in predicates)
            {
                if (instruction.Mnemonic == Mnemonic.Jne) a.jne(reject);
                else if (instruction.Mnemonic == Mnemonic.Je) a.je(reject);
                else a.AddInstruction(instruction);
            }
            a.mov(eax, 1); a.pop(r13); a.ret();
            a.Label(ref reject); a.xor(eax, eax); a.pop(r13); a.ret();
        });
        roots.Add(predicateFunction);
        Predicates admitted = predicateFunction.GetDelegate<Predicates>();

        // The installed 11B520 melee writes (si = AI state, r8 = id, r10 = units); its jne leads to xor ecx,ecx.
        var writeDecoder = Decoder.Create(64, new ByteArrayCodeReader(ManualRegionAdmissionBatch.MeleeMemberWriteBytes));
        writeDecoder.IP = (ulong)ManualRegionAdmissionBatch.MeleeMemberWritesRva;
        var writes = new List<Instruction>();
        while (writeDecoder.IP < (ulong)(ManualRegionAdmissionBatch.MeleeMemberWritesRva + ManualRegionAdmissionBatch.MeleeMemberWriteBytes.Length))
            writes.Add(writeDecoder.Decode());
        var writeFunction = ExecutableFunction.Create(a =>
        {
            var common = a.CreateLabel();
            a.push(rbx); a.push(rsi); a.mov(r10, rcx); a.mov(esi, r8d); a.mov(r8, rdx);
            foreach (Instruction instruction in writes)
            {
                if (instruction.Mnemonic == Mnemonic.Xor) a.Label(ref common);
                if (instruction.Mnemonic == Mnemonic.Jne) a.jne(common);
                else a.AddInstruction(instruction);
            }
            a.pop(rsi); a.pop(rbx); a.ret();
        });
        roots.Add(writeFunction);
        MeleeWrites vanillaWrites = writeFunction.GetDelegate<MeleeWrites>();

        // Raw unit-manager offsets reach +0xAA0 past the row start (records begin at +0x658).
        int bytes = (Id + 1) * Stride + 0xB00;
        byte* units = (byte*)NativeMemory.AllocZeroed((nuint)bytes);
        byte* expected = (byte*)NativeMemory.AllocZeroed((nuint)bytes);
        var batch = new ManualRegionAdmissionBatch();
        long generation = 0;
        byte* row = units + Id * Stride;
        void Fresh(short state, ushort speed)
        {
            new Span<byte>(units, bytes).Fill(0xA5);
            *(uint*)(row + 0x6F0) = Global; *(ushort*)(row + 0x930) = Tribe;
            *(short*)(row + 0x918) = state; *(short*)(row + 0x6E4) = 2;
            *(short*)(row + 0x8F8) = 0; *(short*)(row + 0x8F6) = 0; row[0xA6B] = 0;
            *(short*)(row + 0xA9E) = 1; *(short*)(row + 0x6EC) = 0;
            *(ushort*)(row + 0x9A4) = speed; *(short*)(row + 0x92A) = 0;
        }
        int Prepare(ManualRegionAdmission decision, MemberExclusion reason)
        {
            batch.Reset(++generation); batch.Tribe = Tribe;
            batch.AddDecided(Id, Global, decision, reason, false);
            return batch.PrepareCombatMembersForCommonMove((IntPtr)units);
        }
        bool Unchanged() => new ReadOnlySpan<byte>(units, bytes).SequenceEqual(new ReadOnlySpan<byte>(expected, bytes));
        void Snapshot() => Buffer.MemoryCopy(units, expected, bytes, bytes);

        // Admitted melee members, every speed incl. 16-bit wrap: Vanilla's own writes, then 118E00 admits them.
        foreach (ushort speed in new ushort[] { 0, 1, 2, 3, 5, 8, 0x3FFF, 0x4000, 0x7FFF, 0x8000, 0xFFFF })
        {
            Fresh(ManualRegionAdmissionBatch.MeleeAiState, speed);
            Check(admitted((IntPtr)units, Id) == 0, "118E00 alone skips a melee member (the regression)");
            Snapshot();
            vanillaWrites((IntPtr)expected, Id, ManualRegionAdmissionBatch.MeleeAiState);
            Check(Prepare(ManualRegionAdmission.Reachable, MemberExclusion.None) == 1, "admitted melee member prepared");
            Check(Unchanged(), "prepared bytes equal 11B520's melee writes at speed " + speed);
            Check(admitted((IntPtr)units, Id) == 1, "118E00 orders the prepared member");
        }

        // Every other case keeps the row byte for byte (and 118E00's own answer).
        var untouched = new List<(string Name, Action Setup, ManualRegionAdmission Decision, MemberExclusion Reason)>
        {
            ("not in melee", () => *(short*)(row + 0x918) = ManualRegionAdmissionBatch.MilitaryWalkAiState, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("idle", () => *(short*)(row + 0x918) = 0, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("excluded by the member rule", () => { }, ManualRegionAdmission.Excluded, MemberExclusion.Unreachable),
            ("excluded by surface", () => { }, ManualRegionAdmission.Excluded, MemberExclusion.TargetSurface),
            ("native skip", () => { }, ManualRegionAdmission.Excluded, MemberExclusion.NotGroupCommandable),
            ("recycled id", () => *(uint*)(row + 0x6F0) = Global + 1, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("other tribe", () => *(ushort*)(row + 0x930) = Tribe + 1, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("not alive", () => *(short*)(row + 0x6E4) = 3, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("death marker", () => *(short*)(row + 0x8F8) = 1, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("+0x8F6", () => *(short*)(row + 0x8F6) = 1, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("+0xA6B", () => row[0xA6B] = 1, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("+0xA9E", () => *(short*)(row + 0xA9E) = 0, ManualRegionAdmission.Reachable, MemberExclusion.None),
            ("+0x6EC", () => *(short*)(row + 0x6EC) = 1, ManualRegionAdmission.Reachable, MemberExclusion.None),
        };
        foreach (var item in untouched)
        {
            Fresh(ManualRegionAdmissionBatch.MeleeAiState, 2);
            item.Setup();
            int before = admitted((IntPtr)units, Id);
            Snapshot();
            Check(Prepare(item.Decision, item.Reason) == 0, item.Name + ": nothing prepared");
            Check(Unchanged(), item.Name + ": row unchanged");
            Check(admitted((IntPtr)units, Id) == before, item.Name + ": 118E00's answer unchanged");
        }
        // A native predicate failure keeps 118E00's skip; the member rule's own failures were covered above.
        Fresh(ManualRegionAdmissionBatch.MeleeAiState, 2); *(short*)(row + 0x8F6) = 1; Prepare(ManualRegionAdmission.Reachable, MemberExclusion.None);
        Check(admitted((IntPtr)units, Id) == 0, "a member 118E00 skips for another reason stays skipped");
        Check(batch.PrepareCombatMembersForCommonMove(IntPtr.Zero) == 0, "no unit manager, no write");

        Console.WriteLine($"PASS: {assertions} combat member admission assertions; installed 118E00 predicates and 11B520 melee writes executed.");
        // Executable test functions stay allocated until process exit.
    }
}
