using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Iced.Intel;
using RedBird.X64.Extensions;
using SHCDESE.Interop;

namespace DesyncTest
{
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    internal struct WorkerAccessTrace
    {
        internal int ContextSlot,ContextGlobal,ContextTile,ContextRegion;
        internal int FirstRegion,SecondRegion,RegularCandidates,FallbackCandidates;
        internal int LastTile,LastTileRegion,RouteCalls,RejectedRoutes,LastRouteTile,LastRouteResult;
        internal uint CandidateDigest;

        internal void Visit(int tile,int region,int effectiveHeight,int referenceHeight,int origin,int pass)
        {
            if(pass==1)FirstRegion=origin;
            if(pass==2)SecondRegion=origin;
            if(pass==3)FallbackCandidates++;
            else RegularCandidates++;
            LastTile=tile;
            LastTileRegion=region;
            Mix(pass);
            Mix(tile);
            Mix(region);
            Mix(effectiveHeight);
            Mix(referenceHeight);
            Mix(origin);
        }

        internal void Result(int result,int kind)
        {
            if(kind==1)
            {
                RouteCalls++;
                if(result==0)RejectedRoutes++;
                LastRouteTile=LastTile;
                LastRouteResult=result;
            }
            Mix(kind==0?result&0xff:result);
        }

        private void Mix(int value) => CandidateDigest=unchecked((CandidateDigest^(uint)value)*16777619);
    }

    [StructLayout(LayoutKind.Sequential, Pack=1)]
    internal struct FarmEntranceTrace
    {
        internal int BuildingType,BuildingX,BuildingY,StockRegion,Requested,Expansion;
        internal int BeforeX,BeforeY,AfterX,AfterY,Result;
        internal int FirstTile,FirstTileRegion,FirstFlags,FirstHeight,FirstReferenceHeight,FirstRouteResult;
        internal WorkerAccessTrace Search;
    }

    internal sealed unsafe partial class NativeHooks
    {
        private const int FarmConstructorSite=0xB4D08,FarmRecheckSite=0xC92BD;
        [ThreadStatic] private static NativeHooks farmAccessOwner;
        [ThreadStatic] private static FarmEntranceTrace farmAccess;
        private volatile bool farmAccessDisabled;

        internal static bool IsFarmEntranceSite(Site site) => site.Rva==FarmConstructorSite||site.Rva==FarmRecheckSite;

        internal static void EmitFarmEntrance(Assembler assembler,ReadOnlySpan<Instruction> original,ulong target,ulong observer)
        {
            if(original.IsEmpty||original[original.Length-1].FlowControl!=FlowControl.Call||
                original[original.Length-1].NearBranchTarget!=target)
                throw new InvalidOperationException("Expected the audited farm entrance call.");
            for(int i=0;i<original.Length-1;i++)assembler.AddInstruction(original[i]);
            assembler.AddUnrestrictedCall(observer);
        }

        private Dictionary<int,ulong> PrepareFarmEntrances()
        {
            var original=Marshal.GetDelegateForFunctionPointer<Entrance>((IntPtr)(long)(module+0xBB3D0));
            Entrance constructor=(p,b,o,e)=>ObserveFarmCall(original,p,b,o,e,1);
            Entrance recheck=(p,b,o,e)=>ObserveFarmCall(original,p,b,o,e,2);
            delegates.Add(original);
            delegates.Add(constructor);
            delegates.Add(recheck);
            return new Dictionary<int,ulong>{
                [FarmConstructorSite]=(ulong)Marshal.GetFunctionPointerForDelegate(constructor).ToInt64(),
                [FarmRecheckSite]=(ulong)Marshal.GetFunctionPointerForDelegate(recheck).ToInt64()};
        }

        private int ObserveFarmCall(Entrance original,IntPtr manager,int slot,int ordinal,int expansion,int caller)
        {
            if(farmAccessDisabled||!capture.CandidateSitesAvailable||
                !capture.TryBeginFarmAccess(manager,slot,ordinal,expansion,out var trace,out int player,out int global))
                return original(manager,slot,ordinal,expansion);
            var previousOwner=farmAccessOwner;
            var previousTrace=farmAccess;
            farmAccessOwner=this;
            farmAccess=trace;
            Interlocked.Increment(ref *(int*)oxDemand);
            try
            {
                int result=original(manager,slot,ordinal,expansion);
                try{capture.EndFarmAccess(slot,player,global,caller,result,ref farmAccess);}
                catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                return result;
            }
            finally
            {
                Interlocked.Decrement(ref *(int*)oxDemand);
                farmAccessOwner=previousOwner;
                farmAccess=previousTrace;
            }
        }

