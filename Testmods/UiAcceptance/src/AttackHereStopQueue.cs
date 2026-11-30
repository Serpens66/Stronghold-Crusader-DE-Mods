using System;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared.NativeSites;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop.Enums;
using Shared;

namespace UiAcceptance
{
    internal static unsafe class AttackHereStopQueue
    {
        private const string Feature = "AttackHereStopQueue";
        private const string ReferenceHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        // FBCB9319: 0x199B50 stages two dwords then tail-jumps to the queue with opcode 0x24.
        private const int QueueRva = 0x23990, TribeRva = 0x86C132C, CommandRva = 0x86C1330;
        private const byte UnitOrder = 0x24; // The Extender's name for this opcode is provisional.
        private static readonly byte[] Entry = { 0x48, 0x89, 0x5C, 0x24, 8, 0x48, 0x89, 0x6C, 0x24, 0x10 };

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void QueueCall(IntPtr manager, byte opcode);

        private static readonly QueueCall Callback = Observe;
        private static QueueCall original;
        private static int* tribeField;
        private static int* commandField;
        private static Func<bool> checkIntegrity;
        private static string installationError;
        private static int watchedTribe = -1;
        private static int watchedThread;
        private static int stopCount;

        internal static void ConfigureStartup() => CrusaderLibrary.Instance.LibraryLoaded += Install;

        private static void Install(CrusaderLibraryLoadContext context)
        {
            NativeDetour<QueueCall> candidate = null;
            bool claimed = false;
            try
            {
                if (!string.Equals(DebugLogHelper.InstalledNativeSha256(), ReferenceHash, StringComparison.OrdinalIgnoreCase) ||
                    context.Memory.Length < CommandRva + sizeof(int))
                    throw new InvalidOperationException("Attack Here queue observation requires the audited FBCB9319 image and order fields.");
                ulong image = unchecked((ulong)context.ModuleHandle.ToInt64());
                NativePatchGuard.Bind(context, UiAcceptancePlugin.Log);
                var claim = NativeSiteRegistry.Register(UiAcceptancePlugin.Guid, Feature,
                    new[] { new NativeSiteSpan(QueueRva, Entry.Length, NativeSiteMode.Exclusive) });
                if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);
                claimed = true;

                candidate = AuditedEntryDetour.Prepare(context.Memory, image, QueueRva, Entry, Callback, Feature);
                original = candidate.Original;
                tribeField = (int*)(image + TribeRva);
                commandField = (int*)(image + CommandRva);
                AuditedEntryDetour.Publish(candidate, Callback, Feature);
                checkIntegrity = NativePatchGuard.CaptureIntegrity(new IHook[] { candidate }, Feature);
            }
            catch (Exception error)
            {
                if (candidate == null || !AuditedEntryDetour.WasPublished(candidate))
                {
                    candidate?.Dispose();
                    if (claimed) NativeSiteRegistry.Unregister(UiAcceptancePlugin.Guid, Feature);
                }
                installationError = error.Message;
                AcceptLog.Warn($"{Feature} initialization failed: {error}");
            }
        }

        internal static void RequireReady()
        {
            NativePatchGuard.Recheck();
            Runner.Require(checkIntegrity != null && checkIntegrity(),
                installationError ?? "The Attack Here queue observer is unavailable or its native entry changed.");
        }

        internal static int Begin(int tribe)
        {
            RequireReady();
            int start = Volatile.Read(ref stopCount);
            watchedThread = Environment.CurrentManagedThreadId;
            Volatile.Write(ref watchedTribe, tribe);
            return start;
        }

        internal static int End(int start)
        {
            Volatile.Write(ref watchedTribe, -1);
            RequireReady();
            return Volatile.Read(ref stopCount) - start;
        }

        internal static void Cancel() => Volatile.Write(ref watchedTribe, -1);

        private static void Observe(IntPtr manager, byte opcode)
        {
            if (opcode == UnitOrder)
            {
                int tribe = Volatile.Read(ref watchedTribe);
                if (tribe >= 0 && watchedThread == Environment.CurrentManagedThreadId &&
                    *tribeField == tribe && *commandField == (int)TribeAICommand.UnitStop)
                    Interlocked.Increment(ref stopCount);
            }
            original(manager, opcode);
        }
    }
}
