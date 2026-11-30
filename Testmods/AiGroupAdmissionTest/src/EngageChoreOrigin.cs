#if ENGAGE_MELEE_OBSERVATION
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using APIShared.NativeSites;
using BepInEx.Logging;
using RedBird.Backends.NativeX64;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop.Enums;

namespace AiGroupAdmissionTest
{
    internal static class EngageChoreOrigin
    {
        private const string Name = "Engage phase 6 provenance";
        private const int EntryRva = 0x30E90;
        private static readonly byte[] Entry = { 0x48, 0x89, 0x6C, 0x24, 0x10, 0x48, 0x89, 0x74, 0x24, 0x18 };
        private const int ChoreManagerRva = 0x8574320, Sequence = 0xDA0, Sender = 0x36FA50, ActiveSlot = 0x84CC8;
        private const int SlotCount = 500, Slots = 0xB0BF8, SlotStride = 0x500;
        private const int Opcode = 36, Payload = 17;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int SelectBuilding(IntPtr manager, int tribe, int storage, int leader, int aicIndex);
        private static readonly SelectBuilding Callback = Observe;
        private static SelectBuilding original;
        private static Func<Fixture> getFixture;
        private static IntPtr choreManager;
        private static ManualLogSource log;
        private static bool reportedFailure;

        internal static void Install(CrusaderLibraryLoadContext context, ManualLogSource logger, Func<Fixture> fixture)
        {
            log = logger;
            NativeDetour<SelectBuilding> candidate = null;
            bool reserved = false;
            try
            {
                string image = Path.Combine(BepInEx.Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                    "Plugins", "x86_64", "CrusaderDE.dll");
                using (var input = File.OpenRead(image))
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != Fixture.EngageImageHash)
                        throw new InvalidOperationException("Unknown native image.");
                var registration = NativeSiteRegistry.Register(Plugin.Guid, Name, EntryRva, Entry.Length, NativeSiteMode.Exclusive);
                if (!registration.Succeeded) throw new InvalidOperationException(registration.Reason);
                reserved = true;
                Shared.NativePatchGuard.Bind(context, logger);
                candidate = Shared.AuditedEntryDetour.Prepare(context.Memory, (ulong)context.ModuleHandle.ToInt64(),
                    EntryRva, Entry, Callback, Name);
                original = candidate.Original;
                choreManager = IntPtr.Add(context.ModuleHandle, ChoreManagerRva);
                getFixture = fixture;
                Shared.AuditedEntryDetour.Publish(candidate, Callback, Name);
            }
            catch (Exception error)
            {
                if (reserved && !Shared.AuditedEntryDetour.WasPublished(candidate))
                {
                    candidate?.Dispose();
                    NativeSiteRegistry.Unregister(Plugin.Guid, Name);
                }
                Report(error);
            }
        }

        private static int Observe(IntPtr manager, int tribe, int storage, int leader, int aicIndex)
        {
            Fixture fixture = null;
            int sequence = 0, sender = 0;
            int previousBuilding = 0;
            uint previousGlobal = 0;
            bool observed = false;
            try
            {
                if (storage == (int)AITribeStorageRole16.SiegeShock)
                {
                    fixture = getFixture();
                    if (fixture != null && fixture.TryReadEngageBuilding(tribe, out previousBuilding, out previousGlobal))
                    {
                        fixture.RecordEngageProducerInputs(tribe, leader, aicIndex);
                        sequence = Marshal.ReadInt32(choreManager, Sequence);
                        sender = Marshal.ReadInt32(choreManager, Sender);
                        observed = true;
                    }
                }
            }
            catch (Exception error) { Report(error); }

            int result = original(manager, tribe, storage, leader, aicIndex);
            if (!observed || result != 1) return result;
            try
            {
                if (!fixture.TryReadEngageBuilding(tribe, out int building, out uint global)) return result;
                int nextSequence = Marshal.ReadInt32(choreManager, Sequence);
                if (nextSequence == sequence && previousBuilding == building && previousGlobal == global)
                    fixture.RecordPersistentCacheUse(building, global);
                if (nextSequence != unchecked(sequence + 1)) return result;
                int slot = Marshal.ReadInt32(choreManager, ActiveSlot);
                if ((uint)slot >= SlotCount) return result;
                var entry = IntPtr.Add(choreManager, Slots + slot * SlotStride);
                int nativeCommand = Marshal.ReadInt32(entry, 12);
                if (Marshal.ReadByte(entry, 8) != Opcode || Marshal.ReadInt32(entry, 4) != sender ||
                    nativeCommand != unchecked(sender * 100000000 + sequence) ||
                    Marshal.ReadInt16(entry, Payload) != tribe ||
                    Marshal.ReadByte(entry, Payload + 2) != (byte)TribeAICommand.AttackBuilding ||
                    Marshal.ReadInt32(entry, Payload + 3) != building ||
                    unchecked((uint)Marshal.ReadInt32(entry, Payload + 7)) != global) return result;
                fixture.RecordEngageChore(tribe, building, global, sender, nativeCommand, Marshal.ReadInt32(entry));
            }
            catch (Exception error) { Report(error); }
            return result;
        }

        private static void Report(Exception error)
        {
            if (reportedFailure) return;
            reportedFailure = true;
            try { log.LogError("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] ENGAGE_CHORE_TRACE " + error); }
            catch { }
        }
    }
}
#endif
