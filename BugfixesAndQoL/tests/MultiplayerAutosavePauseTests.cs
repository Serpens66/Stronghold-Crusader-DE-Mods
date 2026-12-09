using System;
using System.IO;
using System.Runtime.InteropServices;
using BugfixesAndQoL.Multiplayer;
using Iced.Intel;
using RedBird.X64.Hooks;
using SHCDESE.Interop.Enums;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL
{
    internal static class MultiplayerAutosavePauseTests
    {
        private const int RequestTimeOffset = 0xDFC, IntervalTimeOffset = 0x279F9C;
        private const int FirstPendingSlotOffset = 0x370BF0, PendingSlotsOffset = 0xB0BF8;
        private const int TestStamp = 250, OldRequestTime = 31, OldIntervalTime = 52;
        private const int ReplayedTargetOffset = 0x18;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Invoke(IntPtr network);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr bytes, uint allocationType, uint protection);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);

        internal static void Run(Action<bool, string> check)
        {
            IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x40);
            IntPtr network = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x371000, 0x3000, 0x04);
            try
            {
                if (page == IntPtr.Zero || network == IntPtr.Zero)
                    throw new InvalidOperationException("Could not allocate the autosave instruction fixture.");

                IntPtr entry = page + 0x100;
                IntPtr exit = page + 0x200;
                IntPtr active = page + 0x300;
                IntPtr paused = page + 0x304;
                IntPtr replayedNetwork = page + 0x308;

                var start = new Assembler(64);
                start.push(rbx);
                start.mov(rbx, rcx);
                start.mov(eax, TestStamp);
                start.jmp(Address(entry));
                Write(start, page);

                // Replay the actual native stores and redirect the RIP-relative LEA to
                // a nearby test target. The two tails distinguish queue vs deferral.
                byte[] original = (byte[])MultiplayerAutosavePauseCode.Original.Clone();
                BitConverter.GetBytes(checked((int)((replayedNetwork + ReplayedTargetOffset).ToInt64() - (entry.ToInt64() + 13))))
                    .CopyTo(original, 9);
                Marshal.Copy(original, 0, entry, original.Length);

                var continuation = new Assembler(64);
                continuation.mov(r11, Address(replayedNetwork));
                continuation.mov(__qword_ptr[r11], rcx);
                continuation.mov(eax, 1);
                continuation.pop(rbx);
                continuation.ret();
                Write(continuation, entry + original.Length);

                var early = new Assembler(64);
                early.xor(eax, eax);
                early.pop(rbx);
                early.ret();
                Write(early, exit);

                var invoke = Marshal.GetDelegateForFunctionPointer<Invoke>(page);
                using (var hook = new X64InlineHook(Address(entry), original.Length, name: "MultiplayerAutosavePause"))
                {
                    check(hook.DisplacedByteCount == original.Length, "autosave hook displaces the audited three instructions");
                    hook.Generate((assembler, instructions, _) =>
                        MultiplayerAutosavePauseCode.Emit(assembler, instructions, Address(active), Address(paused), Address(exit)));
                    hook.Enable();
                    Exercise(invoke, network, active, paused, replayedNetwork, check);
                }
            }
            finally
            {
                if (network != IntPtr.Zero) VirtualFree(network, UIntPtr.Zero, 0x8000);
                if (page != IntPtr.Zero) VirtualFree(page, UIntPtr.Zero, 0x8000);
            }
        }

        private static void Exercise(Invoke invoke, IntPtr network, IntPtr active, IntPtr paused,
            IntPtr replayedNetwork, Action<bool, string> check)
        {
            Marshal.WriteInt32(network, FirstPendingSlotOffset, 0);
            Marshal.WriteByte(network, PendingSlotsOffset + 8, (byte)ChoreType.SaveGame);
            Marshal.WriteByte(network, PendingSlotsOffset + 9, 1);
            Marshal.WriteInt32(paused, 1);
            Prepare(network, replayedNetwork);
            check(invoke(network) == 1 && SawVanillaReplay(network, replayedNetwork),
                "autosave option off preserves Vanilla even when paused with a queued save");

            Marshal.WriteInt32(active, 1);
            Prepare(network, replayedNetwork);
            check(invoke(network) == 0 && Marshal.ReadInt32(network, RequestTimeOffset) == OldRequestTime &&
                  Marshal.ReadInt32(network, IntervalTimeOffset) == OldIntervalTime,
                "autosave option on defers a paused deadline without writing either timer");

            Marshal.WriteInt32(paused, 0);
            check(invoke(network) == 0 && Marshal.ReadInt32(network, RequestTimeOffset) == OldRequestTime &&
                  Marshal.ReadInt32(network, IntervalTimeOffset) == TestStamp,
                "the pending save covers the first resumed deadline instead of issuing a duplicate");
            check(Marshal.ReadByte(network, PendingSlotsOffset + 8) == (byte)ChoreType.SaveGame &&
                  Marshal.ReadByte(network, PendingSlotsOffset + 9) == 1,
                "autosave deferral does not modify the pending save");

            Marshal.WriteByte(network, PendingSlotsOffset + 9, 10);
            Prepare(network, replayedNetwork);
            check(invoke(network) == 1 && SawVanillaReplay(network, replayedNetwork),
                "the next deadline queues normally once the save has executed");
        }

        private static void Prepare(IntPtr network, IntPtr replayedNetwork)
        {
            Marshal.WriteInt32(network, RequestTimeOffset, OldRequestTime);
            Marshal.WriteInt32(network, IntervalTimeOffset, OldIntervalTime);
            Marshal.WriteIntPtr(replayedNetwork, IntPtr.Zero);
        }

        private static bool SawVanillaReplay(IntPtr network, IntPtr replayedNetwork) =>
            Marshal.ReadInt32(network, RequestTimeOffset) == TestStamp &&
            Marshal.ReadInt32(network, IntervalTimeOffset) == TestStamp &&
            Marshal.ReadIntPtr(replayedNetwork) == replayedNetwork + ReplayedTargetOffset;

        private static ulong Address(IntPtr pointer) => unchecked((ulong)pointer.ToInt64());

        private static void Write(Assembler asm, IntPtr destination)
        {
            using (var stream = new MemoryStream())
            {
                asm.Assemble(new StreamCodeWriter(stream), Address(destination));
                byte[] bytes = stream.ToArray();
                Marshal.Copy(bytes, 0, destination, bytes.Length);
            }
        }
    }
}
