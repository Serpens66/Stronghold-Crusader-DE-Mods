using APIShared.NativeSites;
using BepInEx.Logging;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using static Iced.Intel.AssemblerRegisters;

namespace BugfixesAndQoL
{
    internal sealed unsafe class AiOutpostDefenseTargetFix
    {
        internal const string Agreement = "outpost-defense-v1";
        private const string Site = "AI.OutpostDefense";
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        // 0x30620: sole call of the defense search. Leave its dispatch and all other callers intact.
        private const int HookRva = 0x307B5, ContinueRva = 0x307D2, SelectorRva = 0xF09A0, ReachableRva = 0x3E650;
        private static readonly byte[] Original = { 0x48, 0x8D, 0x8C, 0x24, 0xA0, 0x00, 0x00, 0x00, 0x48, 0x89, 0x4C, 0x24, 0x28, 0x48, 0x8D, 0x0D, 0x97, 0xCE, 0x07, 0x06, 0x89, 0x44, 0x24, 0x20, 0xE8, 0xCE, 0x01, 0x0C, 0x00 };
        private static readonly byte[] SelectorEntry = { 0x48, 0x89, 0x5C, 0x24, 0x10, 0x55, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55, 0x41, 0x56, 0x41, 0x57 };
        private static readonly byte[] ReachableEntry = { 0x40, 0x53, 0x48, 0x83, 0xEC, 0x30, 0x4C, 0x8D, 0x15, 0xA3, 0x19, 0xFC, 0xFF, 0x48, 0x63, 0xC2 };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int DefenseCallback(int tribe, int target, byte* frame);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate byte Reachable(IntPtr manager, int tribe, int tile);

        private readonly ManualLogSource log;
        private readonly DefenseCallback callback;
        private readonly HookHandle<X64InlineHook> handle = new HookHandle<X64InlineHook>();
        private HookTransaction transaction;
        private Reachable reachable;
        private byte[] installed;
        private IntPtr image, demand;
        private bool published;
        private int callbackFailed, firstDefense;

        internal AiOutpostDefenseTargetFix(ManualLogSource log)
        {
            this.log = log;
            callback = SelectDefense;
        }

