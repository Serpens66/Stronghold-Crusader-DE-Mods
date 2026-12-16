using System;
using System.Runtime.InteropServices;
using APIShared.Multiplayer;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using Shared;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI.Tribes;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const string GroupFloodId = "native-group-flood-distances";
        private const string AssassinFloodId = "native-assassin-flood-slots";
        private const int FloodDistanceRva = 0x5225B10;
        private const int WriteFloodDistancesRva = 0x119EE0;
        private const int AssassinStructureSelectorRva = 0xE0AC0;
        private const int FloodGenerationOffset = 4;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void WriteFloodDistancesDelegate(IntPtr manager, int tribeId);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int AssassinStructureSlotDelegate(IntPtr manager, int spacing, int x, int y, int distance);

        private WriteFloodDistancesDelegate originalWriteFloodDistances;
        private AssassinStructureSlotDelegate originalAssassinStructureSlot;
        private Func<bool> groupFloodIntegrity, assassinFloodIntegrity;
        private short* groupFloodDistances;
        private static volatile bool groupFloodAdmitted, assassinFloodAdmitted;

        internal static void RegisterGroupFloodAgreement(Func<UnitCommandPathRuntime> resolve)
        {
            SimulationAgreement.Register(PathfindingPlugin.PluginGuid, GroupFloodId, false,
                () => resolve()?.groupFloodIntegrity?.Invoke() == true, admitted => groupFloodAdmitted = admitted);
            SimulationAgreement.Register(PathfindingPlugin.PluginGuid, AssassinFloodId, false,
                () => resolve()?.assassinFloodIntegrity?.Invoke() == true, admitted => assassinFloodAdmitted = admitted);
        }

        internal void InstallGroupFloodCorrections(CrusaderLibraryLoadContext context)
        {
            // The caller has validated the full native image, including D9C40 and the shared flood producers.
            ulong module = unchecked((ulong)context.ModuleHandle.ToInt64());
            if (!ladderFloodSlotBound || formationSlotDetour?.Committed != true || floodStamps == null)
                throw new InvalidOperationException("The audited group flood contracts are unavailable.");

            if (tribeFloodFillMembershipDetour?.Committed == true && exactFloodMembership && getGroupUnitId != null)
            {
                try
                {
                    groupFloodDistances = (short*)(module + FloodDistanceRva);
                    groupFloodIntegrity = InstallGroupFloodEntry<WriteFloodDistancesDelegate>(context.Memory, module,
                        WriteFloodDistancesRva, WriteGroupFloodDistances, original => originalWriteFloodDistances = original,
                        GroupFloodId, formationSlotDetour.Handle.Hook, tribeFloodFillMembershipDetour.Handle.Hook);
                }
                catch (Exception error) { DebugLogHelper.LogError(log, GroupFloodId + ": " + error.Message); }
            }

            if (assassinGroundFormationSlotDetour?.Committed == true)
            {
                try
                {
                    assassinFloodIntegrity = InstallGroupFloodEntry<AssassinStructureSlotDelegate>(context.Memory, module,
                        AssassinStructureSelectorRva, ChooseAssassinStructureSlot, original => originalAssassinStructureSlot = original,
                        AssassinFloodId, formationSlotDetour.Handle.Hook, assassinGroundFormationSlotDetour.Handle.Hook);
                }
                catch (Exception error) { DebugLogHelper.LogError(log, AssassinFloodId + ": " + error.Message); }
            }
        }

        private static Func<bool> InstallGroupFloodEntry<T>(ReadOnlySpan<byte> memory, ulong module, int rva,
            T callback, Action<T> setOriginal, string feature, params IHook[] dependencies) where T : Delegate
        {
            byte[] entry = { 0x48, 0x89, 0x5C, 0x24, rva == WriteFloodDistancesRva ? (byte)0x10 : (byte)0x08,
                0x48, 0x89, 0x6C, 0x24, 0x18 };
            NativeDetour<T> hook = AuditedEntryDetour.Prepare(memory, module, rva, entry, callback, feature);
            try
            {
                setOriginal(hook.Original);
                AuditedEntryDetour.Publish(hook, callback, feature);
                var hooks = new IHook[dependencies.Length + 1];
                dependencies.CopyTo(hooks, 0);
                hooks[dependencies.Length] = hook;
                return NativePatchGuard.CaptureIntegrity(hooks, feature);
            }
            catch
            {
                if (!AuditedEntryDetour.WasPublished(hook)) hook.Dispose();
                throw;
            }
        }

        private static bool RealMultiplayerGroupFlood => APIShared.GameModes.GameModeHelper.IsRealMultiplayer();
        private bool CanCorrectGroupFlood => groupFloodIntegrity != null &&
            (RealMultiplayerGroupFlood ? groupFloodAdmitted : groupFloodIntegrity());
        private bool CanCorrectAssassinFlood => assassinFloodIntegrity != null &&
            (RealMultiplayerGroupFlood ? assassinFloodAdmitted : assassinFloodIntegrity());

        partial void CheckGroupFloodAgreement(TribeIssueOrderMoveHereEventArgs args)
        {
            if (args.SkipOriginalFunction || disposed || !settings.EnableMod || !RealMultiplayerGroupFlood) return;
            string failed = groupFloodAdmitted && groupFloodIntegrity?.Invoke() != true ? GroupFloodId :
                assassinFloodAdmitted && assassinFloodIntegrity?.Invoke() != true ? AssassinFloodId : null;
            if (failed == null) return;
            RejectPreparedMove(args);
            SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, failed, "native-group-hook-lost",
                "A negotiated Pathfinding group flood hook was overwritten.");
        }

        partial void RecordGroupFloodOverride(IntPtr manager, int tribeId, int stamp)
        {
            if (CurrentTribeMove?.TribeId == tribeId && manager == nativeTribeManager &&
                settings.EnableMod && CanCorrectGroupFlood)
                tribeMoveFrame.OverriddenFloodStamp = stamp;
        }

        private void WriteGroupFloodDistances(IntPtr manager, int tribeId)
        {
            int stamp = tribeMoveFrame.OverriddenFloodStamp;
            if (stamp == 0 || CurrentTribeMove?.TribeId != tribeId || manager != nativeTribeManager)
            {
                originalWriteFloodDistances(manager, tribeId);
                return;
            }

            int count = *(short*)((byte*)manager + (long)tribeId * TribeFloodMembership.TribeStride + 0x5C);
            for (int ordinal = 0; ordinal < count; ordinal++)
            {
                int id = getGroupUnitId(manager, tribeId, ordinal);
                byte* unit = nativeUnitManager + (long)id * TribeFloodMembership.UnitStride;
                LadderFloodSlotBound.WriteMemberDistance(unit, floodStamps, groupFloodDistances, NativeTileCount, stamp);
            }
        }

        private bool IsCheckedAssassinFlood(IntPtr manager, int x, int y) =>
            !disposed && settings.EnableMod && !nativeManualProbe && manager == nativePathManager &&
            CurrentTribeMove is TribeIssueOrderMoveHereEventArgs args && args.TileX == x && args.TileY == y &&
            LadderFloodSlotBound.MatchesAnchor((byte*)manager, nativeRowLookup, MapWidth, x, y) && CanCorrectAssassinFlood;

        partial void ChooseCheckedAssassinSlot(AssassinGroundFormationSlotDelegate original, IntPtr manager,
            int spacing, int x, int y, ref int result, ref bool handled)
        {
            if (!IsCheckedAssassinFlood(manager, x, y)) return;
            handled = true;
            result = SelectAssassinSlot(manager, original, null, spacing, x, y, 0);
        }

        private int ChooseAssassinStructureSlot(IntPtr manager, int spacing, int x, int y, int distance) =>
            IsCheckedAssassinFlood(manager, x, y)
                ? SelectAssassinSlot(manager, null, originalAssassinStructureSlot, spacing, x, y, distance)
                : originalAssassinStructureSlot(manager, spacing, x, y, distance);

        private int SelectAssassinSlot(IntPtr manager, AssassinGroundFormationSlotDelegate ground,
            AssassinStructureSlotDelegate structure, int spacing, int x, int y, int distance)
        {
            byte* path = (byte*)manager;
            int* output = (int*)((byte*)nativeTribeManager + LadderFloodSlotBound.OutputXOffset);
            int tail = *(int*)(path + LadderFloodSlotBound.TailOffset);
            int beforeX = output[0], beforeY = output[1], beforeCursor = output[2];
            if (!LadderFloodSlotBound.ContainsAssassinIndex(tail, beforeCursor)) return 0;

            int selected = ground != null ? ground(manager, spacing, x, y) : structure(manager, spacing, x, y, distance);
            if (selected == 0 || LadderFloodSlotBound.IsCurrentAssassinSlot(path, floodStamps, NativeTileCount,
                tail, output[2], selected, *(int*)(path + FloodGenerationOffset))) return selected;

            output[0] = beforeX;
            output[1] = beforeY;
            output[2] = beforeCursor;
            return 0;
        }
    }
}
