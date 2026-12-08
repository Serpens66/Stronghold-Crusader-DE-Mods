using System;

namespace DesyncTest
{
    internal sealed unsafe partial class NativeCapture
    {
        private const int BuildingSnapshotSlotsPerBlock=500;
        internal const int BuildingSnapshotRowBytes=80;

        private void CaptureBuildingSnapshot(CaptureEvent frame,uint* checksums)
        {
            // Each block identifies its whole slot range even if it has no occupied rows.
            // The payload is independent of every other checkpoint and survives rotation.
            byte* buffer=stackalloc byte[BuildingSnapshotSlotsPerBlock*BuildingSnapshotRowBytes];
            frame.Kind=RecordKind.BuildingSnapshot;
            for(int first=1;first<=BuildingChecksumSlots;first+=BuildingSnapshotSlotsPerBlock)
            {
                int last=Math.Min(first+BuildingSnapshotSlotsPerBlock-1,BuildingChecksumSlots);
                byte* row=buffer;
                for(int slot=first;slot<=last;slot++)
                {
                    byte* building=Base+BuildingRecords+slot*BuildingRecordSize;
                    if(*(ushort*)(building+0xD0)==0&&*(uint*)(building+0xD8)==0&&checksums[slot]==0)continue;
                    *(ushort*)row=(ushort)slot;
                    byte* fields=row+sizeof(ushort);
                    CopyBuildingFields(building,ref fields);
                    row+=BuildingSnapshotRowBytes;
                }
                frame.Unit=first;
                frame.Global=last;
                Recorder.Record(frame,(IntPtr)buffer,(int)(row-buffer));
            }
        }

        // Keep the original byte offsets in the offline schema. The native checksum
        // table covers the rest of the record, including fields omitted from these rows.
        private static void CopyBuildingFields(byte* source,ref byte* destination)
        {
            CopyBuildingRange(source+0x58,ref destination,4); // Production timer
            CopyBuildingRange(source+0xD0,ref destination,12); // Status, type, owner, identity
            CopyBuildingRange(source+0xEE,ref destination,10); // Position and tile
            CopyBuildingRange(source+0xFC,ref destination,6); // Entrance cursor and coordinates
            CopyBuildingRange(source+0x10C,ref destination,2); // Health
            CopyBuildingRange(source+0x130,ref destination,4); // Stored goods
            CopyBuildingRange(source+0x192,ref destination,2); // Quarry state
            CopyBuildingRange(source+0x19A,ref destination,22); // Worker and siege crew links
            CopyBuildingRange(source+0x268,ref destination,6); // Ox identity and slot
            CopyBuildingRange(source+0x29A,ref destination,2); // Ox respawn cooldown
            CopyBuildingRange(source+0x2CA,ref destination,8); // Quarry and tether links
        }

        private static void CopyBuildingRange(byte* source,ref byte* destination,int length)
        {
            Buffer.MemoryCopy(source,destination,length,length);
            destination+=length;
        }
    }
}