        internal void Install(CrusaderLibraryLoadContext context, bool referenceHashMatches, bool enabled)
        {
            if (context == null || context.ModuleHandle == IntPtr.Zero ||
                !referenceHashMatches || Shared.DebugLogHelper.CurrentNativeSha256 != NativeHash)
                throw new InvalidOperationException("Unknown Outpost defense native layout.");

            if (sizeof(GameTribe) != AiOutpostRetargetNative.TribeStride || sizeof(GameBuilding) != 812 ||
                sizeof(GameUnit) != AiOutpostRetargetNative.UnitStride)
                throw new InvalidOperationException("Outpost defense layout mismatch.");
            image = context.ModuleHandle;
            var resolution = Shared.NativePatternResolver.ResolveUnique(context.Memory,
                BitConverter.ToString(Original).Replace('-', ' '), HookRva, true, Site, log);
            if (resolution.Rva != HookRva ||
                !context.Memory.Slice(ContinueRva, 5).SequenceEqual(new byte[] { 0x84, 0xC0, 0x74, 0x70, 0x49 }))
                throw new InvalidOperationException("Outpost defense continuation differs from its audited block.");
            VerifyCode(context, HookRva, Original);
            VerifyCode(context, SelectorRva, SelectorEntry);
            VerifyCode(context, ReachableRva, ReachableEntry);
            reachable = Marshal.GetDelegateForFunctionPointer<Reachable>(image + ReachableRva);

            string originalHash;
            using (var sha = SHA256.Create())
                originalHash = BitConverter.ToString(sha.ComputeHash(Original)).Replace("-", "");
            var claim = NativeSiteRegistry.Register(BugfixesAndQoLPlugin.PluginGuid, Site, new[] {
                new NativeSiteSpan(HookRva, Original.Length, NativeSiteMode.Exclusive, originalHash),
                new NativeSiteSpan(SelectorRva, SelectorEntry.Length, NativeSiteMode.Observe),
                new NativeSiteSpan(ReachableRva, ReachableEntry.Length, NativeSiteMode.Observe)
            });
            if (!claim.Succeeded)
                throw new InvalidOperationException("Outpost defense native site refused: " + claim.Reason);

            try
            {
                demand = Marshal.AllocHGlobal(1);
                Marshal.WriteByte(demand, 0);
                ulong target = Address(image + HookRva);
                ulong callbackAddress = Address(Marshal.GetFunctionPointerForDelegate(callback));
                transaction = BugfixesHookInfrastructure.CreateOwnedTransaction(context.Region);
                transaction.AddInline(handle, HookTarget.FromAddress(target),
                    (assembler, displaced, continuation) =>
                    {
                        if (continuation != Address(image + ContinueRva))
                            throw new InvalidOperationException("Unexpected Outpost hook continuation.");
                        // Original Win64 call frame, aligned with shadow space. After the call only AL
                        // is live among volatile registers. Use the same outgoing area for the fallback.
                        if (displaced.Length != 5 || displaced[4].NearBranch64 != Address(image + SelectorRva))
                            throw new InvalidOperationException("Unexpected defense search call.");
                        assembler.lea(rcx, __[rsp + 0xA0]);
                        assembler.mov(__qword_ptr[rsp + 0x28], rcx);
                        assembler.mov(rcx, Address(image + PathManager));
                        assembler.mov(__dword_ptr[rsp + 0x20], eax);
                        assembler.mov(r11, Address(image + SelectorRva));
                        assembler.call(r11);
                        var done = assembler.CreateLabel();
                        assembler.test(al, al);
                        assembler.jne(done);
                        assembler.mov(r11, Address(demand));
                        assembler.cmp(__byte_ptr[r11], 0);
                        assembler.je(done);
                        assembler.mov(ecx, esi);
                        assembler.mov(edx, ebp);
                        assembler.mov(r8, rsp);
                        assembler.mov(r11, callbackAddress);
                        assembler.call(r11);
                        assembler.Label(ref done);
                        assembler.nop();
                    }, hookSize: Original.Length);
                VerifyCode(context, HookRva, Original);
                var result = Shared.NativePatchGuard.Commit(transaction, "AI outpost defense fix");
                if (!result.IsCompleteSuccess || !handle.Success || !handle.IsInstalled ||
                    handle.ResolvedAddress != target || handle.Require().DisplacedByteCount != Original.Length)
                    throw new InvalidOperationException("Outpost defense hook commit failed: " + result);

                var patch = new byte[Original.Length];
                patch[0] = 0xFF;
                patch[1] = 0x25;
                Array.Copy(BitConverter.GetBytes(Address(handle.Require().StubAddress)), 0, patch, 6, 8);
                for (int i = 14; i < patch.Length; i++) patch[i] = 0x90;
                if (!LiveMatches(HookRva, patch))
                    throw new InvalidOperationException("Outpost defense RedBird patch differs.");

                installed = patch;
                published = true;
                SetEnabled(enabled);
            }
            catch
            {
                // Only unpublished hooks are rolled back. If rollback fails, keep the
                // demand byte, delegate and claim alive with demand still disabled.
                transaction?.Dispose();
                if (LiveMatches(HookRva, Original))
                {
                    NativeSiteRegistry.Unregister(BugfixesAndQoLPlugin.PluginGuid, Site);
                    if (demand != IntPtr.Zero) Marshal.FreeHGlobal(demand);
                    demand = IntPtr.Zero;
                }
                throw;
            }
            Shared.DebugLogHelper.LogInfo(log, $"AI_OUTPOST_DEFENSE_READY: method={resolution.Method}, rva=0x{HookRva:X}, " +
                $"continuation=0x{ContinueRva:X}, span={Original.Length}, selector=0x{SelectorRva:X}, enabled={enabled}.");
        }

        internal void SetEnabled(bool enabled)
        {
            if (published)
                Volatile.Write(ref *(byte*)demand, enabled && Volatile.Read(ref callbackFailed) == 0 ? (byte)1 : (byte)0);
        }

        internal bool CheckIntegrity() => published && callbackFailed == 0 && LiveMatches(HookRva, installed)
            && LiveMatches(SelectorRva, SelectorEntry) && LiveMatches(ReachableRva, ReachableEntry);

