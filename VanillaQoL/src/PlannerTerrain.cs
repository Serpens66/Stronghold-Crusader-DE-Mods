global using eChimps = global::Enums.eChimps;
global using Canvas = Noesis.Canvas;
global using eMappers = global::Enums.eMappers;
using System;
using System.Collections.Concurrent;

namespace SHCDESE.Interop.Enums { internal enum ProjectileType : ushort { Brazier=0xE } }

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        static readonly int[] terrainRows=new int[800*3];
        static readonly byte[] terrainHeights=new byte[320800], playable=new byte[800*800];
        static bool ready;
        internal static void InvalidateTerrain()=>ready=false;
        internal static bool CaptureTerrain()
        {
            if(ready)return true;
            if(!Begin())return false;
            try{
                System.Runtime.InteropServices.Marshal.Copy(image+0x402ff2c,terrainRows,0,terrainRows.Length);
                System.Runtime.InteropServices.Marshal.Copy(image+0x4E2B870,terrainHeights,0,terrainHeights.Length);
                System.Runtime.InteropServices.Marshal.Copy(image+0x3A11EA4,playable,0,playable.Length);
                ready=true;
                return true;
            }finally{End();}
        }
        internal static int GroundIndex(int x,int y)=>
            ready && (uint)x<800 && (uint)y<800 && playable[y*800+x]!=0?terrainRows[y*3]+x:-1;
        internal static byte GroundHeight(int index)=>terrainHeights[index];
    }
}

namespace SHCDESE.API
{
    internal sealed class GameTileManagerAPI
    {
        internal const int MAX_HEIGHT=800,MAX_WIDTH=800;
        internal static readonly GameTileManagerAPI Instance=new GameTileManagerAPI();
        internal bool IsTileInsideMapBounds(int x,int y)=>(uint)x<800 && (uint)y<800;
        internal int GetTileId(int x,int y)=>VanillaQoL.WorldView.GroundIndex(x,y);
        internal bool IsValidTileId(int index)=>(uint)index<320800;
        // Both directions use the same validated native tile IDs captured for the preview.
        internal (int X,int Y) GetTileVectorFromId(int index)=>VanillaQoL.BuildingOrders.previewCells[index];
        internal byte GetTileDefaultHeight(int index)=>VanillaQoL.WorldView.GroundHeight(index);
    }
}

namespace Shared
{
    internal static class UnityMainThreadDispatch
    {
        static readonly ConcurrentQueue<Action> completed=new ConcurrentQueue<Action>();
        internal static void TryEnqueue(Action callback)=>completed.Enqueue(callback);
        internal static void Drain()
        {
            while(completed.TryDequeue(out var callback)) callback();
        }
    }
}