        private void VisitFarmCandidate(int tile,int height,int reference,int origin,int pass)
        {
            int region=capture.WorkerTileRegion(tile);
            if(farmAccess.FirstTile<0)
            {
                farmAccess.FirstTile=tile;
                farmAccess.FirstTileRegion=region;
                farmAccess.FirstFlags=capture.FarmTileFlags(tile);
                farmAccess.FirstHeight=height;
                farmAccess.FirstReferenceHeight=reference;
            }
            farmAccess.Search.Visit(tile,region,height,reference,origin,pass);
        }

        private void RecordFarmCandidateResult(int value,int kind)
        {
            if(kind==1&&farmAccess.Search.RegularCandidates==1&&farmAccess.Search.FallbackCandidates==0)
                farmAccess.FirstRouteResult=value;
            farmAccess.Search.Result(value,kind);
        }
    }

    internal sealed unsafe partial class NativeCapture
    {
        internal WorkerAccessTrace BeginWorkerAccess()
        {
            int context=*(int*)(Base+0x9302C4);
            var unit=ReadWorker(context);
            int tile=unit==null?-1:*(int*)((byte*)unit+0xD0);
            return new WorkerAccessTrace
            {
                ContextSlot=context,ContextGlobal=unit==null?0:unchecked((int)unit->r_GlobalId),
                ContextTile=tile,ContextRegion=WorkerTileRegion(tile),FirstRegion=-1,SecondRegion=-1,
                LastTile=-1,LastTileRegion=-1,LastRouteTile=-1,LastRouteResult=-1,CandidateDigest=2166136261
            };
        }

        internal int WorkerTileRegion(int tile) => (uint)tile<GameTileManagerView.NativePackedTileCapacity
            ? ((short*)(Base+RegionGridRva))[tile] : -1;

        internal int FarmTileFlags(int tile) => (uint)tile<GameTileManagerView.NativePackedTileCapacity
            ? ((int*)(Base+0x48F71B0))[tile] : 0;

        internal bool TryBeginFarmAccess(IntPtr manager,int slot,int ordinal,int expansion,
                                         out FarmEntranceTrace trace,out int player,out int global)
        {
            trace=default;
            player=global=0;
            if(!Active||(byte*)manager!=Base+BuildingRecords-0x5C||slot<1||slot>BuildingChecksumSlots)return false;
            byte* record=Base+BuildingRecords+slot*BuildingRecordSize;
            var type=(eStructs)(*(ushort*)(record+0xD2));
            if(type!=eStructs.STRUCT_APPLEFARM&&type!=eStructs.STRUCT_CATTLEFARM)return false;
            player=*(ushort*)(record+0xD6);
            global=*(int*)(record+0xD8);
            if(player<1||player>8||global==0)return false;
            trace=new FarmEntranceTrace{
                BuildingType=(int)type,BuildingX=*(short*)(record+0xEE),BuildingY=*(short*)(record+0xF0),
                StockRegion=WorkerTileRegion(*(int*)(Base+0x379AFB0+player*0x583C)),Requested=ordinal,Expansion=expansion,
                BeforeX=*(short*)(record+0xFE),BeforeY=*(short*)(record+0x100),
                FirstTile=-1,FirstTileRegion=-1,FirstRouteResult=-1,Search=BeginWorkerAccess()};
            return true;
        }

        internal void EndFarmAccess(int slot,int player,int global,int caller,int result,ref FarmEntranceTrace trace)
        {
            ReadEntrance(slot,out trace.AfterX,out trace.AfterY);
            trace.Result=result;
            var payload=trace;
            Recorder.Record(new CaptureEvent{Kind=RecordKind.FarmEntrance,Tick=Tick,Phase=11,Opcode=-1,
                Player=player,Unit=slot,Global=global,Stage=caller,Command=trace.Requested,Planned=trace.Expansion},
                (IntPtr)(&payload),sizeof(FarmEntranceTrace));
        }
    }
}