        private const int PathManager = 0x60AD660, Regions = 0x50EC690, Flags = 0x48F71B0, Owners = 0x4E79D90;
        private const int Valid = 0x3A11EA4, Rows = 0x402FF2C, Width = 800, Tiles = 320800;
        private const int PlayerManager = 0x366C210, CandidateCount = 0x3A5B44, CandidateList = 0x3A381C;
        private const int MaxCandidates = 500, KeepDoor = 0x379AFA8, SearchRadius = 64;
        private const int WallMask = 0x102, Wall = 0x100;
        private byte* Base => (byte*)image;

        private int Tile(int x, int y)
        {
            if ((uint)x >= Width || (uint)y >= Width || Base[Valid + y * Width + x] == 0) return 0;
            int id = *(int*)(Base + Rows + y * 12) + x;
            return (uint)id < Tiles ? id : 0;
        }
        private int Region(int id) => id == 0 ? 0 : ((short*)(Base + Regions))[id];
        private bool IsWall(int id) => id != 0 && (((int*)(Base + Flags))[id] & WallMask) == Wall;
        private int Owner(int id) => (Base[Owners + id] & 7) + 1;

        // Only intervene if every listed building is demonstrably inside the same enclosure.
        // Look at its whole perimeter, including the corners. Never draw from the gameplay RNG.
        private bool AllInside(int target, int inside)
        {
            byte* players = Base + PlayerManager;
            int count = ((int*)(players + CandidateCount))[target];
            if ((uint)count > MaxCandidates) return false;
            var ids = (short*)(players + CandidateList) + target * MaxCandidates;
            for (int i = 0; i < count; ++i)
            {
                if (!APIShared.BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, ids[i], out GameBuilding* b, out _) ||
                    b == null || b->r_PlayerIdOwner != target || b->r_AliveState != AliveState.IsAlive) return false;
                int size = (int)b->r_OccupyTileGridSize;
                if (size <= 0 || size > SearchRadius) return false;
                int x = b->r_TilePositionXBegin, y = b->r_TilePositionYBegin;
                bool found = false;
                for (int j = -1; j <= size; ++j)
                {
                    if (!Interior(x+j, y-1, inside, ref found) || !Interior(x+j, y+size, inside, ref found) ||
                        !Interior(x-1, y+j, inside, ref found) || !Interior(x+size, y+j, inside, ref found)) return false;
                }
                if (!found) return false;
            }
            return true;
        }

        private bool Interior(int x, int y, int inside, ref bool found)
        {
            int id = Tile(x, y), region = Region(id);
            if (region <= 0 || IsWall(id)) return true;
            found = true;
            return region == inside;
        }

        private static bool MountedMelee(int id, GameTribe* tribe, out GameUnit* leader)
        {
            var units = GameUnitManagerAPI.Instance;
            leader = null;
            int remaining = tribe->r_UnitsInGroup;
            ushort* bits = &tribe->r_UnitIdsInGroupBitfield;
            const int membershipWords = 625; // GameTribe bitfield, 10,000 unit slots.
            for (int word = 0; word < membershipWords && remaining > 0; ++word)
            {
                int mask = bits[word];
                for (int bit = 0; mask != 0; ++bit, mask >>= 1)
                {
                    if ((mask & 1) == 0) continue;
                    int unit = word * 16 + bit;
                    if (!APIShared.UnitAccess.TryGetById(units, unit, out GameUnit* u, out _) || u == null ||
                        !APIShared.UnitAccess.IsReallyAlive(u) || u->r_TribeId != id ||
                        u->r_ControllableForPlayerId != tribe->r_PlayerIdOwner ||
                        (u->r_UnitChimp != eChimps.CHIMP_TYPE_KNIGHT && u->r_UnitChimp != eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER))
                        return false;
                    if (unit == tribe->r_LeaderUnitId) leader = u;
                    --remaining;
                }
            }
            return remaining == 0 && leader != null;
        }

