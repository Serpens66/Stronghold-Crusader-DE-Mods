using System;
using System.Collections.Generic;
using CrusaderDE;
using HarmonyLib;

namespace VanillaQoL
{
    // Director consumes this transient render array separately from MPChores.
    // Restore every changed element before returning the buffer to the pool.
    internal static class MapGraphics
    {
        private struct Edit { internal int At; internal short Old; }
        private static readonly List<Edit> undo=new List<Edit>();
        private static bool failed;

        internal static void Install()
        {
            Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap),"processTestMap",new[]{
                typeof(short[]),typeof(int),typeof(EngineInterface.PlayState),typeof(byte[])}),
                prefix:new HarmonyMethod(typeof(MapGraphics),nameof(Prepare)),
                finalizer:new HarmonyMethod(typeof(MapGraphics),nameof(Restore)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix:new HarmonyMethod(typeof(WorldView),nameof(WorldView.Reset)));
        }

        private static void Change(short[] data,int at,short value)
        {
            if(data[at]==value) return;
            undo.Add(new Edit { At=at, Old=data[at] });
            data[at]=value;
        }

        private static void Prepare(short[] sourceMap,int numElements,EngineInterface.PlayState state,out bool __state)
        {
            __state=false;
            if(failed || sourceMap==null || state==null || undo.Count!=0) return;
            int count=sourceMap.Length/21;
            if(numElements>=0) count=Math.Min(numElements,count);
            try
            {
                for(int p=0;p<count*21;p+=21)
                {
                    int kind=sourceMap[p];
                    if(kind<0) break;
                    // Short 7 of the 21-short ground record becomes GameMapTile.floatColour.
                    // Dark construction cells alone may be replaced. Preserve Vanilla obstacle red.
                    if(kind==0 && sourceMap[p+7]==62 && BuildingOrders.GroundWarning(sourceMap[p+1],sourceMap[p+2]))
                    {
                        __state=true;
                        Change(sourceMap,p+7,60);
                    }
                    if(kind==0 && sourceMap[p+3]==0x95 && sourceMap[p+11]==0 && sourceMap[p+13]==0)
                    {
                        if(!WorldView.Begin()) continue;
                        bool missing;
                        try { missing=WorldView.RuinLocked(sourceMap[p+1],sourceMap[p+2]); }
                        finally { WorldView.End(); }
                        if(!missing) continue;
                        __state=true;
                        Change(sourceMap,p+11,9);
                        Change(sourceMap,p+12,1);
                    }
                    else if(kind==4 && sourceMap[p+5]==19 && sourceMap[p+3]>0)
                    {
                        int id=sourceMap[p+10]+10000*sourceMap[p+19]-19*WorldView.BuildingLimit;
                        if(!WorldView.Begin()) continue;
                        short alpha;
                        try { alpha=WorldView.TannerLocked(id,sourceMap[p+4],sourceMap[p+11],state.game_time); }
                        finally { WorldView.End(); }
                        __state=true;
                        Change(sourceMap,p+11,alpha);
                    }
                }
            }
            catch(Exception e){ failed=true; Plugin.Log.LogError(e); }
        }

        private static void Restore(short[] sourceMap,bool __state)
        {
            if(!__state) return;
            foreach(var edit in undo) sourceMap[edit.At]=edit.Old;
            undo.Clear();
        }
    }
}
