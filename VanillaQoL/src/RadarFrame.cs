using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        private static bool PointLocked(int packed,out PingPoint point)
        {
            point=default;
            if(packed<=0 || packed>=320800) return false;
            int y=U(0x3AAE2A4+2*packed);
            if(y>=800) return false;
            int x=packed-I(0x402FF2C+12*y);
            point=new PingPoint(x,y);
            return (uint)x<800;
        }

        // MemoryBuffers.returnBuffer runs under the engine lock for the writer.
        internal static bool RadarLocked(out RadarProjection projection)
        {
            projection=default;
            if(image==IntPtr.Zero || sync==null || !Monitor.IsEntered(sync)) return false;
            int w=I(0x3496264);
            var table=Marshal.ReadIntPtr(image,0x3496290);
            if(w<8 || w>800 || table==IntPtr.Zero) return false;
            int left=w/8,right=w*3/8,top=w/4 & ~1,bottom=w*3/4 & ~1,middle=w/2 | 1;
            int Tile(int col,int row)=>Marshal.ReadInt32(table,4*(row*w+col));
            if(!PointLocked(Tile(left,top),out var a) || !PointLocked(Tile(right,top),out var b) ||
                !PointLocked(Tile(left,bottom),out var c) || !PointLocked(Tile(right,bottom),out var d) ||
                !PointLocked(Tile(w/4,middle),out var odd) ||
                !RadarProjection.TryFit(a,b,c,2*left+1,top,2*(right-left),bottom-top,w,w,out var fitted)) return false;
            var corner=fitted.Pixel(d.X,d.Y);
            return Math.Abs(corner.X-2*right-1)<.01 && Math.Abs(corner.Y-bottom)<.01 &&
                fitted.TryAlignPixelCenters(odd,2*(w/4),middle,out projection);
        }
    }

    internal sealed class RadarFrame
    {
        private static readonly ConditionalWeakTable<byte[],RadarFrame> frames=new ConditionalWeakTable<byte[],RadarFrame>();
        private bool valid;
        private RadarProjection value;
        internal static bool Ready;
        internal static RadarProjection Displayed;

        internal static void Install()
        {
            Plugin.Patches.Patch(AccessTools.Method(typeof(MemoryBuffers),"returnBuffer"),
                prefix:new HarmonyMethod(typeof(RadarFrame),nameof(Capture)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix:new HarmonyMethod(typeof(RadarFrame),nameof(Reset)));
        }
        private static void Reset() => Ready=false;

        private static void Capture(MemoryBuffers.MemBuffer __0)
        {
            if(__0==null || !__0.beingFilled || __0.radarMap==null) return;
            if(!frames.TryGetValue(__0.radarMap,out var frame))
                frames.Add(__0.radarMap,frame=new RadarFrame());
            frame.valid=WorldView.RadarLocked(out frame.value);
        }
        internal static void Upload(byte[] pixels)
        {
            if(pixels==null) return;
            Ready=false;
            if(!frames.TryGetValue(pixels,out var frame) || !frame.valid) return;
            Displayed=frame.value;
            Ready=true;
        }
    }
}
