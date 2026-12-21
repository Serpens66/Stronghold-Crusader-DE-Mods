using System;
using System.IO;
using HarmonyLib;
using CrusaderDE;
using UnityEngine;

namespace VanillaQoL
{
    internal static class Autosave
    {
        private const string FileName = "VanillaQoL Autosave.sav";
        private static double interval, elapsed;
        internal static void Install(int minutes)
        {
            if (minutes <= 0) return;
            interval = minutes * 60d;
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "startSimThread"),
                postfix: new HarmonyMethod(typeof(Autosave), nameof(Reset)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "Update"),
                postfix: new HarmonyMethod(typeof(Autosave), nameof(Tick)));
        }

        private static void Reset() => elapsed = 0;
        private static void Tick(Director __instance)
        {
            if (!__instance.SimRunning || __instance.MultiplayerGame || __instance.Paused ||
                !MainViewModel.viewModelLoaded || GameData.Instance?.lastGameState?.game_paused != 0) return;
            var vm = MainViewModel.Instance;
            if (vm == null || vm.IsMapEditorMode || vm.Show_HUD_Tutorial || vm.Show_HUD_IngameMenu ||
                vm.Show_HUD_Briefing || vm.Show_HUD_MissionOver || vm.Show_HUD_LoadSaveRequester) return;
            elapsed += Time.unscaledDeltaTime;
            if (elapsed < interval || CameraControls2D.instance == null ||
                PerfectPixelWithZoom.instance == null || GameMap.instance == null) return;
            elapsed = 0;
            try { if (!WriteSave()) Plugin.Log.LogWarning("Autosave deferred by game"); }
            catch (Exception ex) { Plugin.Log.LogError("Autosave failed: " + ex); }
        }

        private static bool WriteSave()
        {
            float zoom = PerfectPixelWithZoom.instance.getZoom();
            var camera = CameraControls2D.instance.getScreenXYForSaveCentring(
                (int)((Screen.width / 64) / zoom), (int)((Screen.height / 16) / zoom));
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            return WriteSaveFile(ConfigSettings.GetSavesPath(),
                path => EngineInterface.SaveSaveGame(path, camera.x, camera.y, centreX, centreY));
        }

        internal static bool WriteSaveFile(string directory, Func<string, bool> write)
        {
            string destination = Path.Combine(directory, FileName);
            // Keep partially written files outside Vanilla's top-level *.sav listing, on the same volume.
            string staging = Path.Combine(directory, ".vanillaqol-autosave-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            string temporary = Path.Combine(staging, FileName);
            try
            {
                // Vanilla also returns false when the simulation never became safe to save.
                bool written = write(temporary);
                if (!written && !File.Exists(temporary))
                    return false;
                if (!written || !HasCompleteSaveFrame(temporary))
                    throw new IOException("The game did not complete the save.");

                if (File.Exists(destination))
                    File.Replace(temporary, destination, null);
                else
                    File.Move(temporary, destination);
                return true;
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
                Directory.Delete(staging);
            }
        }

        private static bool HasCompleteSaveFrame(string path)
        {
            // The native writer does not propagate short writes. Validate its declared
            // payload and the boundary to any archive appended by the Script Extender.
            const uint saveMagic = 0xFFFFFFFEu;
            const int preambleBlocks = 6;
            const int directorySize = 4036;
            const int sectionCapacity = 200;
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                Stream stream = reader.BaseStream;
                if (stream.Length < sizeof(uint) || reader.ReadUInt32() != saveMagic)
                    return false;

                uint blockSize = 0;
                for (int block = 0; block < preambleBlocks; block++)
                {
                    blockSize = reader.ReadUInt32();
                    stream.Position += blockSize;
                    if (stream.Position > stream.Length)
                        return false;
                }

                if (blockSize != 0)
                {
                    uint restartSize = reader.ReadUInt32();
                    stream.Position += restartSize;
                    if (restartSize != 0 && (stream.Length - stream.Position < sizeof(uint) || reader.ReadUInt32() != 0))
                        return false;
                }

                long directory = stream.Position;
                if (stream.Length - directory < directorySize || reader.ReadInt32() != directorySize)
                    return false;
                uint payloadSize = reader.ReadUInt32();
                uint sectionCount = reader.ReadUInt32();
                if (payloadSize == 0 || sectionCount == 0 || sectionCount > sectionCapacity)
                    return false;

                long nativeEnd = directory + directorySize + payloadSize;
                return nativeEnd == stream.Length || (nativeEnd < stream.Length && HasAppendedArchive(reader, nativeEnd));
            }
        }

        private static bool HasAppendedArchive(BinaryReader reader, long nativeEnd)
        {
            const uint endOfCentralDirectory = 0x06054B50u;
            const int footerSize = 22;
            const int directoryLengthOffset = 12;
            const int directoryPositionOffset = 16;
            const int commentLengthOffset = 20;
            Stream stream = reader.BaseStream;
            // A complete appended ZIP starts exactly after the native payload. A ZIP
            // appended to a shortened payload must not mask missing game data.
            int tailSize = (int)Math.Min(stream.Length - nativeEnd, footerSize + ushort.MaxValue);
            stream.Position = stream.Length - tailSize;
            byte[] tail = reader.ReadBytes(tailSize);
            for (int offset = tail.Length - footerSize; offset >= 0; offset--)
            {
                if (BitConverter.ToUInt32(tail, offset) != endOfCentralDirectory ||
                    BitConverter.ToUInt16(tail, offset + commentLengthOffset) != tail.Length - offset - footerSize)
                    continue;
                uint size = BitConverter.ToUInt32(tail, offset + directoryLengthOffset);
                uint position = BitConverter.ToUInt32(tail, offset + directoryPositionOffset);
                if (stream.Length - tail.Length + offset - size - position == nativeEnd)
                    return true;
            }
            return false;
        }


    }
}
