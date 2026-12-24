using System;
using System.Runtime.InteropServices;
using System.Threading;
using SHCDESE.Interop;

namespace DesyncTest
{
    internal sealed unsafe partial class NativeCapture
    {
        private readonly int[] oxCallTick=new int[BuildingChecksumSlots+1];
        private readonly int[] oxCallCount=new int[BuildingChecksumSlots+1];
        private int oxCandidatesDisabled;
        [ThreadStatic] private static OxSearch oxSearch;

        [StructLayout(LayoutKind.Sequential, Pack=1)]
        internal struct OxCandidate
        {
            public int Step,Ordinal,X,Y,Tile,Flags,Height,EffectiveHeight,ReferenceHeight,StructureSlot,StructureType,
                       Region,KeepRegion,Route,Decision,Tolerance,VegetationSlot,VegetationType,Special,Bypass;
        }

        internal struct OxSearch
        {
            internal NativeCapture Capture;
            internal int Tick,Slot,Owner,Global,Call,Ordinal,Expansion,Step,Pass;
            internal int Saved,Unknown,Qualified,Result,X,Y;
            internal byte* Building;
            internal OxCandidate Candidate;
        }

        internal OxSearch BeginOxSearch(byte* building,int slot,int ordinal,int expansion)
        {
            var previous=oxSearch;
            oxSearch=default;
            if(building==null||Volatile.Read(ref oxCandidatesDisabled)!=0)return previous;
            int tick=Tick;
            if(oxCallTick[slot]!=tick){oxCallTick[slot]=tick;oxCallCount[slot]=0;}
            oxSearch=new OxSearch{Capture=this,Tick=tick,Slot=slot,Building=building,Ordinal=ordinal,Expansion=expansion,
                Owner=*(ushort*)(building+0xD6),Global=*(int*)(building+0xD8),Call=++oxCallCount[slot]};
            return previous;
        }

        internal bool OxSearchActive => oxSearch.Capture==this;
        internal bool CandidateSitesAvailable => Volatile.Read(ref oxCandidatesDisabled)==0;
        internal void DisableOxCandidates() => Volatile.Write(ref oxCandidatesDisabled,1);

        internal void EndOxSearch(OxSearch previous,int* detail)
        {
            try
            {
                if(oxSearch.Capture!=this)return;
                FlushOxCandidate();
                detail[19]=oxSearch.Call;
                detail[20]=oxSearch.Step;
                detail[21]=oxSearch.Saved;
                detail[22]=oxSearch.Unknown;
                detail[23]=oxSearch.Result;
                detail[24]=oxSearch.X;
                detail[25]=oxSearch.Y;
                detail[28]=1;
            }
            finally{oxSearch=previous;}
        }

        internal void OxCandidateStep(int tile,int effectiveHeight,int referenceHeight,int keepRegion,int pass)
        {
            if(oxSearch.Capture!=this)return;
            FlushOxCandidate();
            ref OxSearch scope=ref oxSearch;
            scope.Pass=pass;
            byte* manager=Base+BuildingRecords-0x5C;
            var candidate=new OxCandidate{Step=++scope.Step,Ordinal=scope.Ordinal,Tile=tile,EffectiveHeight=effectiveHeight,
                ReferenceHeight=referenceHeight,KeepRegion=keepRegion,Tolerance=16,Route=-1,Special=-1,
                X=*(short*)(scope.Building+0xEE)+*(int*)(manager+0x31B7D0)-scope.Expansion,
                Y=*(short*)(scope.Building+0xF0)+*(int*)(manager+0x31B7D4)-scope.Expansion};
            if((uint)tile<GameTileManagerView.NativePackedTileCapacity)
            {
                candidate.Flags=((int*)(Base+0x48F71B0))[tile];
                candidate.Height=(Base+0x4DDD350)[tile];
                candidate.StructureSlot=((short*)(Base+0x4B6AA50))[tile];
                if(candidate.StructureSlot>=1&&candidate.StructureSlot<=BuildingChecksumSlots)
                    candidate.StructureType=*(ushort*)(Base+BuildingRecords+candidate.StructureSlot*BuildingRecordSize+0xD2);
                candidate.Region=((short*)(Base+0x50EC690))[tile];
                candidate.Bypass=((int*)(Base+0x2E4FE0))[(ushort)eStructs.STRUCT_OXEN_BASE];
                candidate.VegetationSlot=((short*)(Base+0x4ACE010))[tile];
                if(candidate.VegetationSlot>=1&&candidate.VegetationSlot<VegetationSlots)
                    candidate.VegetationType=*(short*)(Base+VegetationRva+candidate.VegetationSlot*VegetationStride+0x6A);
            }
            scope.Candidate=candidate;
        }

        internal void OxCandidateResult(int result,int kind)
        {
            if(oxSearch.Capture!=this||oxSearch.Candidate.Step==0)return;
            // Return registers of the calls inside BB3D0, before Vanilla tests them.
            if(kind==0)oxSearch.Candidate.Special=result&0xff;
            else oxSearch.Candidate.Route=result;
        }

        private void FlushOxCandidate()
        {
            ref OxSearch scope=ref oxSearch;
            var row=scope.Candidate;
            if(row.Step==0)return;
            scope.Candidate=default;
            if((uint)row.Tile<GameTileManagerView.NativePackedTileCapacity)
                row.Decision=ClassifyOxCandidate(scope.Pass,row.Flags,row.Special,row.EffectiveHeight,row.ReferenceHeight,
                    row.Tolerance,row.Region,row.KeepRegion,row.Route,row.Bypass);
            if(row.Decision==0)scope.Unknown++;
            if(row.Decision==5&&++scope.Qualified==Math.Max(1,scope.Ordinal))
            {
                scope.Result=scope.Pass==3?2:1;
                scope.X=row.X;
                scope.Y=row.Y;
            }
            if(Recorder.Record(new CaptureEvent{Kind=RecordKind.OxCandidate,Tick=scope.Tick,Phase=11,Opcode=-1,
                Player=scope.Owner,Command=scope.Call,Planned=scope.Expansion,Unit=scope.Slot,Global=scope.Global,Stage=scope.Pass},
                (IntPtr)(&row),sizeof(OxCandidate)))scope.Saved++;
        }

        internal static int ClassifyOxCandidate(int pass,int flags,int special,int height,int reference,int tolerance,
                                                int region,int keep,int route,int bypass)
        {
            if((flags&0x50501481)!=0)
            {
                if((flags&0x1000)==0)return 1;
                if(special<0)return 0;
                if(special==0)return 2;
            }
            if(reference>height+tolerance||reference<height-tolerance)return 3;
            if(pass==3)return region==0?4:5;
            if(keep==0||keep==region)return 5;
            if(route<0)return 0;
            return route!=0||bypass!=0?5:4;
        }
    }
}