        private int SelectDefense(int id, int target, byte* frame)
        {
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                if (target <= 0 || !players.IsPlayerIdValid(target) ||
                    !GameTribeManagerAPI.Instance.TryGetTribeById(id, out GameTribe* tribe) || tribe == null ||
                    tribe->r_AliveState != AliveState.IsAlive ||
                    *(short*)((byte*)tribe + 0x652) != (short)AITribeStorageRole16.HarassmentCombat4 ||
                    *(short*)((byte*)tribe + AiOutpostRetargetNative.TargetPlayerOffset) != target) return 0;
                int team = players.GetPlayerTeam(target), owner = tribe->r_PlayerIdOwner;
                if (owner <= 0 || !players.IsPlayerIdValid(owner) || team == players.GetPlayerTeam(owner)) return 0;
                int allies = 0;
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; ++p)
                    if (p != target && players.GetPlayerTeam(p) == team) allies |= 1 << p;
                if (allies == 0 || !MountedMelee(id, tribe, out GameUnit* leader)) return 0;
                int* door = (int*)(Base + KeepDoor + target * AiOutpostRetargetNative.PlayerStride);
                int kx = door[0], ky = door[1], keep = Tile(kx, ky);
                int inside = Region(keep), outside = Region(Tile(leader->r_CurrentTilePositionX, leader->r_CurrentTilePositionY));
                if (inside <= 0 || outside <= 0 || inside == outside || !AllInside(target, inside) ||
                    reachable(image + AiOutpostRetargetNative.AiManagerRva, id, keep) != 0) return 0;

                // Bound work to the target castle. A straight strip of allied wall has to separate
                // the keep component from dry ground in the leader component. No global team search.
                int best = 0, bx = 0, by = 0, score = int.MaxValue;
                for (int y = ky - SearchRadius; y <= ky + SearchRadius; ++y)
                for (int x = kx - SearchRadius; x <= kx + SearchRadius; ++x)
                {
                    int tile = Tile(x,y);
                    if (!IsWall(tile) || (allies & (1 << Owner(tile))) == 0) continue;
                    int cost = (Math.Abs(x - leader->r_CurrentTilePositionX) + Math.Abs(y - leader->r_CurrentTilePositionY)) * 256
                        + Math.Abs(x-kx) + Math.Abs(y-ky);
                    if (cost > score || (cost == score && tile >= best)) continue;
                    if (!Separates(x,y,1,0,inside,outside,allies) && !Separates(x,y,-1,0,inside,outside,allies) &&
                        !Separates(x,y,0,1,inside,outside,allies) && !Separates(x,y,0,-1,inside,outside,allies)) continue;
                    best = tile; score = cost; bx = x; by = y;
                }
                if (best == 0) return 0;
                if (Interlocked.Exchange(ref firstDefense, 1) == 0)
                    Shared.DebugLogHelper.LogInfo(log, $"AI_OUTPOST_DEFENSE_CONFIRMED: tribe={id}/{tribe->r_GlobalId}, target={target}, wall={bx},{by}, owner={Owner(best)}.");
                // Set only the three local search results. The original code issues command 35.
                *(int*)(frame + 0x40) = bx;
                *(int*)(frame + 0xA8) = by;
                frame[0xA0] = 1;
                return 1;
            }
            catch (Exception ex)
            {
                SetEnabled(false);
                if (Interlocked.Exchange(ref callbackFailed, 1) == 0)
                {
                    try
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, Site, "AI_OUTPOST_DEFENSE_DISABLED: " + ex);
                        APIShared.Multiplayer.SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid,
                            Agreement, "callback", ex.Message);
                    }
                    catch { /* No exceptions across the native boundary. */ }
                }
                return 0;
            }
        }

        private bool Separates(int x, int y, int dx, int dy, int inside, int outside, int allies)
        {
            int approach = Tile(x-dx,y-dy);
            if (Region(approach) != outside || (((uint*)(Base + Flags))[approach] & 0x50000300u) != 0) return false;
            for (int distance = 1; distance <= SearchRadius; ++distance)
            {
                int next = Tile(x + distance*dx, y + distance*dy);
                if (!IsWall(next)) return Region(next) == inside;
                if ((allies & (1 << Owner(next))) == 0) return false;
            }
            return false;
        }

        private void VerifyCode(CrusaderLibraryLoadContext context, int rva, byte[] bytes)
        {
            if (context.Memory.Slice(rva, bytes.Length).SequenceEqual(bytes) && LiveMatches(rva, bytes)) return;
            string message = $"Unexpected or occupied Outpost defense code at 0x{rva:X}.";
            Shared.DebugLogHelper.LogErrorLimited(log, Site, message);
            throw new InvalidOperationException(message);
        }

        private bool LiveMatches(int rva, byte[] bytes) =>
            new ReadOnlySpan<byte>((byte*)image + rva, bytes.Length).SequenceEqual(bytes);

        private static ulong Address(IntPtr pointer) => unchecked((ulong)pointer.ToInt64());
    }
}
