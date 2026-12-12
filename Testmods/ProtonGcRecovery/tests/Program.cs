using System;
using System.Runtime.InteropServices;

namespace ProtonGcRecovery
{
    internal static class Program
    {
        private const long MiB = 1024 * 1024;
        private const long Baseline = 800 * MiB;

        private static void Main()
        {
            Require(Environment.Is64BitProcess && !WineHost.IsLinux(), "Native x64 Windows must be inactive.");
            Require(WineHost.ProtonToolHint("/steam/SteamLinuxRuntime_sniper:/home/person/compatibilitytools.d/GE-Proton11-17/") ==
                "GE-Proton11-17", "Record only the Proton folder name, without personal installation paths.");
            Require(WineHost.ProtonToolHint("/steam/SteamLinuxRuntime_sniper") == "unknown", "Absent version metadata is unknown.");
            Require(WineHost.ProtonToolHint("/steam/Proton Experimental\nGC_END") == "Proton_Experimental_GC_END",
                "Runtime metadata must not inject log lines.");
            CheckNativeRead();

            var healthy = new StallDetector(1);
            for (int time = 0; time <= 100; time += 5)
                Require(!healthy.Observe(time, Baseline + time * MiB, time / 5, true), "Healthy GC must stay idle.");

            var stall = new StallDetector(1);
            for (int time = 0; time < 20; time += 5)
                Require(!stall.Observe(time, Baseline + time * 48 * MiB, 4039, true), "Transient growth must not trigger.");
            Require(stall.Observe(20, Baseline + 960 * MiB, 4039, true), "Report 8 pattern must trigger.");
            Require(!stall.Observe(25, Baseline, 4040, true), "A new collection must reset the window.");

            var slow = new StallDetector(1);
            for (int time = 0; time <= 20; time += 5)
                Require(!slow.Observe(time, Baseline + time * MiB, 5, true), "Small growth must stay idle.");
            Require(!slow.Observe(120, Baseline + 1000 * MiB, 5, true), "A sampling gap must not count towards a stall.");
            Require(!slow.Observe(125, Baseline + 1000 * MiB, 5, false), "Disabled or manual GC must clear the window.");

            const ulong wrapped = ulong.MaxValue - 2900000000;
            const ulong threshold = 3100000000000000000;
            Require(new CollectorState(wrapped, threshold, false, false).HasWrappedThreshold, "The audited signature must match.");
            Require(!new CollectorState(166000, 24000000, false, false).HasWrappedThreshold, "A patched or healthy collector must stay idle.");
            Require(!new CollectorState(wrapped, 24000000, false, false).HasWrappedThreshold, "Both signs of the Wine bug are required.");
            Require(!new CollectorState(166000, threshold, false, false).HasWrappedThreshold, "An unrelated threshold must stay idle.");
            Require(!new CollectorState(wrapped, threshold, true, false).HasWrappedThreshold, "Explicitly disabled GC must stay idle.");
            Require(!new CollectorState(wrapped, threshold, false, true).HasWrappedThreshold, "Manual GC must stay idle.");
            CheckRecoveryEpisode(new CollectorState(wrapped, threshold, false, false),
                new CollectorState(166000, 24000000, false, false));
            Console.WriteLine("Passed Windows gate, stall detection, native signature and bounded recovery tests.");
        }

        private static void CheckRecoveryEpisode(CollectorState broken, CollectorState sane)
        {
            var episode = new RecoveryEpisode(1);
            Require(episode.CanAttempt(20), "First confirmed stall may be handled immediately.");
            episode.CompleteAttempt(20, 4040);
            Require(!episode.ConfirmProgress(4040, sane), "The forced collection cannot confirm later GC progress.");
            Require(!episode.ConfirmProgress(4041, broken), "Counter movement with a repeated Wine signature is not recovery.");
            Require(!episode.TakeWarning(49) && episode.TakeWarning(50) && !episode.TakeWarning(78), "Warn once for an unresolved episode.");
            Require(!episode.CanAttempt(79) && episode.CanAttempt(80), "A failed first attempt may be retried after the cooldown.");
            episode.CompleteAttempt(80, 4042);
            Require(!episode.CanAttempt(1000), "Never keep forcing collections while the same episode remains unresolved.");
            Require(episode.ConfirmProgress(4043, sane), "A later collection with sane native values confirms recovery.");
            Require(!episode.CanAttempt(139) && episode.CanAttempt(140), "Next independent stall may be handled after cooldown.");
        }

        private static void CheckNativeRead()
        {
            long value = 3100000000000000000;
            IntPtr address = Marshal.AllocHGlobal(sizeof(long));
            try
            {
                Marshal.WriteInt64(address, value);
                var buffer = new byte[8];
                Require(Native.ReadProcessMemory(Native.GetCurrentProcess(), address, buffer, (UIntPtr)8, out UIntPtr read) &&
                    read.ToUInt64() == 8 && BitConverter.ToInt64(buffer, 0) == value, "ReadProcessMemory native ABI.");
            }
            finally { Marshal.FreeHGlobal(address); }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
