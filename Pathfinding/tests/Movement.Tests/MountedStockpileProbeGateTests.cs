using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Iced.Intel;
using Microsoft.Extensions.Logging.Abstractions;
using RedBird.X64.Assembly;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.Movement.Tests
{
    // TRP-02 probe exception (MountedStockpileMovementPatch, 0x18E2FE/16 of 0x18E1E0, FBCB9319).
    // 1. The pinned source pattern and hook span equal the installed CrusaderDE.dll bytes.
    // 2. No branch of 0x18E1E0 enters the span interior (the inner JNE rel8 targets its end).
    // 3. The installed RedBird X64InlineHook displaces exactly 16 bytes of these bytes and, with
    //    the production AfterCallback layout (ContextAssemblyGenerator + replayed originals, as
    //    ContextStub.CreateGenerator emits it), relocates the JNE rel8 and the JNE rel32 correctly:
    //    every branch outcome lands on the original targets, and a cleared RAX makes the wall test
    //    fall through. The desktop CLR cannot marshal the NativePointer<T> callback, so a native
    //    callback with the same context ABI stands in for the managed one.
    internal static unsafe class MountedStockpileProbeGateTests
    {
        private const string InstalledDll = @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll";
        private const string ExpectedSha256 = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int FunctionRva = 0x18E1E0, FunctionEndRva = 0x18E491;
        private const int PatternRva = 0x18E206, HookRva = 0x18E2FE, HookSize = 16;
        private const int FallThroughRva = 0x18E30E, FailureRva = 0x18E468;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocation, uint protection);
        [DllImport("kernel32.dll")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, UIntPtr length);
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            internal IntPtr BaseAddress, AllocationBase;
            internal uint AllocationProtect, Alignment1;
            internal IntPtr RegionSize;
            internal uint State, Protect, Type, Alignment2;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int RunSpan(int profile, int flags);

        // Executable test pages and the published hook live until the test process exits.
        private static readonly List<object> Roots = new List<object>();

        internal static void Run(Action<bool, string> check, string projectDirectory)
        {
            if (!File.Exists(InstalledDll))
            {
                check(false, "mounted probe gate: installed CrusaderDE.dll missing: " + InstalledDll);
                return;
            }
            byte[] file = File.ReadAllBytes(InstalledDll);
            string hash;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
            if (hash != ExpectedSha256)
            {
                check(false, "mounted probe gate: installed CrusaderDE.dll is not the audited FBCB9319 image");
                return;
            }

            string source = File.ReadAllText(Path.Combine(projectDirectory, "src", "TroopMovement", "MountedStockpileMovementPatch.cs"));
            Match pattern = Regex.Match(source, @"ProbeEndpointWallGatePattern\s*=\s*((?:""[0-9A-F ]+""\s*\+?\s*)+);");
            byte[] pinned = pattern.Success
                ? Regex.Matches(pattern.Groups[1].Value, "[0-9A-F]{2}").Cast<Match>().Select(m => Convert.ToByte(m.Value, 16)).ToArray()
                : new byte[0];
            byte[] function = ReadRva(file, FunctionRva, FunctionEndRva - FunctionRva);
            check(pinned.Length == FallThroughRva - PatternRva &&
                    pinned.SequenceEqual(function.Skip(PatternRva - FunctionRva).Take(pinned.Length)),
                "mounted probe gate: pinned 0x18E206..0x18E30E pattern equals the installed DLL");
            byte[] span = function.Skip(HookRva - FunctionRva).Take(HookSize).ToArray();
            check(span.SequenceEqual(new byte[] { 0x45, 0x85, 0xE4, 0x75, 0x0B, 0xA9, 0x00, 0x01, 0x00, 0x10, 0x0F, 0x85, 0x5A, 0x01, 0x00, 0x00 }) &&
                    source.Contains("0x45, 0x85, 0xE4, 0x75, 0x0B, 0xA9, 0x00, 0x01, 0x00, 0x10,") &&
                    source.Contains("0x0F, 0x85, 0x5A, 0x01, 0x00, 0x00"),
                "mounted probe gate: 16-byte hook span in source and DLL");

            // Every direct branch of the function: none may land strictly inside the span.
            var decoder = Iced.Intel.Decoder.Create(64, new ByteArrayCodeReader(function));
            decoder.IP = 0x180000000UL + FunctionRva;
            ulong spanStart = 0x180000000UL + HookRva, spanEnd = spanStart + HookSize;
            bool interior = false, invalid = false;
            int branches = 0;
            while (decoder.IP < 0x180000000UL + FunctionEndRva)
            {
                Instruction instruction = decoder.Decode();
                if (instruction.IsInvalid) { invalid = true; break; }
                if (instruction.FlowControl == FlowControl.ConditionalBranch || instruction.FlowControl == FlowControl.UnconditionalBranch)
                {
                    if (instruction.Op0Kind != OpKind.NearBranch64) { interior = true; continue; }
                    branches++;
                    ulong target = instruction.NearBranchTarget;
                    if (target > spanStart && target < spanEnd) interior = true;
                }
            }
            check(!invalid && !interior && branches > 10,
                "mounted probe gate: no branch of 0x18E1E0 enters 0x18E2FF..0x18E30D");

            RunInstalledBackend(check, span, source);
        }

        private static void RunInstalledBackend(Action<bool, string> check, byte[] span, string sourceText)
        {
            RedBirdPatchBinding.PrelinkThreadPatchImports();
            IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x1000, 0x3000, 0x40);
            check(page != IntPtr.Zero, "mounted probe gate: executable harness page");
            if (page == IntPtr.Zero) return;
            Roots.Add(page);
            ulong pageAddress = unchecked((ulong)page.ToInt64());
            const int Entry = 0x000, Span = 0x100, Callback = 0x040;
            const int FallThrough = Span + (FallThroughRva - HookRva);
            const int Failure = FallThrough + (FailureRva - FallThroughRva);
            IntPtr control = Marshal.AllocHGlobal(16);
            Roots.Add(control);
            Marshal.WriteInt64(control, 0, 0); // byte 0: clear RAX; dword 8: callback count
            Marshal.WriteInt64(control, 8, 0);
            ulong controlAddress = unchecked((ulong)control.ToInt64());

            byte[] image = new byte[0x1000];
            for (int i = 0; i < image.Length; i++) image[i] = 0xCC;
            Put(image, Entry, Assemble(pageAddress + Entry, a =>
            {
                a.push(r12);
                a.mov(r12d, ecx);
                a.mov(eax, edx);
                a.jmp(pageAddress + Span);
            }));
            // Native stand-in with the managed callback's ABI: RCX = X64SmartCPUContext*, RAX at +0.
            Put(image, Callback, Assemble(pageAddress + Callback, a =>
            {
                var skip = a.CreateLabel();
                a.mov(rax, controlAddress);
                a.inc(__dword_ptr[rax + 8]);
                a.cmp(__byte_ptr[rax], 0);
                a.je(skip);
                a.mov(__qword_ptr[rcx], 0);
                a.Label(ref skip);
                a.ret();
            }));
            Put(image, Span, span);
            Put(image, FallThrough, Assemble(pageAddress + FallThrough, a => { a.mov(eax, 1); a.pop(r12); a.ret(); }));
            Put(image, Failure, Assemble(pageAddress + Failure, a => { a.mov(eax, 2); a.pop(r12); a.ret(); }));
            Marshal.Copy(image, 0, page, image.Length);

            var hook = new X64InlineHook(pageAddress + Span, HookSize, NullLogger.Instance, "mounted probe gate fixture");
            Roots.Add(hook);
            check(hook.DisplacedByteCount == HookSize, "mounted probe gate: installed RedBird displaces exactly 16 bytes");
            if (hook.DisplacedByteCount != HookSize) return;
            X64SmartCPUContextRegs registers = X64SmartCPUContextRegs.Volatile |
                X64SmartCPUContextRegs.RBX | X64SmartCPUContextRegs.RBP | X64SmartCPUContextRegs.RSI |
                X64SmartCPUContextRegs.R12 | X64SmartCPUContextRegs.R15;
            check(sourceText.Contains("X64SmartCPUContextRegs.R12 | X64SmartCPUContextRegs.R15") &&
                    sourceText.Contains("X64SmartCPUContextRegs.RBX | X64SmartCPUContextRegs.RBP | X64SmartCPUContextRegs.RSI |"),
                "mounted probe gate: fixture register mask equals the production mask");
            // Same layout as ContextStub.CreateGenerator with OverwrittenInstructionPlacement.AfterCallback.
            // ContextAssemblyGenerator is internal to the installed RedBird.X64; invoke the real one.
            System.Reflection.MethodInfo generate = typeof(X64InlineHook).Assembly
                .GetType("RedBird.X64.Assembly.ContextAssemblyGenerator", throwOnError: true)
                .GetMethod("Generate", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                    null, new[] { typeof(Assembler), typeof(IntPtr), typeof(X64SmartCPUContextRegs) }, null);
            check(generate != null, "mounted probe gate: installed ContextAssemblyGenerator.Generate");
            if (generate == null) return;
            hook.Generate((asm, original, returnAddress) =>
            {
                generate.Invoke(null, new object[] { asm, (IntPtr)(long)(pageAddress + Callback), registers });
                asm.AddInstructions(original);
            });
            hook.Enable();
            FlushInstructionCache(GetCurrentProcess(), page, (UIntPtr)0x1000);

            // Read at most to the end of the stub's committed region (RedBird slabs have no public size).
            check(VirtualQuery(hook.StubAddress, out MemoryBasicInformation region, (UIntPtr)Marshal.SizeOf(typeof(MemoryBasicInformation))) != UIntPtr.Zero,
                "mounted probe gate: stub region query");
            long available = region.BaseAddress.ToInt64() + region.RegionSize.ToInt64() - hook.StubAddress.ToInt64();
            byte[] stub = new byte[(int)Math.Max(0, Math.Min(512, available))];
            Marshal.Copy(hook.StubAddress, stub, 0, stub.Length);
            var stubDecoder = Iced.Intel.Decoder.Create(64, new ByteArrayCodeReader(stub));
            stubDecoder.IP = unchecked((ulong)hook.StubAddress.ToInt64());
            bool shortTarget = false, failureTarget = false;
            while (stubDecoder.IP < unchecked((ulong)hook.StubAddress.ToInt64()) + (ulong)stub.Length && !(shortTarget && failureTarget))
            {
                Instruction instruction = stubDecoder.Decode();
                if (instruction.IsInvalid) break;
                if (instruction.Mnemonic == Mnemonic.Jne && instruction.NearBranchTarget == pageAddress + FallThrough) shortTarget = true;
                if (instruction.Mnemonic == Mnemonic.Jne && instruction.NearBranchTarget == pageAddress + Failure) failureTarget = true;
            }
            check(shortTarget && failureTarget,
                "mounted probe gate: stub replays both JNEs with their original absolute targets");

            var run = (RunSpan)Marshal.GetDelegateForFunctionPointer(page + Entry, typeof(RunSpan));
            Roots.Add(run);
            var cases = new[]
            {
                // profile, flags, clear RAX, expected (1 = 0x18E30E, 2 = 0x18E468 return -1)
                (1, 0x102, false, 1), (1, 0x102, true, 1), (1, 0, false, 1),
                (0, 0x102, false, 2), (0, 0x10000000, false, 2), (0, 0x102, true, 1),
                (0, 0x2, false, 1), (0, 0, false, 1)
            };
            bool all = true;
            foreach (var test in cases)
            {
                Marshal.WriteByte(control, 0, (byte)(test.Item3 ? 1 : 0));
                int before = Marshal.ReadInt32(control, 8);
                int result = run(test.Item1, test.Item2);
                bool ok = result == test.Item4 && Marshal.ReadInt32(control, 8) == before + 1;
                if (!ok) Console.WriteLine($"FAIL detail: profile={test.Item1} flags=0x{test.Item2:X} clear={test.Item3} result={result}");
                all &= ok;
            }
            check(all, "mounted probe gate: relocated JNE rel8/rel32 keep Vanilla outcomes; cleared RAX passes the wall test; callback runs once");
            Console.WriteLine($"Mounted probe gate: installed RedBird stub executed {cases.Length} cases, displaced={hook.DisplacedByteCount}, " +
                $"stub=0x{hook.StubAddress.ToInt64():X}, allPassed={all}.");
        }

        private static byte[] Assemble(ulong ip, Action<Assembler> emit)
        {
            var asm = new Assembler(64);
            emit(asm);
            var writer = new ArrayWriter();
            asm.Assemble(writer, ip);
            return writer.Bytes.ToArray();
        }

        private static void Put(byte[] image, int offset, byte[] bytes) => Array.Copy(bytes, 0, image, offset, bytes.Length);

        private static byte[] ReadRva(byte[] file, int rva, int length)
        {
            int pe = BitConverter.ToInt32(file, 0x3C);
            int sections = BitConverter.ToUInt16(file, pe + 6);
            int optional = BitConverter.ToUInt16(file, pe + 20);
            int header = pe + 24 + optional;
            for (int i = 0; i < sections; i++, header += 40)
            {
                int virtualAddress = BitConverter.ToInt32(file, header + 12);
                int rawSize = BitConverter.ToInt32(file, header + 16);
                int rawPointer = BitConverter.ToInt32(file, header + 20);
                if (rva >= virtualAddress && rva + length <= virtualAddress + rawSize)
                {
                    var bytes = new byte[length];
                    Array.Copy(file, rawPointer + rva - virtualAddress, bytes, 0, length);
                    return bytes;
                }
            }
            throw new InvalidOperationException($"RVA 0x{rva:X} is not in a raw section.");
        }

        private sealed class ArrayWriter : CodeWriter
        {
            internal readonly List<byte> Bytes = new List<byte>();
            public override void WriteByte(byte value) => Bytes.Add(value);
        }
    }
}
