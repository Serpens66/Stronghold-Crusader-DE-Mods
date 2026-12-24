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

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetWineText();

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

        internal static string DescribeRuntime()
        {
            IntPtr ntdll = Native.GetModuleHandle("ntdll.dll");
            string version = ReadWineText(ntdll, "wine_get_version");
            string build = ReadWineText(ntdll, "wine_get_build_id");
            string tool = ProtonToolHint(Environment.GetEnvironmentVariable("STEAM_COMPAT_TOOL_PATHS"));
            return $"wineVersion={version} wineBuild={build} protonToolHint={tool}";
        }

        private static string ReadWineText(IntPtr module, string export)
        {
            IntPtr address = Native.GetProcAddress(module, export);
            return address == IntPtr.Zero ? "unknown" :
                LogValue(Marshal.PtrToStringAnsi(Marshal.GetDelegateForFunctionPointer<GetWineText>(address)()));
        }

        internal static string ProtonToolHint(string paths)
        {
            if (string.IsNullOrEmpty(paths)) return "unknown";
            foreach (string path in paths.Split(':'))
            {
                string trimmed = path.TrimEnd('/');
                string name = trimmed.Substring(trimmed.LastIndexOf('/') + 1);
                if (name.IndexOf("proton", StringComparison.OrdinalIgnoreCase) >= 0)
                    return LogValue(name);
            }
            return "unknown";
        }

        private static string LogValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "unknown";
            var safe = new StringBuilder();
            foreach (char character in value)
            {
                if (safe.Length == 160) break;
                safe.Append(char.IsLetterOrDigit(character) || ".-_+()".IndexOf(character) >= 0 ? character : '_');
            }
            return safe.ToString();
        }
    }

    internal sealed class MonoCollector
    {
        private const string AuditedHash = "6EF9F938FE54C1D4ED6958F892596A39721B488D4EBED1A54F1644ECB230216F";
        private readonly IntPtr module;
        private readonly byte[] word = new byte[8];

        private MonoCollector(IntPtr module) => this.module = module;

        internal static MonoCollector Open(out string reason)
        {
            IntPtr module = Native.GetModuleHandle("mono-2.0-bdwgc.dll");
            if (module == IntPtr.Zero)
            {
                reason = "mono_module_missing";
                return null;
            }
            var path = new StringBuilder(32768);
            uint length = Native.GetModuleFileName(module, path, path.Capacity);
            if (length == 0 || length >= path.Capacity)
            {
                reason = $"mono_module_path_unavailable length={length} win32={Marshal.GetLastWin32Error()}";
                return null;
            }
            using (var stream = File.OpenRead(path.ToString()))
            using (var sha256 = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
                reason = $"mono_hash={hash}";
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
            bool success = Native.ReadProcessMemory(Native.GetCurrentProcess(), IntPtr.Add(module, offset),
                word, (UIntPtr)width, out UIntPtr read);
            int error = success ? 0 : Marshal.GetLastWin32Error();
            if (!success || read.ToUInt64() != (ulong)width)
                throw new IOException($"Mono state read failed at RVA 0x{offset:X}. Requested {width}, read {read}, Win32 error {error}.");
            return width == 8 ? BitConverter.ToUInt64(word, 0) : BitConverter.ToUInt32(word, 0);
        }
    }

    internal static class Native
    {
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        internal static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        internal static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int capacity);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        internal static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] buffer,
            UIntPtr size, out UIntPtr read);
    }
}
