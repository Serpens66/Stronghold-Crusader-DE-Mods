using APIShared.NativeSites;
using BepInEx.Logging;
using R3;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API.LowLevel;
using Shared;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace BugfixesAndQoL
{
    internal static class AttackHereModeFix
    {
        private const string Feature = "AttackHereMode";
        private static readonly object ActivationLock = new object();
        private static HookTransaction published;
        private static IDisposable missionObserver;
        private static IntPtr gate;
        private static bool intact;

        internal static void Install(CrusaderLibraryLoadContext context, bool referenceHashMatches, ManualLogSource log)
        {
            if (published != null) return;
            if (!referenceHashMatches)
                throw new InvalidOperationException("Attack Here requires the audited CrusaderDE.dll layout.");

            ulong image = unchecked((ulong)context.ModuleHandle.ToInt64());
            var sites = AttackHereModeCode.Sites;
            var spans = new NativeSiteSpan[sites.Length];
            for (int index = 0; index < sites.Length; index++)
            {
                var site = sites[index];
                if (context.Memory.Length < site.Rva + site.Bytes.Length ||
                    !context.Memory.Slice(site.Rva, site.Bytes.Length).SequenceEqual(site.Bytes))
                    throw new InvalidOperationException($"Attack Here reference bytes differ at RVA 0x{site.Rva:X}.");
                NativePatchGuard.RequireUnpatched(image + (uint)site.Rva, site.Bytes.Length, Feature, Feature);
                spans[index] = new NativeSiteSpan(site.Rva, site.Bytes.Length, NativeSiteMode.Exclusive);
            }

            var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature, spans);
            if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);
            HookTransaction candidate = null;
            IntPtr candidateGate = IntPtr.Zero;
            IDisposable candidateObserver = null;
            try
            {
                candidateGate = Marshal.AllocHGlobal(sizeof(int));
                Marshal.WriteInt32(candidateGate, 0);
                ulong flag = unchecked((ulong)candidateGate.ToInt64());
                candidate = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region);
                var handles = new HookHandle<X64InlineHook>[sites.Length];
                for (int index = 0; index < sites.Length; index++)
                {
                    var site = sites[index];
                    var handle = new HookHandle<X64InlineHook>();
                    handles[index] = handle;
                    candidate.AddInline(handle, HookTarget.FromAddress(image + (uint)site.Rva),
                        (assembler, original, continuation) => AttackHereModeCode.Emit(assembler, original,
                            continuation, image, flag, site.Rva, site.Bytes.Length, site.InstructionCount),
                        hookSize: site.Bytes.Length, name: $"{Feature} 0x{site.Rva:X}");
                }

                var result = NativePatchGuard.Commit(candidate, Feature);
                if (!result.IsCompleteSuccess) throw new InvalidOperationException(result.ToString());
                for (int index = 0; index < sites.Length; index++)
                {
                    var hook = handles[index].Hook;
                    if (hook == null || !hook.IsInstalled || hook.TargetAddress != image + (uint)sites[index].Rva ||
                        hook.DisplacedByteCount != sites[index].Bytes.Length || !HasExpectedJump(hook))
                        throw new InvalidOperationException($"Attack Here published span differs at RVA 0x{sites[index].Rva:X}.");
                }

                var checkIntegrity = NativePatchGuard.CaptureIntegrity(result.Installed, Feature);
                candidateObserver = MissionEvents.Started.Subscribe(_ =>
                {
                    if (checkIntegrity()) return;
                    lock (ActivationLock)
                    {
                        intact = false;
                        Volatile.Write(ref GateValue(), 0);
                    }
                });
                gate = candidateGate;
                missionObserver = candidateObserver;
                intact = true;
                published = candidate;
                DebugLogHelper.LogInfo(log, "ATTACK_HERE_MODE_READY method=reference-rva " +
                    "arm=0x90729/20 stop=0x905BA/17 building=0x8FA31/16 wall=0x8FC08/18");
            }
            finally
            {
                if (published == null)
                {
                    candidateObserver?.Dispose();
                    candidate?.Dispose();
                    if (candidateGate != IntPtr.Zero) Marshal.FreeHGlobal(candidateGate);
                    NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
            }
        }

        internal static void SetEnabled(bool enabled)
        {
            lock (ActivationLock)
            {
                if (published != null)
                    Volatile.Write(ref GateValue(), enabled && intact ? 1 : 0);
            }
        }

        private static unsafe ref int GateValue() => ref *(int*)gate;

        private static unsafe bool HasExpectedJump(X64InlineHook hook)
        {
            byte* bytes = (byte*)hook.TargetAddress;
            if (bytes[0] != 0xFF || bytes[1] != 0x25 || *(uint*)(bytes + 2) != 0 ||
                *(ulong*)(bytes + 6) != unchecked((ulong)hook.StubAddress.ToInt64())) return false;
            for (int index = 14; index < hook.DisplacedByteCount; index++)
                if (bytes[index] != 0x90) return false;
            return true;
        }
    }
}
