using System;
using System.Runtime.InteropServices;
using Pathfinding.UnitCommands;
using RedBird.Backends.NativeX64;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding
{
    internal sealed unsafe partial class TroopMovementFixRuntime
    {
        // Synchronized selection Chore 16, including the native source-record copy and every
        // membership change. The local selection tribe ID is different on each peer.
        private const int MarchSelectionRva = 0x191250;
        private const int SingleSourceSelectionOffset = 0x736B14;
        private const int TribeRecordOffset = 0x2A;
        private const string MarchSelectionFeature = "Pathfinding march pace after selection";
        private static readonly byte[] MarchSelectionEntry =
            { 0x48, 0x89, 0x5C, 0x24, 0x08, 0x48, 0x89, 0x6C, 0x24, 0x10 };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void MarchSelectionDelegate(IntPtr unitManager, int player, int tribe);

        [ThreadStatic] private static bool regroupingSelection;
        private NativeDetour<MarchSelectionDelegate> marchSelectionHook;
        private MarchSelectionDelegate originalMarchSelection;
        private bool marchSelectionReady;

        private void InstallMarchSelectionHook()
        {
            if (marchSelectionHook != null)
                return;

            MarchSelectionDelegate callback = SelectMarchGroup;
            try
            {
                marchSelectionHook = Shared.AuditedEntryDetour.Prepare(GetNativeLibraryMemory(),
                    unchecked((ulong)libraryHandle.ToInt64()), MarchSelectionRva,
                    MarchSelectionEntry, callback, MarchSelectionFeature);
                originalMarchSelection = marchSelectionHook.Original;
                Shared.AuditedEntryDetour.Publish(marchSelectionHook, callback, MarchSelectionFeature);
                marchSelectionReady = true;
            }
            catch (Exception error)
            {
                if (!Shared.AuditedEntryDetour.WasPublished(marchSelectionHook))
                {
                    marchSelectionHook?.Dispose();
                    marchSelectionHook = null;
                }
                Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/MarchSelection/Install",
                    $"{MarchSelectionFeature} could not be installed: {error}");
            }
        }

        private void SelectMarchGroup(IntPtr unitManager, int player, int tribe)
        {
            if (!marchSelectionReady || !IsFeatureEnabled || regroupingSelection)
            {
                originalMarchSelection(unitManager, player, tribe);
                return;
            }

            regroupingSelection = true;
            try { originalMarchSelection(unitManager, player, tribe); }
            finally { regroupingSelection = false; }

            try { PreserveSelectedMarchPace(player, tribe); }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/MarchSelection/Apply",
                    $"{MarchSelectionFeature} could not restore the previous order's pace: {error}");
            }
        }

        private void PreserveSelectedMarchPace(int player, int tribeId)
        {
            if (!TryGetTribe(tribeId, out GameTribe* target) || target->r_PlayerIdOwner != player ||
                target->r_UnitsInGroup == 0)
                return;

            byte* manager = (byte*)(libraryHandle + UnitCommandPathRuntime.NativeTribeManagerRva);
            // 11B150 copies the previous tribe into the scratch record only when Vanilla
            // can keep its order. 11DB40 omits the native free-speed word from that copy.
            if (*(int*)(manager + SingleSourceSelectionOffset) != 1)
                return;
            GameTribe* previous = (GameTribe*)(manager + TribeRecordOffset);
            if (previous->r_GlobalId == 0 || previous->r_GlobalId == target->r_GlobalId ||
                previous->r_PlayerIdOwner != player)
                return;

            if (*(ushort*)((byte*)previous + TribeFreeUnitSpeedsOffset) == 1 &&
                HasSelectedMovingMember(tribeId))
                *(ushort*)((byte*)target + TribeFreeUnitSpeedsOffset) = 1;

            // Retain only the exact recipients whose native membership now points to the
            // freshly created tribe. The blocked members never earn a receipt by selecting.
            int sourceTribeId = 0;
            TribeSynchronization previousState = default;
            foreach (var source in synchronizationByTribeId)
            {
                if (source.Value.TribeGlobalId != previous->r_GlobalId || source.Value.Members == null)
                    continue;
                sourceTribeId = source.Key;
                previousState = source.Value;
                break;
            }
            if (sourceTribeId == 0)
                return;

            var moved = Array.FindAll(previousState.Members, member => MatchesLivePaceMember(tribeId, member));
            if (moved.Length == 0)
                return;
            var remaining = CaptureLivePaceMembers(sourceTribeId, previousState.Members);
            RemoveSynchronization(sourceTribeId, restoreSpeed: false);
            if (remaining != null)
            {
                var state = new TribeSynchronization(previousState.TribeGlobalId, previousState.Owner,
                    previousState.Cadence, previousState.RunningSpeedBonus, previousState.PreviousMovementSpeed,
                    previousState.AppliedMovementSpeed, remaining);
                synchronizationByTribeId[sourceTribeId] = state;
                PublishSynchronization(sourceTribeId, state);
            }
            ushort speed = *(ushort*)((byte*)target + TribeMovementSpeedOffset);
            var newState = new TribeSynchronization(target->r_GlobalId, target->r_PlayerIdOwner,
                SynchronizedMovementCadence.Native, 0, speed, speed, moved);
            synchronizationByTribeId[tribeId] = newState;
            PublishSynchronization(tribeId, newState);
        }

        private bool HasSelectedMovingMember(int tribeId)
        {
            unitIds.Clear();
            if (!GameTribeManagerAPI.Instance.GetUnits(tribeId, unitIds))
                return false;
            foreach (int unitId in unitIds)
            {
                if (unitId <= 0 || unitId > unitArrayLength)
                    continue;
                GameUnit* unit = unitArray + unitId - 1;
                if (unit->r_TribeId == tribeId && APIShared.UnitAccess.IsReallyAlive(unit) &&
                    unit->r_PathPlanStateBitFlags != 0)
                    return true;
            }
            return false;
        }
    }
}
