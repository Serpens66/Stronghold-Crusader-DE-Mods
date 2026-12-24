using System;
using System.Runtime.InteropServices;
using APIShared.NativeSites;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Backends.NativeX64;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API.LowLevel;
using Shared;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL
{
    internal sealed unsafe class AiEngagePhaseSixNative
    {
        internal const string Feature = "ai-engage-phase-six";
        private const string ImageHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int Producer = 0x30E90, Cache = 0x30F0C, Reselect = 0x30F22;
        private const int RankedFilter = 0x2C673, RankedSkip = 0x2C6E2, RankedReturn = 0x30F63;
        private const int DistanceFilter = 0x2C7A0, DistanceSkip = 0x2C868, DistanceReturn = 0x30F7F;
        // The native building table addresses one-based IDs. Bit zero stays clear.
        internal const int BuildingIdLimit = 4001;
        internal const int ScopeWords = 1 + (BuildingIdLimit + 31) / 32;
        private const int RejectCacheOffset = 0, BuildingBitsOffset = sizeof(uint);
        private static readonly byte[] ProducerBytes = { 0x48, 0x89, 0x6C, 0x24, 0x10, 0x48, 0x89, 0x74, 0x24, 0x18 };
        private static readonly byte[] CacheBytes =
        {
            0x66, 0x42, 0x83, 0xBC, 0x31, 0xCA, 0xCE, 0x4C, 0x06, 0x00, 0x75, 0x0A, 0xB8, 0x01, 0x00, 0x00, 0x00
        };
        private static readonly byte[] RankedBytes =
        {
            0x4C, 0x0F, 0xBF, 0x16, 0x45, 0x85, 0xD2, 0x74, 0x66, 0x33, 0xC0, 0x45, 0x85, 0xC9
        };
        private static readonly byte[] DistanceBytes =
        {
            0x49, 0x0F, 0xBF, 0x2C, 0x24, 0x85, 0xED, 0x0F, 0x84, 0xBB, 0x00, 0x00, 0x00,
            0x4C, 0x63, 0xA4, 0x24, 0x90, 0x00, 0x00, 0x00
        };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate int SelectBuilding(IntPtr manager, int tribe, int storage, int leader, int aicIndex);

        private static HookTransaction retainedFilters;
        private IntPtr scopeSlot;
        internal Func<bool> Integrity { get; private set; }
        internal SelectBuilding Original { get; private set; }
        internal IntPtr Scope
        {
            get => Marshal.ReadIntPtr(scopeSlot);
            set => Marshal.WriteIntPtr(scopeSlot, value);
        }

        internal void Install(CrusaderLibraryLoadContext context, SelectBuilding callback)
        {
            if (context == null || context.ModuleHandle == IntPtr.Zero ||
                !string.Equals(DebugLogHelper.InstalledNativeSha256(), ImageHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Requires the audited CrusaderDE.dll image.");
            ulong image = unchecked((ulong)context.ModuleHandle.ToInt64());
            var sites = new[]
            {
                (Producer, ProducerBytes, "phase-six selector"),
                (Cache, CacheBytes, "cached building"),
                (RankedFilter, RankedBytes, "ranked candidate"),
                (DistanceFilter, DistanceBytes, "distance candidate")
            };
            var spans = new NativeSiteSpan[sites.Length];
            for (int i = 0; i < sites.Length; i++)
            {
                (int rva, byte[] bytes, string name) = sites[i];
                RequireReference(context.Memory, rva, bytes);
                NativePatchGuard.RequireUnpatched(image + (ulong)rva, bytes.Length, name, Feature);
                spans[i] = new NativeSiteSpan(rva, bytes.Length, NativeSiteMode.Exclusive);
            }
            RequireReference(context.Memory, RankedReturn - 5, new byte[] { 0xE8, 0xBD, 0xB6, 0xFF, 0xFF });
            RequireReference(context.Memory, DistanceReturn - 5, new byte[] { 0xE8, 0x91, 0xB7, 0xFF, 0xFF });
            var registration = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Feature, spans);
            if (!registration.Succeeded) throw new InvalidOperationException(registration.Reason);

            HookTransaction filters = null;
            NativeDetour<SelectBuilding> producer = null;
            bool filtersPublished = false;
            try
            {
                scopeSlot = Marshal.AllocHGlobal(IntPtr.Size);
                Scope = IntPtr.Zero;
                ulong slot = unchecked((ulong)scopeSlot.ToInt64());
                filters = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region, installOnCommit: false);
                var cache = new HookHandle<X64InlineHook>();
                var ranked = new HookHandle<X64InlineHook>();
                var distance = new HookHandle<X64InlineHook>();
                filters.AddInline(cache, HookTarget.FromAddress(image + Cache),
                    (assembler, code, resume) => EmitCache(assembler, code, resume, image, slot),
                    hookSize: CacheBytes.Length, name: "EngageCachedBuilding");
                filters.AddInline(ranked, HookTarget.FromAddress(image + RankedFilter),
                    (assembler, code, resume) => EmitRanked(assembler, code, resume, image, slot),
                    hookSize: RankedBytes.Length, name: "EngageRankedCandidate");
                filters.AddInline(distance, HookTarget.FromAddress(image + DistanceFilter),
                    (assembler, code, resume) => EmitDistance(assembler, code, resume, image, slot),
                    hookSize: DistanceBytes.Length, name: "EngageDistanceCandidate");
                var result = filters.Commit();
                if (!result.IsCompleteSuccess)
                    throw new InvalidOperationException("Engage filter preparation failed: " + result);
                var hooks = new IHook[]
                {
                    Prepared(cache, image + Cache, CacheBytes.Length),
                    Prepared(ranked, image + RankedFilter, RankedBytes.Length),
                    Prepared(distance, image + DistanceFilter, DistanceBytes.Length),
                    producer = AuditedEntryDetour.Prepare(context.Memory, image, Producer, ProducerBytes, callback, Feature)
                };

                // Partial publication can only leave dormant filters. A non-null scope
                // is enabled by the runtime once all four spans are verified.
                foreach (var hook in hooks) NativePatchGuard.RequireUnpatched(hook, Feature);
                Original = producer.Original;
                retainedFilters = filters;
                filtersPublished = true;
                for (int i = 0; i < hooks.Length - 1; i++)
                {
                    var filter = (X64InlineHook)hooks[i];
                    filter.Enable();
                    VerifyPublished(filter);
                    NativePatchGuard.Watch(filter, Feature);
                }
                AuditedEntryDetour.Publish(producer, callback, Feature);
                Integrity = NativePatchGuard.CaptureIntegrity(hooks, Feature);
            }
            catch
            {
                if (!AuditedEntryDetour.WasPublished(producer)) producer?.Dispose();
                if (!filtersPublished)
                {
                    filters?.Dispose();
                    if (scopeSlot != IntPtr.Zero) Marshal.FreeHGlobal(scopeSlot);
                    scopeSlot = IntPtr.Zero;
                    NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Feature);
                }
                throw;
            }
        }

        internal static void Reject(uint* scope, int id, bool isCached)
        {
            if (isCached) scope[0] = 1;
            scope[1 + (id >> 5)] |= 1u << (id & 31);
        }

        private static void EmitCache(Assembler a, ReadOnlySpan<Instruction> original, ulong resume, ulong image, ulong slot)
        {
            if (resume != image + Cache + (uint)CacheBytes.Length ||
                original.Length != 3 || original[1].NearBranchTarget != image + Reselect)
                throw new InvalidOperationException("Engage cached-building branch differs.");
            Label select = a.CreateLabel();
            Label keep = a.CreateLabel();
            Label reject = a.CreateLabel();
            a.AddInstruction(original[0]);
            a.jne(select); // Vanilla invalidation on fire.
            a.pushfq();
            a.push(rax);
            a.mov(rax, slot);
            a.mov(rax, __qword_ptr[rax]);
            a.test(rax, rax);
            a.je(keep);
            a.cmp(__dword_ptr[rax + RejectCacheOffset], 0);
            a.jne(reject);
            a.Label(ref keep);
            a.pop(rax);
            a.popfq();
            a.AddInstruction(original[2]);
            a.AddUnrestrictedJmp(resume);
            a.Label(ref reject);
            a.pop(rax);
            a.popfq();
            a.Label(ref select);
            a.AddUnrestrictedJmp(image + Reselect);
        }

        private static void EmitRanked(Assembler a, ReadOnlySpan<Instruction> original, ulong resume, ulong image, ulong slot)
        {
            if (resume != image + RankedFilter + (uint)RankedBytes.Length ||
                original.Length != 5 || original[2].NearBranchTarget != image + RankedSkip)
                throw new InvalidOperationException("Engage ranked-candidate branch differs.");
            Label skip = a.CreateLabel();
            a.AddInstruction(original[0]);
            a.AddInstruction(original[1]);
            a.je(skip);
            EmitCandidateGate(a, r10d, 0x08, image + RankedReturn, slot, skip);
            a.AddInstruction(original[3]);
            a.AddInstruction(original[4]);
            a.AddUnrestrictedJmp(resume);
            a.Label(ref skip);
            a.AddUnrestrictedJmp(image + RankedSkip);
        }

        private static void EmitDistance(Assembler a, ReadOnlySpan<Instruction> original, ulong resume, ulong image, ulong slot)
        {
            if (resume != image + DistanceFilter + (uint)DistanceBytes.Length ||
                original.Length != 4 || original[2].NearBranchTarget != image + DistanceSkip)
                throw new InvalidOperationException("Engage distance-candidate branch differs.");
            Label skip = a.CreateLabel();
            a.AddInstruction(original[0]);
            a.AddInstruction(original[1]);
            a.je(skip);
            EmitCandidateGate(a, ebp, 0x78, image + DistanceReturn, slot, skip);
            a.AddInstruction(original[3]);
            a.AddUnrestrictedJmp(resume);
            a.Label(ref skip);
            a.AddUnrestrictedJmp(image + DistanceSkip);
        }

        private static void EmitCandidateGate(Assembler a, AssemblerRegister32 building, int returnOffset,
            ulong producerReturn, ulong slot, Label skip)
        {
            Label allow = a.CreateLabel();
            Label reject = a.CreateLabel();
            a.pushfq();
            a.push(rax);
            a.mov(rax, slot);
            a.mov(rax, __qword_ptr[rax]);
            a.test(rax, rax);
            a.je(allow);
            a.mov(rax, producerReturn);
            a.cmp(__qword_ptr[rsp + returnOffset + 2 * sizeof(long)], rax);
            a.jne(allow);
            a.cmp(building, BuildingIdLimit);
            a.jae(allow);
            a.mov(rax, slot);
            a.mov(rax, __qword_ptr[rax]);
            a.bt(__dword_ptr[rax + BuildingBitsOffset], building);
            a.jb(reject);
            a.Label(ref allow);
            a.pop(rax);
            a.popfq();
            // Bind a local continuation so Allow cannot fall into the Reject path.
            Label accepted = a.CreateLabel();
            a.jmp(accepted);
            a.Label(ref reject);
            a.pop(rax);
            a.popfq();
            a.jmp(skip);
            a.Label(ref accepted);
        }

        private static X64InlineHook Prepared(HookHandle<X64InlineHook> handle, ulong address, int length)
        {
            var hook = handle.Hook;
            if (!handle.Success || hook == null || hook.IsInstalled || hook.TargetAddress != address ||
                hook.DisplacedByteCount != length || hook.StubAddress == IntPtr.Zero)
                throw new InvalidOperationException($"Prepared RedBird span at 0x{address:X} differs from {length} audited bytes.");
            return hook;
        }

        private static void VerifyPublished(X64InlineHook hook)
        {
            byte* site = (byte*)hook.TargetAddress;
            if (!hook.IsInstalled || site[0] != 0xFF || site[1] != 0x25 || *(int*)(site + 2) != 0 ||
                *(long*)(site + 6) != hook.StubAddress.ToInt64())
                throw new InvalidOperationException(hook.Name + " did not publish its audited indirect jump.");
            for (int i = 14; i < hook.DisplacedByteCount; i++)
                if (site[i] != 0x90) throw new InvalidOperationException(hook.Name + " has unexpected padding.");
        }

        private static void RequireReference(ReadOnlySpan<byte> image, int rva, byte[] bytes)
        {
            if (!image.Slice(rva, bytes.Length).SequenceEqual(bytes))
                throw new InvalidOperationException($"Reference bytes differ at RVA 0x{rva:X}.");
        }
    }
}
