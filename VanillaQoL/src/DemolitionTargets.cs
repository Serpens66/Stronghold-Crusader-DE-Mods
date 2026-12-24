using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using S=Enums.eStructs;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal const int Storage=5, Forts=6, Walls=7, PitchTrap=8, Moat=9, Decor=10;
        private const int WallFlag=0x100,Stairs=0x800,PitchFlag=8,MoatFlag=0x40000000,Goods=2;
        private const int Projectile=0x2F7A680,PitchBase=0x6097BF4;
        private static int Byte(int rva)=>Marshal.ReadByte(image,rva);
        private static int Tile(int x,int y)
        {
            if(!PlayableLocked(x,y)) return -1;
            int t=I(0x402ff2c+12*y)+x;
            return (uint)t<320800?t:-1;
        }
        // 0xDF9D0 starts at distance one and walks four cardinal neighbours.
        // Include blocked paths too. The executing search can visit multiple tiles.
        private static bool ClearSearch(int x,int y,int except)
        {
            for(int dy=-3;dy<=3;dy++)
            for(int dx=Math.Abs(dy)-3;dx<=3-Math.Abs(dy);dx++)
            {
                int t=Tile(x+dx,y+dy);
                if(t<0 || t==except) continue;
                if((U(0x4F64CF0+2*t)&0x1000)!=0) return false;
                int id=U(0x4CF23F0+2*t);
                for(int n=0;id!=0 && n<9;n++)
                {
                    if(id>=10000) return false;
                    int p=Projectile+id*0xe8;
                    if((uint)(U(p+0x3e)-10)<6) return false;
                    id=U(p+0x32);
                }
            }
            return true;
        }

        // 9F410 scans the whole table, even entries absent from the fly chain.
        // Only accept one active decoration with no other candidate in reach.
        private static bool SingleDecoration(int t,int actor,ref Site s)
        {
            int count=I(Projectile+4);
            if(count<=1 || count>10000) return false;
            int id=U(0x4cf23f0+2*t);
            for(int n=0;id>0 && n<9;n++)
            {
                if(id>=count) return false;
                int p=Projectile+id*0xe8, type=U(p+0x3e);
                if((uint)(type-10)<6)
                {
                    if(U(p+0x3c)!=Alive || U(p+0x40)!=actor || I(p+0x60)!=t || s.Slot!=0) return false;
                    s.Type=-100-type; s.Slot=id; s.Global=I(p+0x44);
                }
                id=U(p+0x32);
            }
            if(s.Slot==0 || s.Global==0 || !ClearSearch(s.X,s.Y,t)) return false;
            for(int i=1;i<count;i++)
            {
                int p=Projectile+i*0xe8;
                if(i!=s.Slot && U(p+0x3c)==Alive && (uint)(U(p+0x3e)-10)<6 && I(p+0x60)==t) return false;
            }
            return true;
        }

        internal static bool Terrain(int x,int y,int actor,int mask,out Site s)
        {
            s=default;
            int t=Tile(x,y);
            if(t<=0) return false;
            int flags=I(0x48F71B0+4*t),display=U(0x4f64cf0+2*t);
            s=new Site{Id=-t,X=x,Y=y,Size=1};
            if((display&0x1000)!=0)
            {
                s.Kind=Decor;
                return (mask&(1<<Decor))!=0 && SingleDecoration(t,actor,ref s);
            }
            if((display&0x400)!=0 || (flags&Goods)!=0 || U(0x4b6aa50+2*t)!=0 || U(0x4c559b0+2*t)!=0) return false;
            switch(flags&(WallFlag|MoatFlag|PitchFlag))
            {
                case WallFlag:
                    s.Kind=(flags&Stairs)!=0?Forts:Walls;
                    s.Type=-s.Kind;
                    // 65830 can set this graphics bit after an adjacent wall is removed.
                    // Keep the low crenellation bit, stairs, height and all other flags.
                    const int CrenelatedHigh=1<<22;
                    s.Global=flags & ~CrenelatedHigh;
                    s.Slot=Byte(0x4ddd350+t);
                    return (mask&(1<<s.Kind))!=0 && (Byte(0x4e79d90+t)&7)+1==actor;
                case MoatFlag:
                    s.Kind=Moat; s.Type=-Moat;
                    s.Slot=U(0x5F011A0+2*t);
                    int m=0x5f9dbe0+16*s.Slot;
                    return (mask&(1<<Moat))!=0 && s.Slot>0 && s.Slot<64000 && I(m)==t &&
                        Byte(m+12)==actor && U(m+4)==x && U(m+6)==y;
                case PitchFlag:
                    if((mask&(1<<PitchTrap))==0) return false;
                    int count=I(0x60ab474);
                    if(count>4000) return false;
                    for(int i=1;i<count;i++)
                    {
                        int p=PitchBase+i*20;
                        if(I(p)!=t || U(p+8)==0) continue;
                        s.Kind=PitchTrap; s.Type=-PitchTrap; s.Slot=i; s.Global=I(p+4);
                        return s.Global!=0 && U(p+8)==actor && U(p+10)==x && U(p+12)==y && U(p+16)<=1;
                    }
                    return false;
                default:return false;
            }
        }

        // Cheap read-only first pass for large rectangles. No terrain work while idle.
        internal static unsafe void TerrainPlan(int x0,int y0,int x1,int y1,int actor,int mask,int only,List<Site> list,int limit)
        {
            if(mask==0) return;
            byte* data=(byte*)image;
            int wanted=((mask&((1<<Forts)|(1<<Walls)))!=0?WallFlag:0) |
                ((mask&(1<<PitchTrap))!=0?PitchFlag:0) | ((mask&(1<<Moat))!=0?MoatFlag:0);
            for(int y=y0;y<=y1 && list.Count<limit;y++)
            {
                int row=I(0x402ff2c+y*12);
                for(int x=x0;x<=x1 && list.Count<limit;x++)
                {
                    int t=row+x;
                    if((uint)t>=320800 || data[0x3a11ea4+y*800+x]==0) continue;
                    if((*(int*)(data+0x48f71b0+t*4)&wanted)==0 &&
                        ((mask&(1<<Decor))==0 || (*(ushort*)(data+0x4f64cf0+2*t)&0x1000)==0)) continue;
                    if(Terrain(x,y,actor,mask,out var s) && (only==0 || only==s.Type)) list.Add(s);
                }
            }
        }

        private static bool Inside(Site s,int left,int top,int right,int bottom)=>
            s.X>=left && s.Y>=top && s.X+s.Size-1<=right && s.Y+s.Size-1<=bottom;

        // C4290 follows a nonzero compound key, 12400 additionally walks the
        // gate perimeter (C0270 with width=1). Never enqueue a child separately.
        internal static bool Complete(ref Site s,int actor,int left,int top,int right,int bottom)
        {
            if(!Inside(s,left,top,right,bottom)) return false;
            int key=I(Buildings+s.Id*0x32c+0x2a8);
            List<int> parts=null;
            if(s.Type==(int)S.STRUCT_GATE_MAIN || s.Type==(int)S.STRUCT_GATE_INNER)
            {
                if(s.Size>13) return false;
                int offsets=0x2e3fa0+16*s.Size*(s.Size-1);
                for(int j=0;j<s.Size*4;j++)
                {
                    int id=BuildingAt(s.X+I(offsets+8*j),s.Y+I(offsets+8*j+4));
                    if(id<=0 || id>=BuildingLimit) continue;
                    int p=Buildings+id*0x32c;
                    if(U(p+0xd0)!=Alive || U(p+0xd2)!=(int)S.STRUCT_DRAWBRIDGE) continue;
                    if(!SiteLocked(id,actor,false,out var bridge) ||
                        !Inside(bridge,left,top,right,bottom)) return false;
                    bool seen=false;
                    if(parts!=null) for(int k=0;k<parts.Count;k+=5) seen|=parts[k]==-id;
                    if(seen) continue;
                    if(parts!=null && parts.Count>=10) return false;
                    int bridgeKey=I(p+0x2a8);
                    if(bridgeKey!=0 && bridgeKey!=key)
                        for(int n=1;n<BuildingLimit;n++)
                        {
                            int other=Buildings+n*0x32c;
                            if(n!=id && U(other+0xd0)!=0 && I(other+0x2a8)==bridgeKey) return false;
                        }
                    AddPart(ref parts,bridge);
                }
            }
            if(key!=0)
            {
                for(int i=1;i<BuildingLimit;i++)
                {
                    int p=Buildings+i*0x32c;
                    if(i==s.Id || U(p+0xd0)==0 || I(p+0x2a8)!=key) continue;
                    if(parts!=null && s.Type!=(int)S.STRUCT_GOODS_YARD &&
                        (-parts[0]==i || (parts.Count==10 && -parts[5]==i))) continue;
                    if(s.Type!=(int)S.STRUCT_GOODS_YARD || i<s.Id ||
                        !SiteLocked(i,actor,false,out var child) || child.Type!=s.Type ||
                        !Inside(child,left,top,right,bottom)) return false;
                    AddPart(ref parts,child);
                }
            }
            s.Slot=key;
            s.Parts=parts;
            return true;
        }
        static void AddPart(ref List<int> parts,Site child)
        {
            if(parts==null) parts=new List<int>();
            parts.Add(-child.Id); parts.Add(child.Global); parts.Add(child.X); parts.Add(child.Y); parts.Add(child.Size);
        }
        internal static bool Current(Site item,int actor,int left,int top,int right,int bottom,out Site live)
        {
            if(item.Id<0)
                return Terrain(item.X,item.Y,actor,1<<item.Kind,out live) && live.Slot==item.Slot && live.Id==item.Id;
            if(!SiteLocked(item.Id,actor,false,out live) || !Complete(ref live,actor,left,top,right,bottom) ||
                live.Slot!=item.Slot || (item.Parts?.Count??0)!=(live.Parts?.Count??0)) return false;
            if(item.Parts!=null)
                for(int i=0;i<item.Parts.Count;i++) if(item.Parts[i]!=live.Parts[i]) return false;
            return true;
        }

        internal static bool DeleteLocked(Site site,out int x,out int y)
        {
            x=site.X+site.Size/2; y=site.Y+site.Size/2;
            int t=Tile(x,y);
            if(t<0 || (site.Id<0 ? t!=-site.Id : U(0x4B6AA50+2*t)!=site.Id)) return false;
            if(site.Kind==Decor) return true; // SingleDecoration checked the neighbourhood under this lock.
            if(!ClearSearch(x,y,-1)) return false;
            if(site.Id<0) return true;
            if(I(0x60ad444)!=0 && (I(0x48f71b0+4*t)&(WallFlag|Goods))==WallFlag) return false;
            if(!Bare(site.X,site.Y,site.Size)) return false;
            var parts=site.Parts;
            if(parts!=null)
                for(int k=0;k<parts.Count;k+=5)
                    if(!Bare(parts[k+2],parts[k+3],parts[k+4])) return false;
            return true;
        }

        static bool Bare(int x,int y,int size)
        {
            for(int j=y;j<y+size;j++)
                for(int i=x;i<x+size;i++)
                {
                    int u=Tile(i,j);
                    if(u<0 || (U(0x4f64cf0+2*u)&0x1000)!=0) return false;
                }
            return true;
        }

        // Temporary local selectors only. Mapper 39 sets X, Y, tile and effective tile.
        internal struct CursorScope : IDisposable
        {
            private const int PitchSlot=0x3a11e0c,WallTile=0x3a11e1c,MoatMask=0x3a11e04,UnitSlot=0x3a11df0;
            private readonly int pitch,wall,moat,unit;
            internal CursorScope(Site s)
            {
                pitch=I(PitchSlot); wall=I(WallTile); moat=I(MoatMask); unit=I(UnitSlot);
                Set(s.Kind==PitchTrap?s.Slot:0,s.Id<0 && (s.Kind==Walls || s.Kind==Forts)?-s.Id:0,s.Kind==Moat?MoatFlag:0,0);
            }
            private static void Set(int p,int w,int m,int u)
            {
                Marshal.WriteInt32(image,PitchSlot,p);
                Marshal.WriteInt32(image,WallTile,w);
                Marshal.WriteInt32(image,MoatMask,m);
                Marshal.WriteInt32(image,UnitSlot,u);
            }
            public void Dispose()=>Set(pitch,wall,moat,unit);
        }
    }
}
