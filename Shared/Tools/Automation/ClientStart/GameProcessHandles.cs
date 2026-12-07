using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using FileTime = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Shcde.ClientStart
{
    public static class GameProcessHandles
    {
        private const uint StopAccess = 0x0001 | 0x1000 | 0x00100000; // terminate, limited query, synchronize
        private const uint WaitSignaled = 0, WaitTimeout = 258;
        private const int InvalidProcessId = 87, MoreData = 234;

        [StructLayout(LayoutKind.Sequential)]
        public struct FileUser
        {
            public int ProcessId;
            private FileTime started;
            public long CreatedFileTime { get { return Ticks(started); } }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessInfo
        {
            public FileUser Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
            public uint AppType, AppStatus, Session;
            [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
        }

        public static FileUser[] FindFileUsers(string[] paths)
        {
            uint session;
            Check("RmStartSession", RmStartSession(out session, 0, new StringBuilder(33)));
            try
            {
                Check("RmRegisterResources", RmRegisterResources(session, (uint)paths.Length, paths, 0, IntPtr.Zero, 0, IntPtr.Zero));
                uint count = 0, required, reboot;
                var details = new ProcessInfo[0];
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    int status = RmGetList(session, out required, ref count, details.Length == 0 ? null : details, out reboot);
                    if (status == MoreData)
                    {
                        details = new ProcessInfo[required];
                        count = required;
                        continue;
                    }
                    Check("RmGetList", status);
                    var users = new FileUser[count];
                    for (int index = 0; index < users.Length; index++) users[index] = details[index].Process;
                    return users;
                }
                throw new Win32Exception(MoreData, "The set of file users changed during Restart Manager discovery.");
            }
            finally { RmEndSession(session); }
        }

        // All identity checks and termination use the same OS handle. A PID reused
        // after discovery cannot redirect a Restart Manager match to another process.
        public static string StopExact(int pid, string expectedPath, long createdFileTime)
        {
            using (SafeWaitHandle process = OpenProcess(StopAccess, false, pid))
            {
                if (process.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == InvalidProcessId) return "ALREADY-EXITED";
                    throw new Win32Exception(error, "OpenProcess failed for PID " + pid + ".");
                }
                if (Exited(process, 0)) return "ALREADY-EXITED";
                var image = new StringBuilder(32768);
                int size = image.Capacity;
                if (!QueryFullProcessImageName(process, 0, image, ref size))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not identify PID " + pid + " by executable path.");
                if (!string.Equals(Path.GetFullPath(image.ToString()), Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase))
                    return "OTHER-PROCESS";
                FileTime created, exited, kernel, user;
                if (!GetProcessTimes(process, out created, out exited, out kernel, out user))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read PID " + pid + " creation time.");
                if (createdFileTime != 0 && createdFileTime != Ticks(created)) return "REPLACED-PROCESS";
                if (!TerminateProcess(process, 1))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (Exited(process, 0)) return "ALREADY-EXITED";
                    throw new Win32Exception(error, "TerminateProcess failed for PID " + pid + ".");
                }
                return Exited(process, 5000) ? "TERMINATED" : "FAILED still-running";
            }
        }

        private static bool Exited(SafeWaitHandle process, uint milliseconds)
        {
            uint status = WaitForSingleObject(process, milliseconds);
            if (status == WaitSignaled) return true;
            if (status == WaitTimeout) return false;
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Waiting for the game process failed.");
        }

        private static long Ticks(FileTime value) { return ((long)value.dwHighDateTime << 32) | (uint)value.dwLowDateTime; }
        private static void Check(string operation, int status)
        {
            if (status != 0) throw new Win32Exception(status, operation + " failed (Win32 " + status + ").");
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RmRegisterResources(uint session, uint pathCount, string[] paths,
            uint appCount, IntPtr apps, uint serviceCount, IntPtr services);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmGetList(uint session, out uint required, ref uint provided,
            [In, Out] ProcessInfo[] apps, out uint rebootReasons);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint session);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeWaitHandle OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(SafeWaitHandle process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(SafeWaitHandle process, out FileTime created,
            out FileTime exited, out FileTime kernel, out FileTime user);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(SafeWaitHandle process, uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(SafeWaitHandle process, uint milliseconds);
    }
}
