using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ProtonGcRecovery
{
    internal static class WineHost
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GetHostVersion(out IntPtr system, out IntPtr release);

        internal static bool IsLinux()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || !Environment.Is64BitProcess)
                return false;
            IntPtr ntdll = Native.GetModuleHandle("ntdll.dll");
            if (ntdll == IntPtr.Zero) return false;
            IntPtr export = Native.GetProcAddress(ntdll, "wine_get_host_version");
            if (export == IntPtr.Zero) return false;
            Marshal.GetDelegateForFunctionPointer<GetHostVersion>(export)(out IntPtr system, out _);
            return string.Equals(Marshal.PtrToStringAnsi(system), "Linux", StringComparison.Ordinal);
        }
    }

    internal sealed class MonoCollector
    {
        private const string AuditedHash = "6EF9F938FE54C1D4ED6958F892596A39721B488D4EBED1A54F1644ECB230216F";
        private readonly IntPtr module;
        private readonly byte[] word = new byte[8];

        private MonoCollector(IntPtr module) => this.module = module;

        internal static MonoCollector Open()
        {
            IntPtr module = Native.GetModuleHandle("mono-2.0-bdwgc.dll");
            if (module == IntPtr.Zero) return null;
            var path = new StringBuilder(32768);
            uint length = Native.GetModuleFileName(module, path, path.Capacity);
            if (length == 0 || length >= path.Capacity) return null;
            using (var stream = File.OpenRead(path.ToString()))
            using (var sha256 = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
                return hash == AuditedHash ? new MonoCollector(module) : null;
            }
        }

        internal CollectorState Read()
        {
            // Read only verified data in the resident Mono image. ReadProcessMemory reports
            // an inaccessible page as a recoverable error without dereferencing it in managed code.
            ulong stacks = ReadWord(0x74F0A0, 8);
            ulong threshold = ReadWord(0x74F3C0, 8);
            bool disabled = ReadWord(0x74F304, 4) != 0;
            bool automaticDisabled = ReadWord(0x74EB08, 4) != 0;
            return new CollectorState(stacks, threshold, disabled, automaticDisabled);
        }

        private ulong ReadWord(int offset, int width)
        {
            if (!Native.ReadProcessMemory(Native.GetCurrentProcess(), IntPtr.Add(module, offset),
                word, (UIntPtr)width, out UIntPtr read) || read.ToUInt64() != (ulong)width)
                throw new IOException("Unable to read audited Mono collector state.");
            return width == 8 ? BitConverter.ToUInt64(word, 0) : BitConverter.ToUInt32(word, 0);
        }
    }

    internal static class Native
    {
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        internal static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int capacity);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        internal static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] buffer,
            UIntPtr size, out UIntPtr read);
    }
}
