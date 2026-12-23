using System;
using System.Runtime.InteropServices;
using UnityEngine;
using CrusaderDE;
using M=Enums.eMappers;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        private const int Stone=1<<17,Iron=1<<19,River=1<<20,Pitch=1<<31;
        private const byte Foliage=1,Oasis=16,Thick=128;
        internal static bool GroundLocked(M mapper,int x,int y,int size,out int count,out int green,out int need)
            => SampleGround(mapper,x,y,size,out count,out green,out need,null);
        internal static bool SampleGround(M mapper,int x,int y,int size,out int count,out int green,out int need,byte[] cells)
        {
            int flag=mapper==M.MAPPER_QUARRY ? Stone : mapper==M.MAPPER_IRON_MINE ? Iron :
                mapper==M.MAPPER_PITCH_WORKINGS ? Pitch : 0;
            bool farm=mapper>=M.MAPPER_WHEATFARM && mapper<=M.MAPPER_CATTLEFARM;
            int side=farm ? (mapper<=M.MAPPER_HOPSFARM ? 9 : 10) : flag==Stone ? 6 : 4;
            count=green=0;
            need=farm ? side*side : flag==Stone ? 8 : flag==Iron ? 4 : flag==Pitch ? 1 : 0;
            if(need==0 || side!=size) return false;
            x-=side/2; y-=side/2;
            for(int row=y;row<y+side;row++)
            for(int col=x;col<x+side;col++)
            {
                if(!PlayableLocked(col,row)) return false;
                int index=I(0x402FF2C+12*row)+col;
                if((uint)index>=320800) return false;
                int flags=I(0x48F71B0+4*index);
                int pos=(row-y)*side+col-x;
                if(cells!=null) cells[pos]=0;
                if(!farm) { if((flags&flag)!=0) { count++; if(cells!=null) cells[pos]=2; } continue; }
                if((flags&River)!=0) continue;
                byte land=Marshal.ReadByte(image,0x405EDB0+0x9D2500+index);
                if(cells!=null) cells[pos]=(byte)((land&(Oasis|Thick))!=0?2:(land&Foliage)!=0?1:0);
                if((land&Oasis)!=0) green++;
                if((land&Thick)!=0) green++;
                if((land&Foliage)!=0) count++;
            }
            count+=green;
            return true;
        }
    }

    internal static partial class BuildingOrders
    {
        private static bool ground;
        private static int required;
        private static int groundSize;
        private static readonly byte[] cells=new byte[100];
        internal static bool GroundWarning(int x,int y)
        {
            if(!ground)return false;
            int col=x-location.x+groundSize/2,row=y-location.y+groundSize/2;
            if((uint)col>=groundSize || (uint)row>=groundSize)return false;
            byte contribution=cells[row*groundSize+col];
            return MissingGround(required,valueCount,greenCount,contribution);
        }
        internal static bool MissingGround(int minimum,int total,int green,int contribution)=>
            (total<minimum && contribution==0) || (minimum>=81 && green<50 && contribution<2);
        private static float refresh;
        private static Vector2Int location;
        private static M last;
        private static void Ground(EditorDirector editor,bool ui)
        {
            if(ui || dragging || pending.Count>0 || MainControls.instance==null || MainControls.instance.CurrentAction!=Build)
            { ground=false; return; }
            var m=(M)MainControls.instance.CurrentSubAction;
            if(!(m>=M.MAPPER_WHEATFARM && m<=M.MAPPER_CATTLEFARM) &&
                m!=M.MAPPER_QUARRY && m!=M.MAPPER_IRON_MINE && m!=M.MAPPER_PITCH_WORKINGS)
            { ground=false; return; }
            var p=editor.GetMapMousePos();
            if(last==m && p==location && ground && Time.unscaledTime<refresh) return;
            ground=false;
            if(Player()==0 || !WorldView.Begin()) return;
            int count,green,need;
            try
            {
                groundSize=WorldView.ScaleLocked((int)m);
                if(!WorldView.SampleGround(m,p.x,p.y,groundSize,out count,out green,out need,cells)) return;
            }
            finally { WorldView.End(); }
            last=m; location=p; refresh=Time.unscaledTime+.2f;
            valueCount=count;greenCount=green;
            required=need;ground=true;
        }
    }
}
