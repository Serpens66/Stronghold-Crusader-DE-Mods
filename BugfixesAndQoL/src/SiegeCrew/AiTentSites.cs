using System;
using System.Runtime.InteropServices;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.Core.Memory;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiTents
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Build(IntPtr manager, int tribe, int mapper, int metric, int command);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Search(IntPtr path, int depth, int x, int y, int tribe, int metric, int player);
        private static NativeDetour<Build> hook;
        private static readonly Build callback = Construct;
        private static Search search;
        private static readonly byte[] entry = {0x48,0x89,0x5C,0x24,0x08,0x48,0x89,0x6C,0x24,0x10};

        private static void InstallSearch(ScanRegion image)
        {
            search = Marshal.GetDelegateForFunctionPointer<Search>(Check(image,0xEA760,
                new byte[] {0x48,0x89,0x5C,0x24,0x08,0x89,0x54,0x24,0x10}));
            ulong target = (ulong)Check(image,0x1134D0,entry).ToInt64();
            var request = new DetourRequest<Build> {Name="AI siege tent sites", TargetAddress=target, Callback=callback};
            hook = (NativeDetour<Build>)HookInstallPhase.Backend(AIEmergencyDemolitionNativeContract.Backend()).CreateDetour(in request);
            try
            {
                Validate(target,false);
                Shared.NativePatchGuard.RequireUnpatched(hook,request.Name);
                hook.Enable();
                Validate(target,true);
                Shared.NativePatchGuard.Watch(hook,request.Name);
            }
            catch
            {
                if (!hook.IsInstalled) hook.Dispose();
                throw;
            }
        }

        private static void Validate(ulong target, bool installed)
        {
            if (hook.TargetAddress != target || hook.Scheme != DetourScheme.Indirect ||
                hook.IsInstalled != installed || hook.DisplacedByteCount != entry.Length ||
                hook.TrampolineSize < 15 || hook.TrampolineAddress == IntPtr.Zero ||
                hook.PointerSlot == IntPtr.Zero || hook.HookEntryPointAddress == IntPtr.Zero)
                throw new InvalidOperationException("Tent search detour layout differs.");
            var t = hook.TrampolineAddress;
            for (int i=0; i<entry.Length; i++)
                if (Marshal.ReadByte(t,i) != entry[i]) throw new InvalidOperationException("Tent trampoline replay differs.");
            var j = t+entry.Length;
            if (Marshal.ReadByte(j) != 0xE9 || j.ToInt64()+5+Marshal.ReadInt32(j,1) != (long)target+entry.Length)
                throw new InvalidOperationException("Tent continuation differs.");
            if (!installed) return;
            var at = (IntPtr)(long)target;
            if (hook.ChainDepth != 1 || Marshal.ReadInt16(at) != 0x25FF ||
                at+6+Marshal.ReadInt32(at,2) != hook.PointerSlot ||
                Marshal.ReadInt64(hook.PointerSlot) != hook.HookEntryPointAddress.ToInt64())
                throw new InvalidOperationException("Tent hook target differs.");
        }

        private static bool Ranged(eMappers m) => m == eMappers.MAPPER_CATAPULT ||
            m == eMappers.MAPPER_TREBUCHET || m == eMappers.MAPPER_ARAB_BALLISTA;

        private static int Construct(IntPtr manager, int tribe, int mapper, int metric, int command)
        {
            bool attempted = false;
            try
            {
                var m = (eMappers)(ushort)mapper;
                bool ranged = Ranged(m);
                if (Enabled && settings.AiTentSites && metric == 60 &&
                    command == (int)TribeAICommand.ManPitchCauldronOrBuildTent &&
                    (ranged || m == eMappers.MAPPER_SIEGE_TOWER || m == eMappers.MAPPER_BATTERING_RAM ||
                     m == eMappers.MAPPER_PORTABLE_SHIELD) &&
                    GameTribeManagerAPI.Instance.TryGetTribeById(tribe,out var group) &&
                    Players.IsAIPlayer(group->r_PlayerIdOwner) &&
                    APIShared.UnitAccess.TryGetById(group->r_LeaderUnitId,out SHCDESE.Interop.GameUnit* leader,out _) &&
                    leader->r_UnitChimp == eChimps.CHIMP_TYPE_ENGINEER &&
                    leader->r_AliveState == AliveState.IsAlive && leader->r_TribeId == tribe &&
                    leader->r_ControllableForPlayerId == group->r_PlayerIdOwner)
                {
                    int p = group->r_PlayerIdOwner, x = leader->r_CurrentTilePositionX, y = leader->r_CurrentTilePositionY;
                    int component = Component(x,y);
                    if (component > 0)
                    {
                        // Preview with the identical native FIFO and Fixes footprint filter.
                        // No pending queue survives a change of mission or tribe identity.
                        for (int pass = 0; pass < 4; pass++)
                        {
                            int d = Band(metric,ranged,pass);
                            int id = search(module+0x60AD660,100,x,y,tribe,d,p);
                            if (id == 0) id = search(module+0x60AD660,200,x,y,tribe,d,p);
                            if (!Map.IsValidTileId(id) || id == 0) continue;
                            var pos = Map.GetTileVectorFromId(id);
                            if (!Usable(pos.X,pos.Y,component,p)) continue;
                            attempted = true;
                            if (hook.Original(manager,tribe,mapper,d,command) != 0) return 1;
                        }
                        return 0;
                    }
                }
            }
            catch (Exception ex) { Fault(ex); }
            return attempted ? 0 : hook.Original(manager,tribe,mapper,metric,command);
        }

        private static int Band(int metric, bool ranged, int pass)
        {
            int delta = pass == 0 ? 0 : pass == 1 ? 6 : pass == 2 ? -6 : 12;
            return metric + (ranged ? delta : -delta);
        }

        private static bool Usable(int x,int y,int component,int owner)
        {
            for (int dy=-1; dy<=1; dy++)
            for (int dx=-1; dx<=1; dx++)
                if (!Open(x+dx,y+dy,component)) return false;
            // Keep at least one unobstructed exit beyond the 3x3 footprint.
            if (!Open(x+2,y,component) && !Open(x-2,y,component) &&
                !Open(x,y+2,component) && !Open(x,y-2,component)) return false;
            var units = Units.GetUnitsAsSpan();
            for (int i=0; i<units.Length; i++)
            {
                ref var u = ref units[i];
                int p = u.r_ControllableForPlayerId;
                if (u.r_AliveState != AliveState.IsAlive || p < 1 || p > 8 ||
                    Math.Abs(u.r_CurrentTilePositionX-x) > 8 || Math.Abs(u.r_CurrentTilePositionY-y) > 8) continue;
                if (owner == 0 || (owner != p && !Players.IsPlayerAlliedTo(owner,p))) return false;
            }
            return true;
        }

        // Slots are one-based. Never clear another group's current reservation,
        // even if its building has already been removed.
        private static void ReleaseVacantSites()
        {
            int count = Marshal.ReadInt32(module,0x2EA9464);
            if (count < 1 || count >= 2000) return;
            var tribes = GameTribeManagerAPI.Instance;
            for (int i=1; i<=count; i++)
            {
                int* slot = (int*)(module+0x2EA946C+i*32);
                if (slot[6] != 3 || slot[4] <= 0 || !tribes.IsValidId(slot[4]) || slot[5] == 0) continue;
                if (!tribes.TryGetTribeById(slot[4], out var group)) continue;
                if (group->r_GlobalId == unchecked((uint)slot[5]) && group->r_UnitsInGroup > 0) continue;
                int x = slot[0], y = slot[1];
                if (!Map.IsTileInsideMapBounds(x,y) || slot[2] != Map.GetTileId(x,y) ||
                    !Usable(x,y,Component(x,y),0)) continue;
                slot[4] = slot[5] = slot[6] = 0;
            }
        }
    }
}
