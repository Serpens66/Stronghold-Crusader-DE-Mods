using System;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared.NativeSites;
using BepInEx.Logging;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API.LowLevel;

namespace BugfixesAndQoL.Multiplayer
{
    internal static unsafe class MultiplayerAutosavePausePatch
    {
        private const string Feature = "Multiplayer autosave deferral";
        private const int Rva = 0x1F76D;
        private const int ReturnRva = 0x1F7D0;
        private const int GamePausedRva = 0x366A0F8;
        private static HookTransaction published;
        private static IntPtr activeFlag;

        internal static void SetEnabled(bool enabled)
        {
            if (activeFlag != IntPtr.Zero)
                Volatile.Write(ref *(int*)activeFlag, enabled ? 1 : 0);
        }

        internal static void Install(CrusaderLibraryLoadContext context, bool referenceHashMatches, ManualLogSource log,
            bool enabled)
        {
            if (published != null) return;
            if (!referenceHashMatches || !context.Memory.Slice(Rva, MultiplayerAutosavePauseCode.Original.Length).SequenceEqual(MultiplayerAutosavePauseCode.Original))
                throw new InvalidOperationException("The multiplayer autosave scheduler differs from the audited native layout.");

            ulong module = unchecked((ulong)context.ModuleHandle.ToInt64());
            ulong address = module + Rva;
            Shared.NativePatchGuard.RequireUnpatched(address, MultiplayerAutosavePauseCode.Original.Length, Feature, Feature);
            var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature,
                Rva, MultiplayerAutosavePauseCode.Original.Length, NativeSiteMode.Exclusive);
            if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);

            HookTransaction candidate = null;
            IntPtr flag = IntPtr.Zero;
            try
            {
                flag = Marshal.AllocHGlobal(sizeof(int));
                Marshal.WriteInt32(flag, 0);
                ulong state = unchecked((ulong)flag.ToInt64());
                candidate = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region);
                var handle = new HookHandle<X64InlineHook>();
                candidate.AddInline(handle, HookTarget.FromAddress(address), (asm, instructions, _) =>
                    MultiplayerAutosavePauseCode.Emit(asm, instructions, state, module + GamePausedRva, module + ReturnRva),
                    hookSize: MultiplayerAutosavePauseCode.Original.Length, name: Feature);
                var result = candidate.Commit();
                var hook = handle.Hook;
                if (!result.IsCompleteSuccess || !handle.Success || hook == null || hook.IsInstalled ||
                    hook.TargetAddress != address || hook.DisplacedByteCount != MultiplayerAutosavePauseCode.Original.Length ||
                    hook.StubAddress == IntPtr.Zero)
                    throw new InvalidOperationException("The prepared autosave hook span differs from the audited instructions.");

                Shared.NativePatchGuard.RequireUnpatched(hook, Feature);
                published = candidate;
                hook.Enable();
                var site = context.ModuleHandle + Rva;
                if (!hook.IsInstalled || Marshal.ReadByte(site) != 0xFF || Marshal.ReadByte(site, 1) != 0x25 ||
                    Marshal.ReadInt32(site, 2) != 0 || Marshal.ReadIntPtr(site, 6) != hook.StubAddress)
                    throw new InvalidOperationException("The published autosave hook jump differs from the audited backend.");
                Shared.NativePatchGuard.Watch(hook, Feature);
                activeFlag = flag;
                SetEnabled(enabled);
                Shared.DebugLogHelper.LogInfo(log,
                    "MP_AUTOSAVE_DEFERRAL_READY method=reference-rva span=[0x1F76D,0x1F780) instructions=6+7+6");
            }
            catch
            {
                if (published == null)
                {
                    candidate?.Dispose();
                    if (flag != IntPtr.Zero) Marshal.FreeHGlobal(flag);
                    NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
                throw;
            }
        }
    }
}
