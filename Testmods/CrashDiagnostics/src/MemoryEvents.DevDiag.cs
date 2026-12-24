using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using BepInEx;
using UnityEngine.Scripting;

namespace CrashDiagnostics
{
    internal sealed partial class CrashDiagnosticsRuntime
    {
        private const int MemoryEventWidth = 2048;
        private const int MemoryEventSlots = 128;
        private readonly byte[] memoryEventBytes = new byte[MemoryEventWidth];
        private readonly object memoryEventGate = new object();
        private int memoryEventSlot = 1;
        private long memoryEventDrops;
        private long memoryEventSequence;
        private FileStream memoryEvents;

        private void InitializeMemoryEventTrace(string nonce)
        {
            FileStream file = null;
            try
            {
                string path = Path.Combine(Paths.BepInExRootPath, "CrashDiagnostics.Events.log");
                file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 4096);
                file.SetLength(MemoryEventWidth * MemoryEventSlots);
                WriteMemoryEvent(file, "run=" + nonce + ",protocol=" + ProtonProtocol +
                    ",dll=" + CrashDiagnosticsPlugin.PluginVersion +
                    ",schema=1,slotSize=" + MemoryEventWidth, header: true);
                file.Flush();
                Volatile.Write(ref memoryEvents, file);
                GarbageCollector.GCModeChanged += ObserveGCModeChange;
            }
            catch (Exception error)
            {
                Volatile.Write(ref memoryEvents, null);
                DisposeMemoryFile(file, false);
                Log("MEMORY_GC_EVENTS_UNAVAILABLE " + error.GetType().Name);
            }
        }

        private void ObserveGCModeChange(GarbageCollector.Mode mode)
        {
            if (Volatile.Read(ref memoryEvents) == null) return;
            if (!Monitor.TryEnter(memoryEventGate))
            {
                Interlocked.Increment(ref memoryEventDrops);
                return;
            }
            bool writing = false;
            try
            {
                var file = memoryEvents;
                if (file == null) return;
                var now = DateTime.UtcNow;
                var text = new StringBuilder(512);
                text.Append(now.ToString("o", CultureInfo.InvariantCulture))
                    .Append(" GC_MODE_CHANGED sequence=").Append(++memoryEventSequence)
                    .Append(" mode=").Append(mode)
                    .Append(" thread=").Append(Thread.CurrentThread.ManagedThreadId)
                    .Append(" mission=").Append(Volatile.Read(ref memoryMission))
                    .Append(" mapTick=").Append(Volatile.Read(ref memoryTick))
                    .Append(" stack=");
                // This notification runs synchronously inside Unity's property setter.
                var stack = new StackTrace(1, false);
                for (int i = 0; i < Math.Min(stack.FrameCount, 12) && text.Length < 1500; i++)
                {
                    var method = stack.GetFrame(i)?.GetMethod();
                    var type = method?.DeclaringType;
                    if (method == null) continue;
                    text.Append(i).Append(':')
                        .Append(Clip(method.Module.Assembly.GetName().Name, 48)).Append('!')
                        .Append(Clip(type?.FullName, 100)).Append('.').Append(Clip(method.Name, 48)).Append(' ');
                }
                // Persist this rare transition immediately. The next frame may never run.
                writing = true;
                file.Position = memoryEventSlot * MemoryEventWidth;
                WriteMemoryEvent(file, text.ToString());
                file.Flush();
                // Keep the first transition and overwrite only the rolling portion.
                if (++memoryEventSlot == MemoryEventSlots) memoryEventSlot = 2;
            }
            catch (Exception error)
            {
                // A failed observation must not interrupt Unity's mode-change event.
                Interlocked.Increment(ref memoryEventDrops);
                if (writing)
                {
                    CloseMemoryEvents();
                    ReportMemoryFailure("GC mode event write", error);
                }
            }
            finally { Monitor.Exit(memoryEventGate); }
        }

        private void WriteMemoryEvent(FileStream file, string value, bool header = false)
        {
            for (int i = 0; i < memoryEventBytes.Length; i++) memoryEventBytes[i] = (byte)' ';
            int width = Math.Min(value.Length, MemoryEventWidth - 1);
            int written = Encoding.ASCII.GetBytes(value, 0, width, memoryEventBytes, 0);
            memoryEventBytes[header ? written : MemoryEventWidth - 1] = (byte)'\n';
            file.Write(memoryEventBytes, 0, memoryEventBytes.Length);
        }

        private void CloseMemoryEvents()
        {
            lock (memoryEventGate)
                DisposeMemoryFile(Interlocked.Exchange(ref memoryEvents, null), true);
        }
    }
}
