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
        private static string ground;
        private static int groundSize;
        private static readonly byte[] cells=new byte[100];
        private static void Dot(Camera camera,GameMap world,int x,int y,Color color)
        {
            world.mapGameTileToTilemapCoord(x,y,out int u,out int v);
            if(world.getMapTile(u,v)==null) return;
            var point=MainControls.instance.getCellCentre(u,v);
            point.y+=world.getLandHeight(u,v);
            var p=camera.WorldToScreenPoint(point);
            if(p.z<=0) return;
            var old=GUI.color;
            GUI.color=color;
            GUI.DrawTexture(new Rect(p.x-3,Screen.height-p.y-3,6,6),Texture2D.whiteTexture);
            GUI.color=old;
        }
        private static void DrawGround()
        {
            var camera=Camera.main;
            if(camera==null || GameMap.instance==null || MainControls.instance==null) return;
            for(int i=0;i<groundSize*groundSize;i++)
                Dot(camera,GameMap.instance,location.x+i%groundSize-groundSize/2,location.y+i/groundSize-groundSize/2,
                    cells[i]==2 ? Color.green : cells[i]==1 ? Color.yellow : Color.red);
        }
        private static float refresh;
        private static Vector2Int location;
        private static M last;
        private static void Ground(EditorDirector editor,bool ui)
        {
            if(ui || dragging || pending.Count>0 || MainControls.instance==null || MainControls.instance.CurrentAction!=Build)
            { ground=null; return; }
            var m=(M)MainControls.instance.CurrentSubAction;
            if(!(m>=M.MAPPER_WHEATFARM && m<=M.MAPPER_CATTLEFARM) &&
                m!=M.MAPPER_QUARRY && m!=M.MAPPER_IRON_MINE && m!=M.MAPPER_PITCH_WORKINGS)
            { ground=null; return; }
            var p=editor.GetMapMousePos();
            if(last==m && p==location && ground!=null && Time.unscaledTime<refresh) return;
            ground=null;
            if(Player()==0 || !WorldView.Begin()) return;
            int count,green,need;
            try
            {
                groundSize=WorldView.ScaleLocked((int)m);
                if(!WorldView.SampleGround(m,p.x,p.y,groundSize,out count,out green,out need,cells)) return;
            }
            finally { WorldView.End(); }
            last=m; location=p; refresh=Time.unscaledTime+.2f;
            bool de=FatControler.locale=="dede";
            string name=m==M.MAPPER_QUARRY ? (de?"Stein":"Stone") : m==M.MAPPER_IRON_MINE ?
                (de?"Eisen":"Iron") : m==M.MAPPER_PITCH_WORKINGS ? (de?"Pech":"Pitch") : (de?"Bewuchs":"Cover");
            ground=name+" "+count+"/"+need+(need>=81 ? (de?"   Grün ":"   Green ")+green+"/50" : "");
        }
    }
}
