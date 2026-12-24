using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BugfixesAndQoL.TrappedUnitRescue
{
    // The existing compact causal archive covers all 9999 native unit IDs.
    // Ownership/schedulers use their exact repair codecs, not the rebased save format.
    internal static class RescueResyncCodec
    {
        internal const int MaximumBytes=16*1024*1024;
        private static readonly Encoding Utf8=new UTF8Encoding(false,true);
        private static readonly byte[] EmptyOwned=EmptyLedger();
        internal sealed class Decoded
        {
            internal byte[] Workers,Idle;
            internal RescuePendingCandidate<UnitSnapshot>[] Pending;
            internal RescuePendingGeometry[] Geometry;
        }
        private static byte[] EmptyLedger()
        {if(!new WorkerResumeLedger().TrySerialize(out var data))throw new InvalidOperationException();return data;}
        internal static bool TryEncode(byte[] workers,byte[] idle,RescuePendingCandidate<UnitSnapshot>[] pending,
            RescuePendingGeometry[] geometry,out byte[] data)
        {
            data=null;
            if(workers==null || idle==null || workers.Length>WorkerRecoveryService.MaximumResyncBytes ||
                !RescueCompactArchiveCodec.TryEncode(pending,geometry,EmptyOwned,out var archive,out _))return false;
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream,Utf8))
            {
                writer.Write(0x52535246u);writer.Write((ushort)1);
                WriteBlock(writer,workers);WriteBlock(writer,idle);
                writer.Write(archive.Count);
                foreach(var entry in new SortedDictionary<string,byte[]>(archive,StringComparer.Ordinal))
                {
                    byte[] name=Utf8.GetBytes(entry.Key);writer.Write((ushort)name.Length);writer.Write(name);WriteBlock(writer,entry.Value);
                }
                writer.Flush();if(stream.Length>MaximumBytes)return false;
                data=stream.ToArray();return true;
            }
        }
        internal static bool TryDecode(byte[] data,out Decoded state)
        {
            state=null;if(data==null || data.Length>MaximumBytes)return false;
            try
            {
                using(var stream=new MemoryStream(data,false))using(var reader=new BinaryReader(stream,Utf8))
                {
                    if(reader.ReadUInt32()!=0x52535246u || reader.ReadUInt16()!=1)return false;
                    var value=new Decoded{Workers=ReadBlock(reader,WorkerRecoveryService.MaximumResyncBytes),Idle=ReadBlock(reader,MaximumBytes)};
                    int count=reader.ReadInt32();if(count<3 || count>RescueCompactArchiveCodec.MaximumUnits/RescueCompactArchiveCodec.ChunkRecords+4)return false;
                    var entries=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);string previous=null;
                    for(int i=0;i<count;i++)
                    {
                        int size=reader.ReadUInt16();if(size<1 || size>1024 || size>stream.Length-stream.Position)return false;
                        string name=Utf8.GetString(reader.ReadBytes(size));
                        if(previous!=null && StringComparer.Ordinal.Compare(previous,name)>=0)return false;
                        entries.Add(name,ReadBlock(reader,RescueCompactArchiveCodec.MaximumEntryBytes));previous=name;
                    }
                    if(stream.Position!=stream.Length || !entries.TryGetValue("owned-workers",out var owned) || owned.Length!=EmptyOwned.Length)return false;
                    for(int i=0;i<owned.Length;i++)if(owned[i]!=EmptyOwned[i])return false;
                    if(!RescueCompactArchiveCodec.TryDecode(entries,out value.Pending,out value.Geometry,out _))return false;
                    state=value;return true;
                }
            }
            catch(InvalidDataException){return false;}catch(IOException){return false;}catch(ArgumentException){return false;}catch(OverflowException){return false;}
        }
        private static void WriteBlock(BinaryWriter writer,byte[] bytes){writer.Write(bytes.Length);writer.Write(bytes);}
        private static byte[] ReadBlock(BinaryReader reader,int maximum)
        {
            int size=reader.ReadInt32();
            if(size<0 || size>maximum || size>reader.BaseStream.Length-reader.BaseStream.Position)throw new InvalidDataException("Invalid rescue repair block.");
            return reader.ReadBytes(size);
        }
    }
}
