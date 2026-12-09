using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ExtraFeatures;
using Iced.Intel;
using RedBird.X64.Hooks;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using static Iced.Intel.AssemblerRegisters;

internal static unsafe class MoatLandRotationTests
{
    private const int RotationTestRow = 368;
    private const int RotatedNeighbourIndex = 0x204E66C;
    private static readonly int[] RotationTestDeltas = { -9, -8, -4, -2, 1, 3, 5, 7 };
    private static byte* RotationHeight => (byte*)manager + MoatLandRotationNative.Height;
    private static byte* RotationDirty => (byte*)manager + MoatLandRotationNative.Changed;
    private const uint Land = (uint)TilePropertyFlag.IsLand, Moat = (uint)TilePropertyFlag.IsMoat;

    private const int Tile = 117;
    private const int ManagerSize = 0x2050000;
    private const int StructureGrid = 0xB0BCA0;
    private static readonly AssemblerRegisterXMM[] Xmm = {
        xmm0, xmm1, xmm2, xmm3, xmm4, xmm5, xmm6, xmm7, xmm8, xmm9, xmm10, xmm11, xmm12, xmm13, xmm14, xmm15 };

    private static IntPtr manager, state, output, code;
    private static ulong M => unchecked((ulong)manager.ToInt64());
    private static ulong S => unchecked((ulong)state.ToInt64());
    private static ulong O => unchecked((ulong)output.ToInt64());
    private static ulong C => unchecked((ulong)code.ToInt64());
    private static uint* Logic => (uint*)((byte*)manager + MoatLandRotationNative.Logic);
    private static byte* Soil => (byte*)manager + MoatLandRotationNative.Soil;
    private static Action<bool, string> Check;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RunCode();
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);

    internal static void Run(byte[] image, Action<bool, string> check)
    {
        MoatLandRotationNative.Validate(image);
        Check = check;
        try
        {
            manager = Marshal.AllocHGlobal(ManagerSize);
            state = Marshal.AllocHGlobal(sizeof(int));
            output = Marshal.AllocHGlobal(1024);
            code = VirtualAlloc(IntPtr.Zero, (UIntPtr)16384, 0x3000, 0x40);
            if (code == IntPtr.Zero) throw new InvalidOperationException("Moat fixture executable allocation failed.");
            new Span<byte>((void*)manager, ManagerSize).Clear();
            RunMoatLandRotationRegression();
        }
        finally
        {
            if (code != IntPtr.Zero) VirtualFree(code, UIntPtr.Zero, 0x8000);
            foreach (IntPtr allocation in new[] { manager, state, output })
                if (allocation != IntPtr.Zero) Marshal.FreeHGlobal(allocation);
        }
    }

    private static void RunMoatLandRotationRegression()
    {
        *(int*)state = 0;
        ulong entry = C + 0x1000, continuation = entry + MoatLandRotationNative.Length;
        Marshal.Copy(MoatLandRotationNative.Entry, 0, new IntPtr(unchecked((long)entry)), MoatLandRotationNative.Length);
        var finish = new Assembler(64);
        finish.mov(r8, O);
        Snapshot(finish, 128);
        SnapshotSimd(finish, 512);
        Return(finish);
        Write(finish, continuation);

        var baseline = PrepareRotationInput();
        const uint protectedFlags = Moat | (uint)TilePropertyFlag.HasIron;
        PrepareRotationTile(72, 0x40, 1, protectedFlags | Land);
        uint[] originalNeighbours = RotationTestDeltas.Select(delta => Logic[Tile + delta]).ToArray();
        var unchanged = baseline();
        using (var hook = new X64InlineHook(entry, MoatLandRotationNative.Length, name: "MoatLandRotationFixture"))
        {
            Check(hook.DisplacedByteCount == MoatLandRotationNative.Length, "rotation RedBird displacement");
            hook.Generate((assembler, original, _) => MoatLandRotationNative.Emit(assembler, S, original));
            hook.Enable();
            IntPtr entryPointer = new IntPtr(unchecked((long)entry));
            Check(Marshal.ReadByte(entryPointer) == 0xFF && Marshal.ReadByte(entryPointer, 1) == 0x25 &&
                Marshal.ReadInt32(entryPointer, 2) == 0 && Marshal.ReadInt64(entryPointer, 6) == hook.StubAddress.ToInt64() &&
                Marshal.ReadByte(entryPointer, 14) == 0x90, "rotation RedBird patch form");
            Check(unchanged.SequenceEqual(baseline()), "disabled rotation hook replays Vanilla exactly");
            Check(Logic[Tile] == (protectedFlags | Land), "disabled rotation preserves flags");

            *(int*)state = 1;
            Check(unchanged.SequenceEqual(baseline()), "active rotation preserves Vanilla registers and flags");
            Check(Logic[Tile] == (protectedFlags | Land) &&
                originalNeighbours.SequenceEqual(RotationTestDeltas.Select(delta => Logic[Tile + delta])),
                "active rotation leaves neighbouring tiles unchanged");

            foreach (int rotation in new[] { 3, 5, 7, 1 })
            {
                *(int*)((byte*)manager + RotatedNeighbourIndex) = rotation;

                // Antler: view 0 selects a wall and therefore does not scan for the height edge.
                PrepareRotationTile(72, 0x40, 3, protectedFlags);
                Logic[Tile + RotationTestDeltas[0]] = 0;
                RotationHeight[Tile + RotationTestDeltas[0]] = 80;
                Logic[Tile + RotationTestDeltas[3]] = (uint)TilePropertyFlag.IsWall;
                baseline();
                Check(Logic[Tile] == (protectedFlags | Land), "Antler shore agrees across all camera orientations");

                // The canonical neighbour is a moat, and the first qualifying height edge is dry land.
                PrepareRotationTile(72, 0x02, 3, protectedFlags | Land);
                RotationHeight[Tile + RotationTestDeltas[0]] = 80;
                Logic[Tile + RotationTestDeltas[0]] = 0;
                baseline();
                Check(Logic[Tile] == protectedFlags, "elevated moat dry edge clears land");

                // Vanilla stops at the first qualifying edge, even if that edge leaves the bit set.
                PrepareRotationTile(72, 0x04, 1, protectedFlags);
                RotationHeight[Tile + RotationTestDeltas[0]] = 80;
                Logic[Tile + RotationTestDeltas[0]] = (uint)TilePropertyFlag.River;
                RotationHeight[Tile + RotationTestDeltas[1]] = 80;
                Logic[Tile + RotationTestDeltas[1]] = 0;
                baseline();
                Check(Logic[Tile] == (protectedFlags | Land), "river first edge stops the ordered scan");

                PrepareRotationTile(8, 0, 1, protectedFlags | Land);
                RotationHeight[Tile + RotationTestDeltas[0]] = 7;
                Logic[Tile + RotationTestDeltas[0]] = 0;
                RotationHeight[Tile + RotationTestDeltas[1]] = 0;
                Logic[Tile + RotationTestDeltas[1]] = 0;
                baseline();
                Check(Logic[Tile] == protectedFlags, "low moat only considers a zero-height edge");

                PrepareRotationTile(9, 0x20, 1, protectedFlags | Land);
                baseline();
                Check(Logic[Tile] == protectedFlags, "elevated moat with no land soil flags is cleared");

                PrepareRotationTile(0, 0, 1, protectedFlags);
                baseline();
                Check(Logic[Tile] == protectedFlags, "zero-height moats keep Vanilla");

                PrepareRotationTile(72, 0x40, 0, protectedFlags);
                baseline();
                Check(Logic[Tile] == protectedFlags, "clean moats keep Vanilla");

                uint bordered = protectedFlags | (uint)TilePropertyFlag.MapBorder;
                PrepareRotationTile(72, 0x40, 1, bordered);
                baseline();
                Check(Logic[Tile] == bordered, "border tiles keep Vanilla");

                uint wall = (uint)TilePropertyFlag.IsWall;
                PrepareRotationTile(72, 0x40, 1, wall);
                baseline();
                Check(Logic[Tile] == wall, "ordinary walls keep Vanilla");

                PrepareRotationTile(72, 0x40, 1, protectedFlags | Land);
                RotationHeight[Tile + RotationTestDeltas[0]] = 0;
                Logic[Tile + RotationTestDeltas[0]] = 0;
                ushort* structure = (ushort*)((byte*)manager + StructureGrid);
                structure[Tile] = 71;
                baseline();
                Check(Logic[Tile] == protectedFlags && structure[Tile] == 71 && RotationHeight[Tile] == 72 &&
                    Soil[Tile] == 0x40 && RotationDirty[Tile] == 1, "bridge-edge update changes the land bit alone");

                // Bounds: unlike valid row data, this displacement must never be dereferenced.
                PrepareRotationTile(72, 0x40, 1, protectedFlags);
                ((int*)manager)[RotationTestRow * 8 + 3] = GameTileManagerView.NativePackedTileCapacity;
                baseline();
                Check(Logic[Tile] == (protectedFlags | Land), "out-of-array reference neighbour retains deterministic base result");
            }
        }
        Console.WriteLine("PASS: multiplayer moat land correction, installed RedBird trampoline and camera-independent native cases.");
    }

    private static void PrepareRotationTile(byte height, byte soil, byte dirty, uint flags)
    {
        RotationHeight[Tile] = height;
        Soil[Tile] = soil;
        RotationDirty[Tile] = dirty;
        Logic[Tile] = flags;
        for (int index = 0; index < RotationTestDeltas.Length; index++)
        {
            int delta = RotationTestDeltas[index];
            ((int*)manager)[RotationTestRow * 8 + index] = delta;
            RotationHeight[Tile + delta] = height;
            Logic[Tile + delta] = Moat;
        }
    }

    private static Func<ulong[]> PrepareRotationInput()
    {
        var setup = new Assembler(64);
        setup.push(rbx); setup.push(rbp); setup.push(rsi); setup.push(rdi);
        setup.push(r12); setup.push(r13); setup.push(r14); setup.push(r15);
        setup.sub(rsp, 0x100);
        for (int i = 6; i < Xmm.Length; i++)
            setup.movdqu(__xmmword_ptr[rsp + 0x60 + (i - 6) * 16], Xmm[i]);
        for (int i = 0; i < Xmm.Length; i++)
        {
            setup.mov(rax, 0xABCDEF0102030405UL + (ulong)i);
            setup.movq(Xmm[i], rax);
        }
        setup.mov(rax, 0x12345678ABCDEF01UL);
        setup.mov(rcx, M); setup.mov(rdx, 1UL);
        setup.mov(rbx, M); setup.mov(rbp, (ulong)Tile); setup.mov(rsi, M + 16); setup.mov(rdi, (ulong)Tile);
        setup.mov(r8, O); setup.mov(r9d, Tile); setup.mov(r10, 0xFEED987654321012UL); setup.mov(r11, M + 32);
        setup.mov(r13d, unchecked((int)TilePropertyFlag.IsMoat));
        setup.mov(r14, M + MoatLandRotationNative.Logic + (ulong)Tile * 4);
        setup.mov(r15d, 2);
        setup.push(0x246); setup.popfq();
        Snapshot(setup, 0);
        setup.mov(r12d, Tile);
        setup.mov(__dword_ptr[rsp + 0x20], RotationTestRow);
        setup.mov(__dword_ptr[rsp + 0x34], 1234);
        setup.jmp(C + 0x1000);
        Write(setup, C);
        var call = Marshal.GetDelegateForFunctionPointer<RunCode>(code);
        return () =>
        {
            call();
            Check(Marshal.ReadInt64(output, 56) == Marshal.ReadInt64(output, 128 + 56), "rotation continuation preserves stack pointer");
            return Enumerable.Range(0, 16).Where(index => index != 7)
                .Select(index => unchecked((ulong)Marshal.ReadInt64(output, 128 + index * 8)))
                .Concat(Enumerable.Range(0, 32).Select(index => unchecked((ulong)Marshal.ReadInt64(output, 512 + index * 8))))
                .ToArray();
        };
    }

    private static void Snapshot(Assembler a, int offset)
    {
        // R8 is an untouched output pointer in operation-only fixtures. Full displaced Vanilla
        // may change it, so those fixtures reload it without changing flags before the Post snapshot.
        a.mov(__qword_ptr[r8 + offset], rax); a.mov(__qword_ptr[r8 + offset + 8], rbx);
        a.mov(__qword_ptr[r8 + offset + 16], rcx); a.mov(__qword_ptr[r8 + offset + 24], rdx);
        a.mov(__qword_ptr[r8 + offset + 32], rsi); a.mov(__qword_ptr[r8 + offset + 40], rdi);
        a.mov(__qword_ptr[r8 + offset + 48], rbp); a.mov(__qword_ptr[r8 + offset + 56], rsp);
        a.mov(__qword_ptr[r8 + offset + 64], r9); a.mov(__qword_ptr[r8 + offset + 72], r10);
        a.mov(__qword_ptr[r8 + offset + 80], r11); a.mov(__qword_ptr[r8 + offset + 88], r12);
        a.mov(__qword_ptr[r8 + offset + 96], r13); a.mov(__qword_ptr[r8 + offset + 104], r14);
        a.mov(__qword_ptr[r8 + offset + 112], r15); a.pushfq(); a.pop(__qword_ptr[r8 + offset + 120]);
    }

    private static void Return(Assembler a)
    {
        for (int i = 6; i < 16; i++) a.movdqu(Xmm[i], __xmmword_ptr[rsp + 0x60 + (i - 6) * 16]);
        a.add(rsp, 0x100);
        a.pop(r15); a.pop(r14); a.pop(r13); a.pop(r12); a.pop(rdi); a.pop(rsi); a.pop(rbp); a.pop(rbx); a.ret();
    }
    private static void SnapshotSimd(Assembler a, int offset)
    { for (int i = 0; i < 16; i++) a.movdqu(__xmmword_ptr[r8 + offset + i * 16], Xmm[i]); }
    private static void Write(Assembler a, ulong address)
    {
        using (var bytes = new MemoryStream())
        {
            a.Assemble(new StreamCodeWriter(bytes), address);
            byte[] payload = bytes.ToArray(); Marshal.Copy(payload, 0, new IntPtr(unchecked((long)address)), payload.Length);
        }
    }
}
