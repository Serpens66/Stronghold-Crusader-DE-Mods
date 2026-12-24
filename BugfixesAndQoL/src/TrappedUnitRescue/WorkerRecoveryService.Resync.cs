using System;
using System.IO;

namespace BugfixesAndQoL.TrappedUnitRescue
{
    internal sealed partial class WorkerRecoveryService
    {
        private Func<IWorkerResumeWorld> createResumeWorld;
        private Func<IWorkerLegacyRetirementWorld> createLegacyWorld;
        internal const int MaximumResyncBytes=2*1024*1024;
        internal sealed class PreparedResync
        {
            internal WorkerResumeSupervisor Supervisor;
            internal IWorkerLegacyRetirementWorld LegacyWorld;
            internal bool Unusable,ClockStarted,ModeAdmitted,LegacyDrained;
            internal long Clock;
            internal int LastNativeTick,LegacyTick;
        }
        internal bool TryCaptureResync(out byte[] data)
        {
            data=null;
            if(isRecovering() || !Supervisor.TryCaptureResync(out var supervisor))return false;
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream))
            {
                writer.Write(0x52535753u);writer.Write((ushort)1);
                writer.Write(unusable);writer.Write(clockStarted);writer.Write(modeAdmitted);writer.Write(legacyDrained);
                writer.Write(clock);writer.Write(lastNativeTick);writer.Write(legacyTick);
                writer.Write(supervisor.Length);writer.Write(supervisor);writer.Flush();
                if(stream.Length>MaximumResyncBytes)return false;
                data=stream.ToArray();return true;
            }
        }
        internal bool TryPrepareResync(byte[] data,out PreparedResync state)
        {
            state=null;
            if(data==null || data.Length>MaximumResyncBytes || createResumeWorld==null)return false;
            try
            {
                using(var stream=new MemoryStream(data,false))using(var reader=new BinaryReader(stream))
                {
                    if(reader.ReadUInt32()!=0x52535753u || reader.ReadUInt16()!=1)return false;
                    var value=new PreparedResync{Unusable=ReadFlag(reader),ClockStarted=ReadFlag(reader),
                        ModeAdmitted=ReadFlag(reader),LegacyDrained=ReadFlag(reader),Clock=reader.ReadInt64(),
                        LastNativeTick=reader.ReadInt32(),LegacyTick=reader.ReadInt32()};
                    int length=reader.ReadInt32();
                    if(value.Clock<0 || length<1 || length>WorkerResumeSupervisor.MaximumResyncBytes || length!=stream.Length-stream.Position)return false;
                    value.LegacyWorld=createLegacyWorld?.Invoke();
                    if(!WorkerResumeSupervisor.TryPrepareResync(reader.ReadBytes(length),createResumeWorld(),value.LegacyWorld,out value.Supervisor))return false;
                    state=value;return true;
                }
            }
            catch(InvalidDataException){return false;}catch(IOException){return false;}catch(ArgumentException){return false;}catch(OverflowException){return false;}
        }
        // All allocation and decoding precede the shared commit boundary.
        internal void CommitResync(PreparedResync value)
        {
            Supervisor=value.Supervisor;legacyWorld=value.LegacyWorld;unusable=value.Unusable;clockStarted=value.ClockStarted;
            modeAdmitted=value.ModeAdmitted;legacyDrained=value.LegacyDrained;clock=value.Clock;
            lastNativeTick=value.LastNativeTick;legacyTick=value.LegacyTick;
            loaded=null;loadedPending=Array.Empty<RescuePendingCandidate<UnitSnapshot>>();
            loadedGeometry=Array.Empty<RescuePendingGeometry>();
            legacyDiagnostics.Clear();legacyReports=0;
        }
        internal void RebindResyncWorld(long currentSession,long generation,int nativeTick)
        {
            // Repair world identities are process-local. Do not let AdmitTick discard
            // the just-published ownership when the native generation has changed.
            session=currentSession;world=generation;
            if(legacyDrained && legacyTick==lastNativeTick)legacyTick=nativeTick;
            else legacyDrained=false;
            lastNativeTick=nativeTick;
        }
        private static bool ReadFlag(BinaryReader reader)
        {byte value=reader.ReadByte();if(value>1)throw new InvalidDataException("Invalid resync flag.");return value!=0;}
    }
}
