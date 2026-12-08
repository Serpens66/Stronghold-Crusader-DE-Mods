using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.NativeSites;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;

namespace BugfixesAndQoL.FixesCompatibility
{
    internal static unsafe class FixesOxTetherEntranceCorrection
    {
        private const string Feature = "ox-tether-entrance-v1";
        private const int OriginalSearchRva = 0xBB3D0;
        private const int ExplicitSearchRva = 0xBAD50, ExplicitSearchLength = OriginalSearchRva - ExplicitSearchRva;
        private const int BuildingManagerRva = 0x64CCBB0, BuildingArrayOffset = 0x5C, BuildingStride = 0x32C;
        private const int BuildingTypeOffset = 0xD2, BuildingOwnerOffset = 0xD6, BuildingSlotLimit = 4000;
        private const int KeepDoorTileRva = 0x379AFB0, PlayerStride = 0x583C;
        private const int TileYLookupRva = 0x3AAE2A4, RowOffsetTableRva = 0x402FF2C, RowStride = 12, MapExtent = 800;
        private const int PathBypassTableRva = 0x2E4FE0;
        private static readonly Guid ReviewedFixesModule = new Guid("335354dd-f147-4b9c-947f-477ec936e480");
        private static readonly (int Rva, byte[] Bytes)[] Sites =
        {
            (0xAD365, new byte[] { 0x41,0xB9,1,0,0,0,0x8B,0xD3,0x45,0x8B,0xC1,0x48,0x8B,0xCE,0xE8,0x58,0xE0,0,0 }),
            (0xAD469, new byte[] { 0x45,0x33,0xC9,0x8B,0xD3,0x48,0x8B,0xCE,0x45,0x8D,0x41,1,0xE8,0x56,0xDF,0,0 })
        };
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Entrance(IntPtr manager, int buildingId, int ordinal, int expansion);

        private static byte* image;
        private static byte[] pristineExplicitSearch;
        private static HookTransaction retainedTransaction;
        private static Entrance retainedCallback;
        private static Func<bool> checkHooks;
        private static bool agreed, active;

        internal static void RegisterAgreement() =>
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, Feature, false,
                CheckIntegrity, value => Volatile.Write(ref agreed, value));

