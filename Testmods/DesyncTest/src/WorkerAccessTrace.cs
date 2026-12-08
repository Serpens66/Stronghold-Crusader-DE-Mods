using System.Runtime.InteropServices;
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
    }
}
