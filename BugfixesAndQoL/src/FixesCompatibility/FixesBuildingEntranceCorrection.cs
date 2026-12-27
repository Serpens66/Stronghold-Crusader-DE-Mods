using System;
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
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL.FixesCompatibility
{
    internal static unsafe class FixesBuildingEntranceCorrection
    {
        private const string Feature = "building-entrance-fixes-v2";
        private const int ExplicitSearchRva = 0xBAD50, ExplicitSearchLength = 0xBB3D0 - ExplicitSearchRva;
        private const int PrologueRva = 0xBB3DF, PassThrough = -1;
        private const int BuildingManagerRva = 0x64CCBB0, BuildingArrayOffset = 0x5C, BuildingStride = 0x32C;
        private const int BuildingTypeOffset = 0xD2, BuildingOwnerOffset = 0xD6, BuildingSlotLimit = 4000;
        private const int KeepDoorTileRva = 0x379AFB0, PlayerStride = 0x583C;
        private const int TileYLookupRva = 0x3AAE2A4, RowOffsetTableRva = 0x402FF2C, RowStride = 12, MapExtent = 800;
        private const int EmploymentRolesRva = 0x2E4E20, PathBypassTableRva = 0x2E4FE0;
        private const int AuditedTypeCount = (int)eStructs.STRUCT_WATERPOT + 1;
        private static readonly byte[] Prologue = { 0x53,0x55,0x56,0x57,0x41,0x54,0x41,0x55,0x41,0x56,0x41,0x57,0x48,0x83,0xEC,0x78 };
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Entrance(IntPtr manager, int buildingId, int ordinal, int expansion);

        private static byte* image;
        private static byte[] pristineExplicitSearch, pristineEmploymentRoles, pristinePathBypass;
        private static bool[] supportedTypes;
        private static IntPtr activation;
        private static HookTransaction retainedTransaction;
        private static Entrance retainedCallback;
        private static Func<bool> checkHooks;
        private static bool agreed;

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
                    SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, Feature, "building-entrance-hook-changed",
                        "The agreed building entrance correction is unavailable at mission start.");
                enabled = false;
            }
            if (activation != IntPtr.Zero)
                Volatile.Write(ref *(int*)activation, enabled ? 1 : 0);
        }

        internal static void Install(CrusaderLibraryLoadContext context, bool referenceHashMatches, ManualLogSource log)
        {
            if (image != null || !Chainloader.PluginInfos.TryGetValue("fixes", out var fixes) || fixes.Instance == null)
                return;
            bool workers = FixesOptionEnabled(fixes, log, "EnableWorkersKeepPCLDependencyOriginFix");
            bool oxen = FixesOptionEnabled(fixes, log, "EnableStuckOxGruntsFix");
            if (!workers && !oxen) return;
            if (!referenceHashMatches)
            {
                Shared.DebugLogHelper.LogError(log, $"Fixes {fixes.Metadata.Version}: building entrance correction disabled, unverified game image.");
                return;
            }
            try { FixesHookContract.Entrances(fixes.Instance.GetType().Assembly, workers, oxen); }
            catch (Exception mismatch)
            {
                Shared.DebugLogHelper.LogWarning(log, $"Fixes {fixes.Metadata.Version}: building entrance correction skipped. {mismatch.Message}");
                return;
            }

            HookTransaction candidate = null;
            bool publishing = false;
            bool claimed = false;
            IntPtr activationCandidate = IntPtr.Zero;
            try
            {
                byte* module = (byte*)context.ModuleHandle;
                var pristine = context.Memory.Slice(ExplicitSearchRva, ExplicitSearchLength).ToArray();
                var roles = context.Memory.Slice(EmploymentRolesRva, AuditedTypeCount * sizeof(int)).ToArray();
                var bypass = context.Memory.Slice(PathBypassTableRva, AuditedTypeCount * sizeof(int)).ToArray();
                if (!Matches(module, ExplicitSearchRva, pristine) || !Matches(module, EmploymentRolesRva, roles) ||
                    !Matches(module, PathBypassTableRva, bypass) ||
                    !context.Memory.Slice(PrologueRva, Prologue.Length).SequenceEqual(Prologue))
                    throw new InvalidOperationException("The building entrance search differs from the audited contract.");
                var types = new bool[AuditedTypeCount];
                for (int type = 1; type < types.Length; type++)
                {
                    int row = type * sizeof(int);
                    types[type] = BitConverter.ToInt32(roles, row) > 0;
                    if (types[type] && BitConverter.ToInt32(bypass, row) != 0)
                        throw new InvalidOperationException("Explicit building entrance search cannot preserve the bypass for type " + type);
                }

                ulong address = (ulong)module + PrologueRva;
                Shared.NativePatchGuard.RequireUnpatched(address, Prologue.Length, Feature, Feature);
                var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature,
                    PrologueRva, Prologue.Length, NativeSiteMode.Exclusive);
                if (!claim.Succeeded) throw new InvalidOperationException(claim.Reason);
                claimed = true;
                activationCandidate = Marshal.AllocHGlobal(sizeof(int));
                *(int*)activationCandidate = 0;
                candidate = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region);
                Entrance callback = Search;
                ulong callbackAddress = (ulong)Marshal.GetFunctionPointerForDelegate(callback).ToInt64();
                ulong activationAddress = (ulong)activationCandidate.ToInt64();
                var handle = new HookHandle<X64InlineHook>();
                candidate.AddInline(handle, HookTarget.FromAddress(address),
                    (asm, original, _) => Emit(asm, original, activationAddress, callbackAddress),
                    hookSize: Prologue.Length, name: Feature);
                image = module;
                pristineExplicitSearch = pristine;
                pristineEmploymentRoles = roles;
                pristinePathBypass = bypass;
                supportedTypes = types;
                activation = activationCandidate;
                retainedCallback = callback;
                retainedTransaction = candidate;
                publishing = true;
                if (!Shared.NativePatchGuard.Commit(candidate, Feature).IsCompleteSuccess)
                    throw new InvalidOperationException("Could not install the building entrance correction.");
                Volatile.Write(ref checkHooks, Shared.NativePatchGuard.CaptureIntegrity(new[] { handle.Hook }, Feature));
                Shared.DebugLogHelper.LogInfo(log, "Fixes building entrance correction ready at 0xBB3DF..0xBB3EF.");
            }
            catch
            {
                if (!publishing)
                {
                    candidate?.Dispose();
                    if (activationCandidate != IntPtr.Zero) Marshal.FreeHGlobal(activationCandidate);
                    if (claimed) NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
                throw;
            }
        }

        private static bool FixesOptionEnabled(PluginInfo fixes, ManualLogSource log, string name)
        {
            if (fixes.Instance.Config.TryGetEntry<bool>("Pathfinding", name, out var option)) return option.Value;
            Shared.DebugLogHelper.LogWarning(log, $"Fixes {fixes.Metadata.Version}: building entrance correction skipped for missing Pathfinding.{name}.");
            return false;
        }

        private static bool CheckIntegrity() =>
            Volatile.Read(ref checkHooks)?.Invoke() == true &&
            Matches(image, ExplicitSearchRva, pristineExplicitSearch) &&
            Matches(image, EmploymentRolesRva, pristineEmploymentRoles) &&
            Matches(image, PathBypassTableRva, pristinePathBypass);

        private static bool Matches(byte* module, int rva, byte[] expected) =>
            new ReadOnlySpan<byte>(module + rva, expected.Length).SequenceEqual(expected);

        internal static void Emit(Assembler asm, ReadOnlySpan<Instruction> original, ulong enabled, ulong replacement)
        {
            if (original.IsEmpty || original[original.Length - 1].NextIP - original[0].IP != (uint)Prologue.Length)
                throw new InvalidOperationException("Expected the complete building entrance prologue.");
            var inactive = asm.CreateLabel();
            var restore = asm.CreateLabel();
            var vanilla = asm.CreateLabel();
            // Only the argument home stores have executed. RSP still points to the caller's return address.
            asm.pushfq();
            asm.push(rax);
            asm.mov(rax, enabled);
            asm.cmp(__dword_ptr[rax], 0);
            asm.je(inactive);
            asm.pop(rax);
            asm.sub(rsp, 0x60);
            asm.mov(__qword_ptr[rsp + 0x20], rcx);
            asm.mov(__qword_ptr[rsp + 0x28], rdx);
            asm.mov(__qword_ptr[rsp + 0x30], r8);
            asm.mov(__qword_ptr[rsp + 0x38], r9);
            asm.mov(__qword_ptr[rsp + 0x40], rax);
            asm.mov(__qword_ptr[rsp + 0x48], r10);
            asm.mov(__qword_ptr[rsp + 0x50], r11);
            asm.AddUnrestrictedCall(replacement);
            asm.cmp(eax, PassThrough);
            asm.je(restore);
            asm.add(rsp, 0x60);
            asm.popfq();
            asm.ret();

            asm.Label(ref restore);
            asm.mov(rcx, __qword_ptr[rsp + 0x20]);
            asm.mov(rdx, __qword_ptr[rsp + 0x28]);
            asm.mov(r8, __qword_ptr[rsp + 0x30]);
            asm.mov(r9, __qword_ptr[rsp + 0x38]);
            asm.mov(rax, __qword_ptr[rsp + 0x40]);
            asm.mov(r10, __qword_ptr[rsp + 0x48]);
            asm.mov(r11, __qword_ptr[rsp + 0x50]);
            asm.add(rsp, 0x60);
            asm.popfq();
            asm.jmp(vanilla);

            asm.Label(ref inactive);
            asm.pop(rax);
            asm.popfq();
            asm.Label(ref vanilla);
            foreach (var instruction in original) asm.AddInstruction(instruction);
        }

        private static int Search(IntPtr manager, int buildingId, int ordinal, int expansion)
        {
            if (!TryGetStockOrigin(manager, buildingId, out int x, out int y))
                return PassThrough;
            var explicitSearch = (delegate* unmanaged[Cdecl]<IntPtr, int, int, int, int, int, int>)(image + ExplicitSearchRva);
            return explicitSearch(manager, buildingId, ordinal, expansion, x, y);
        }

        private static bool TryGetStockOrigin(IntPtr manager, int buildingId, out int x, out int y)
        {
            x = y = 0;
            if ((byte*)manager != image + BuildingManagerRva || buildingId < 1 || buildingId >= BuildingSlotLimit)
                return false;
            byte* building = (byte*)manager + BuildingArrayOffset + buildingId * BuildingStride;
            int type = *(ushort*)(building + BuildingTypeOffset);
            if (type >= supportedTypes.Length || !supportedTypes[type])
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