        internal static void SetMission(MissionContext mission, bool configured)
        {
            bool multiplayer = mission?.Mode.IsRealMultiplayer == true;
            bool enabled = configured && mission != null && (!multiplayer || Volatile.Read(ref agreed));
            if (enabled && !CheckIntegrity())
            {
                if (multiplayer)
                    SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, Feature, "ox-entrance-hook-changed",
                        "The agreed ox tether entrance fix is unavailable at mission start.");
                enabled = false;
            }
            Volatile.Write(ref active, enabled);
        }

        internal static void Install(CrusaderLibraryLoadContext context, bool referenceHashMatches, ManualLogSource log)
        {
            if (image != null || !referenceHashMatches ||
                !Chainloader.PluginInfos.TryGetValue("fixes", out var fixes) || fixes.Instance == null ||
                fixes.Instance.GetType().Assembly.ManifestModule.ModuleVersionId != ReviewedFixesModule ||
                (!FixesOptionEnabled(fixes, "EnableWorkersKeepPCLDependencyOriginFix") &&
                 !FixesOptionEnabled(fixes, "EnableStuckOxGruntsFix")))
                return;

            HookTransaction candidate = null;
            bool publishing = false;
            var claimed = new List<string>(Sites.Length);
            try
            {
                byte* module = (byte*)context.ModuleHandle;
                var pristine = context.Memory.Slice(ExplicitSearchRva, ExplicitSearchLength);
                if (!new ReadOnlySpan<byte>(module + ExplicitSearchRva, ExplicitSearchLength).SequenceEqual(pristine) ||
                    *(int*)(module + PathBypassTableRva + (ushort)eStructs.STRUCT_OXEN_BASE * sizeof(int)) != 0)
                    throw new InvalidOperationException("The explicit ox entrance search differs from the audited contract.");

                candidate = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region);
                Entrance callback = Search;
                ulong callbackAddress = (ulong)Marshal.GetFunctionPointerForDelegate(callback).ToInt64();
                var handles = new List<HookHandle<X64InlineHook>>(Sites.Length);
                foreach (var site in Sites)
                {
                    if (!context.Memory.Slice(site.Rva, site.Bytes.Length).SequenceEqual(site.Bytes))
                        throw new InvalidOperationException("Unexpected original ox entrance call at 0x" + site.Rva.ToString("X"));
                    string key = Feature + "-" + site.Rva.ToString("X");
                    ulong address = (ulong)module + (uint)site.Rva;
                    Shared.NativePatchGuard.RequireUnpatched(address, site.Bytes.Length, key, Feature);
                    var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, key,
                        site.Rva, site.Bytes.Length, NativeSiteMode.Exclusive);
                    if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);
                    claimed.Add(key);
                    var handle = new HookHandle<X64InlineHook>();
                    handles.Add(handle);
                    candidate.AddInline(handle, HookTarget.FromAddress(address),
                        (asm, original, _) => Emit(asm, original, site.Bytes.Length, (ulong)module + OriginalSearchRva, callbackAddress),
                        hookSize: site.Bytes.Length, name: key);
                }
                image = module;
                pristineExplicitSearch = pristine.ToArray();
                retainedCallback = callback;
                retainedTransaction = candidate;
                publishing = true;
                if (!Shared.NativePatchGuard.Commit(candidate, Feature).IsCompleteSuccess)
                    throw new InvalidOperationException("Could not install both ox entrance sites.");
                Volatile.Write(ref checkHooks, Shared.NativePatchGuard.CaptureIntegrity(handles.Select(h => h.Hook), Feature));
                Shared.DebugLogHelper.LogInfo(log, "Ox tether entrance fix ready at 0xAD365..0xAD378 and 0xAD469..0xAD47A.");
            }
            catch
            {
                if (!publishing)
                {
                    candidate?.Dispose();
                    foreach (string key in claimed) NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, key);
                }
                throw;
            }
        }

        private static bool FixesOptionEnabled(PluginInfo fixes, string name) =>
            fixes.Instance.Config.TryGetEntry<bool>("Pathfinding", name, out var option) && option.Value;

        private static bool CheckIntegrity() =>
            Volatile.Read(ref checkHooks)?.Invoke() == true &&
            new ReadOnlySpan<byte>(image + ExplicitSearchRva, ExplicitSearchLength).SequenceEqual(pristineExplicitSearch);

        internal static void Emit(Assembler asm, ReadOnlySpan<Instruction> original, int displaced, ulong target, ulong replacement)
        {
            if (original.IsEmpty || original[original.Length - 1].FlowControl != FlowControl.Call ||
                original[original.Length - 1].NearBranchTarget != target ||
                original[original.Length - 1].NextIP - original[0].IP != (uint)displaced)
                throw new InvalidOperationException("Expected ox entrance call at the end of the displaced instructions.");
            for (int i = 0; i < original.Length - 1; i++) asm.AddInstruction(original[i]);
            asm.AddUnrestrictedCall(replacement);
        }

        private static int Search(IntPtr manager, int buildingId, int ordinal, int expansion)
        {
            var original = (delegate* unmanaged[Cdecl]<IntPtr, int, int, int, int>)(image + OriginalSearchRva);
            if (!Volatile.Read(ref active) ||
                !TryGetStockOrigin(manager, buildingId, out int x, out int y))
                return original(manager, buildingId, ordinal, expansion);
            var explicitSearch = (delegate* unmanaged[Cdecl]<IntPtr, int, int, int, int, int, int>)(image + ExplicitSearchRva);
            return explicitSearch(manager, buildingId, ordinal, expansion, x, y);
        }

        private static bool TryGetStockOrigin(IntPtr manager, int buildingId, out int x, out int y)
        {
            x = y = 0;
            if ((byte*)manager != image + BuildingManagerRva || buildingId < 1 || buildingId >= BuildingSlotLimit)
                return false;
            byte* building = (byte*)manager + BuildingArrayOffset + buildingId * BuildingStride;
            if (*(ushort*)(building + BuildingTypeOffset) != (ushort)eStructs.STRUCT_OXEN_BASE)
                return false;
            int owner = *(ushort*)(building + BuildingOwnerOffset);
            if (owner < 1 || owner > 8)
                return false;
            uint packed = *(uint*)(image + KeepDoorTileRva + owner * PlayerStride);
            if (packed >= GameTileManagerView.NativePackedTileCapacity)
                return false;
            y = *(short*)(image + TileYLookupRva + packed * sizeof(short));
            if ((uint)y >= MapExtent)
                return false;
            x = (int)packed - *(int*)(image + RowOffsetTableRva + y * RowStride);
            return (uint)x < MapExtent;
        }
    }
}
