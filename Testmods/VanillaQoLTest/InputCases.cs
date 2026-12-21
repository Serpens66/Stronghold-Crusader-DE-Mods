using System.Collections.Generic;
using System;
using System.Runtime.InteropServices;
using CrusaderDE;
using UnityEngine;
using HarmonyLib;

public sealed partial class Probe
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DisplayGroups(IntPtr units,IntPtr output);
    static unsafe void InputCases(byte* image)
    {
        foreach(int site in new[]{0x186382,0x90729,0x8fa31,0x8fc08})
        {
            Check(image[site]==0xe9,"site "+site.ToString("X"));
            int dest=site+5+*(int*)(image+site+1);
            var expected=(byte[])AccessTools.Method(AccessTools.TypeByName("VanillaQoL.LocalInputSites"),"Code").Invoke(null,new object[]{site,dest});
            var actual=new byte[expected.Length];
            Marshal.Copy((IntPtr)(image+dest),actual,0,actual.Length);
            Check(BitConverter.ToString(actual)==BitConverter.ToString(expected),"stub");
            Note("stub "+site.ToString("X")+" "+dest.ToString("X")+" "+BitConverter.ToString(actual).Replace("-",""));
        }
        int Read(int p)=>*(int*)(image+p);
        void Set(int p,int v)=>*(int*)(image+p)=v;
        int[] fields={0x67e8414,0x67e8410,0x60ad548,0x60ad54c,0x60ad590,0x7cc673c};
        int[] old=Array.ConvertAll(fields,Read);
        try
        {
            Set(fields[0],1); Set(fields[1],1);
            EngineInterface.GameAction(Enums.GameActionCommand.Troops_AttackHere,0,0);
            Note("attack activation="+Read(fields[0])+","+Read(fields[1]));
            Check(Read(fields[0])==5 && Read(fields[1])==5,"activate");
            EngineInterface.GameAction(Enums.GameActionCommand.Troops_AttackHere,0,0);
            Check(Read(fields[0])==1 && Read(fields[1])==1 && Read(fields[2])==0 && Read(fields[3])==107,"toggle");
        }
        finally {for(int i=0;i<fields.Length;i++) Set(fields[i],old[i]);}
        var hud=Marshal.GetDelegateForFunctionPointer<DisplayGroups>((IntPtr)(image+0x186300));
        byte* scratch=stackalloc byte[8192];
        int slot=1;
        while(slot<10000 && *(short*)(image+0x67e8400+slot*0x490+0x6e4)!=2) slot++;
        Check(slot<10000,"active slot");
        int u=0x67e8400+slot*0x490,group=0x36d78d0+9999*8;
        fields=new[]{group,group+4,u+0x918,u+0x922,u+0x9ca,u+0x987};
        old=Array.ConvertAll(fields,Read);
        try
        {
            foreach(int state in new[]{1,109,109,110,1})
            {
                bool full=state==109 && Read(u+0x918)==109;
                bool mismatch=state==1 && Read(u+0x918)==110;
                Set(group,slot); Set(group+4,Read(u+0x6f0)+(mismatch?1:0));
                Set(u+0x918,state); Set(u+0x922,1); Set(u+0x9ca,1); Set(u+0x987,full?1:0);
                hud((IntPtr)(image+0x67e8400),(IntPtr)scratch);
                Check(Read(group)==(full || state==110 || mismatch?-1:slot),"group state "+state+" "+full);
            }
        }
        finally {for(int i=0;i<fields.Length;i++) Set(fields[i],old[i]);}
        Note("PASS attack toggle and five native group cases");
    }

    static unsafe void TerrainCases(byte* image,int x,int y)
    {
        int Read(int p)=>*(int*)(image+p);
        int tile=Read(0x402ff2c+12*y)+x;
        Check(tile>0 && tile<320799 && (int)World("BuildingAt",x,y)==0,"test tile");
        int flags=0x48f71b0+4*tile,disp=0x4f64cf0+2*tile,fly=0x4cf23f0+2*tile,units=0x4c559b0+2*tile;
        int pitch=0x6097bf4+20,moat=0x5f9dbe0+16,prop=0x2f7a680+232;
        var writes=new List<Action>();
        void Set(int p,int v)
        {
            int before=Read(p);
            writes.Add(()=>*(int*)(image+p)=before);
            *(int*)(image+p)=v;
        }
        void Restore(){for(int i=writes.Count-1;i>=0;i--) writes[i]();writes.Clear();}
        object Query(int actor=1)
        {
            object[] a={x,y,actor,~0,null};
            return (bool)World("Terrain",a)?a[4]:null;
        }
        bool Allowed(object obj)=> (bool)World("DeleteLocked",new object[]{obj,0,0});
        try
        {
            bool Admit(int actor,int recipient,int good,int amount,int reserve,int limit)=>
                (bool)World("CanDeliverLocked",actor,recipient,good,amount,reserve,limit);
            int wood=Read(0x379b2a8+0x583c);
            Check(wood>0 && Admit(1,2,2,1,wood-1,0) && !Admit(1,2,2,1,wood,0),"delivery stock");
            Check(!Admit(1,1,2,1,0,0) && !Admit(2,1,2,1,0,0),"delivery actor");
            Set(0x379b2a0+0x583c+7*4,5);
            Set(0x379b2a0+2*0x583c+7*4,9);
            Check(Admit(1,2,8,1,0,10) && !Admit(1,2,8,1,0,9),"pitch stock alias");
            Restore();
            // Never submit an order in this fixture. Leave adjacent bytes unchanged.
            int entry=0x8574320+0xb0c01;
            for(int i=0;i<500;i++)
            {
                int p=entry+i*0x500;
                Set(p,(Read(p)&~255)|(i<15?0:1));
            }
            Check(!Admit(1,2,2,1,0,0),"15 free slots");
            Set(entry+15*0x500,Read(entry+15*0x500)&~255);
            Check(Admit(1,2,2,1,0,0),"16 free slots");
            Restore();
            Note("PASS delivery actor, native stock, pitch alias, 15/16 queue reserve");
            foreach(int kind in new[]{6,7,8,9,10})
            {
                Set(flags,kind==6?0x900:kind==7?0x100:kind==8?8:kind==9?0x40000000:0);
                Set(disp,0);Set(fly,0);Set(units,0);Set(0x4e79d90+tile,0);
                if(kind==8){Set(0x60ab474,2);Set(pitch,tile);Set(pitch+4,42);Set(pitch+8,1|(x<<16));Set(pitch+12,y);Set(pitch+16,0);}
                if(kind==9){Set(0x5f011a0+2*tile,1);Set(moat,tile);Set(moat+4,x|(y<<16));Set(moat+12,1);}
                if(kind==10){Set(disp,0x1000);Set(fly,1);Set(prop+0x32,0);Set(prop+0x3c,2|(10<<16));Set(prop+0x40,1);Set(prop+0x44,42);Set(prop+0x60,tile);Set(0x2f7a684,2);}
                object target=Query();
                Check(target!=null && (int)AccessTools.Field(target.GetType(),"Kind").GetValue(target)==kind && Allowed(target),"terrain "+kind);
                Check(Query(2)==null,"foreign "+kind);
                if(kind==7)
                {
                    int Identity(object o)=>(int)AccessTools.Field(o.GetType(),"Global").GetValue(o);
                    Set(flags,0x300);
                    object crenel=Query();
                    Set(flags,0x400300);
                    Note("wall graphics old="+Identity(target)+" new="+Identity(Query()));
                    Check(Identity(crenel)==Identity(Query()) && Identity(target)!=Identity(crenel),"wall graphics vs changed wall");
                    Set(flags,0x100);
                }
                if(kind!=10)
                {
                    Set(disp+2,0x1000);
                    Check(!Allowed(target),"neighbour decoration");
                    Set(disp+2,0);Set(disp,0x400);Check(Query()==null,"pending");
                    Set(disp,0);Set(units,1);Check(Query()==null,"occupied");
                }
                Restore();
            }
            int gate=3998,bridge=3999;
            int g=0x64ccc0c+gate*0x32c,b=0x64ccc0c+bridge*0x32c;
            void Building(int p,int type,int px,int py,int size)
            {
                Check((Read(p+0xd0)&65535)==0,"free building record");
                Set(p+0xd0,2|(type<<16)); Set(p+0xd6,1); Set(p+0xd8,p);
                Set(p+0xee,px|(py<<16)); Set(p+0xf8,size); Set(p+0x2a8,987654);
            }
            Building(g,(int)Enums.eStructs.STRUCT_GATE_MAIN,x,y,3);
            Building(b,(int)Enums.eStructs.STRUCT_DRAWBRIDGE,x+1,y-1,1);
            Set(0x4b6aa50+2*(Read(0x402ff2c+12*(y-1))+x+1),bridge);
            object[] root={gate,1,false,null};
            Check((bool)World("SiteLocked",root),"gate");
            object[] pair={root[3],1,x,y-1,x+2,y+2};
            Check((bool)World("Complete",pair),"complete bridge");
            pair[3]=y;Check(!(bool)World("Complete",pair),"missing bridge");
            pair[3]=y-1;Set(b+0xd6,2);
            Check(!(bool)World("Complete",pair),"foreign bridge");
            Restore();
            Note("PASS gate perimeter, excluded and foreign bridge");
            Note("PASS terrain categories 6-10, owner, pending, occupant and nearby decoration");
        }
        finally {Restore();}
    }
    private delegate long PitchTarget(IntPtr map,short player,int x,int y);
    private delegate void GroundTarget(IntPtr map,int player,int a,int b,int c,int d,int e,int f);
    static int storageGlobal,towerGlobal;
    static int[] roots=new int[11];
    static int[] xy=new int[11];
    static unsafe bool More(byte* image,int tick)
    {
        int Read(int p)=>*(int*)(image+p);
        int U(int p)=>*(ushort*)(image+p);
        var editor=EditorDirector.instance;
        if(step==102)
        {
            var map=(IntPtr)(image+0x405edb0);
            var wall=Marshal.GetDelegateForFunctionPointer<GroundTarget>((IntPtr)(image+0x6f230));
            var pitch=Marshal.GetDelegateForFunctionPointer<PitchTarget>((IntPtr)(image+0x59380));
            var moat=Marshal.GetDelegateForFunctionPointer<GroundTarget>((IntPtr)(image+0x6fe90));
            int tx=origin.x+4,ty=origin.y+12;
            EngineInterface.PlaceMapperItem((int)Enums.eMappers.MAPPER_TOWER1,tx,ty,0,1,true,true,0);
            int size=Read(0x60ad460);
            Note("tower size="+size);
            Check(size>=1 && size<=8,"tower size");
            var tower=Marshal.GetDelegateForFunctionPointer<GroundTarget>((IntPtr)(image+0x6d580));
            // Fixture only. Require an empty square before placing the tower.
            for(int y=ty-size/2;y<=ty+size/2;y++)
            for(int x=tx-size/2;x<=tx+size/2;x++)
                Check((int)World("BuildingAt",x,y)==0 && U(0x4c559b0+2*(Read(0x402ff2c+12*y)+x))==0,"empty tower square");
            int prior=Read(0x60ad4a8);
            try
            {
                *(int*)(image+0x60ad4a8)=1;
                tower(map,1,tx-size/2,ty-size/2,(int)Enums.eMappers.MAPPER_TOWER1,size,0,1);
            }
            finally { *(int*)(image+0x60ad4a8)=prior; }
            for(int j=0;j<3;j++)
            {
                int fx=origin.x+4,fy=origin.y+j*4;
                int tile=Read(0x402ff2c+12*fy)+fx;
                Check((int)World("BuildingAt",fx,fy)==0 && U(0x4c559b0+2*tile)==0,"free fixture");
                if(j==0) wall(map,1,fx,fy,fx,fy,(int)Enums.eMappers.MAPPER_WALL,1);
                if(j==1) pitch(map,1,fx,fy);
                if(j==2)
                {
                    image[0x4ddd350+tile]=8;
                    image[0x4e2b870+tile]=8;
                    moat(map,1,tile,fy,1,0x40000000,2,0);
                }
                Note("fixture "+j+" flags="+Read(0x48f71b0+4*tile).ToString("X")+" task="+U(0x5f011a0+2*tile));
            }
            int built=(int)World("BuildingAt",tx,ty);
            Note("created tower slot="+built+" state="+U(0x64ccc0c+built*0x32c+0xd0)+" type="+U(0x64ccc0c+built*0x32c+0xd2));
            step=116;until=tick+24;return false;
        }
        if(step==116)
        {
            step=102;
            for(int i=1;i<4000;i++)
            {
                int p=0x64ccc0c+0x32c*i;
                if(U(p+0xd0)!=2 || U(p+0xd6)!=1) continue;
                var type=(Enums.eStructs)U(p+0xd2);
                int kind=(int)World("Category",type);
                if(kind!=5 && kind!=6) continue;
                int x=U(p+0xee),y=U(p+0xf0);
                Note("existing "+type+" #"+i+" size "+Read(p+0xf8)+" key "+Read(p+0x2a8)+" xy "+x+","+y);
                if(roots[kind]==0 && type!=Enums.eStructs.STRUCT_DRAWBRIDGE && !(bool)World("BlockedLocked",1,x,y))
                {roots[kind]=i;xy[kind]=x+y*800;}
            }
            int[] counts=new int[11];
            for(int y=430;y<485;y++)
            for(int x=640;x<690;x++)
            {
                if(image[0x3a11ea4+y*800+x]==0) continue;
                int t=Read(0x402ff2c+y*12)+x;
                if(t<=0 || t>=320800 || ((Read(0x48f71b0+t*4)&0x40000108)==0 && (U(0x4f64cf0+t*2)&0x1000)==0)) continue;
                object[] a={x,y,1,~0,null};
                if(!(bool)World("Terrain",a)) continue;
                var site=a[4];
                int kind=(int)AccessTools.Field(site.GetType(),"Kind").GetValue(site);
                counts[kind]++;
                if(roots[kind]!=0 || (bool)World("BlockedLocked",1,x,y) || !(bool)World("DeleteLocked",new object[]{site,0,0})) continue;
                roots[kind]=-t;xy[kind]=x+y*800;
            }
            Note("existing ground "+string.Join(",",counts));
            editor.placeBuildingInteraction(Enums.eMappers.MAPPER_DELETE);
        }
        else
        {
            int k=(step-103)/2+6;
            if(k>11)
            {
                for(int category=5;category<=10;category++) Check(roots[category]!=0,"missing live category "+category);
                return true;
            }
            if(k==11)k=5;
            int id=roots[k],x=xy[k]%800,y=xy[k]/800;
            if(id!=0 && (step&1)==1)
            {
                if(k==6)towerGlobal=Read(0x64ccc0c+0x32c*id+0xd8);
                if(k==5)storageGlobal=Read(0x64ccc0c+0x32c*id+0xd8);
                int d=k==5?5:id>0?Read(0x64ccc0c+0x32c*id+0xf8):1;
                Vector2Int point=new Vector2Int(x,y);
                var end=point+new Vector2Int(Math.Max(1,d-1),d-1);
                Call("Start",6,0,point);
                var type=AccessTools.TypeByName("VanillaQoL.BuildingOrders");
                AccessTools.Field(type,"end").SetValue(null,end);
                AccessTools.Field(type,"sameType").SetValue(null,true);
                Call("PlanLocked");
                var list=(System.Collections.IList)Field("BuildingOrders","pending");
                Note("live category="+k+" id="+id+" xy="+point+" count="+list.Count);
                if(list.Count==0 || (int)AccessTools.Field(list[0].GetType(),"Id").GetValue(list[0])!=id)
                { Call("Cancel"); roots[k]=0; }
                else
                {
                    Check(list.Count==1,"unique target");
                    Note("allow="+World("DeleteLocked",new object[]{list[0],0,0})+" near="+World("BlockedLocked",1,x,y)+" center="+World("BuildingAt",x+d/2,y+d/2)+" flat="+Read(0x60ad444));
                    Call("Finish",end);Call("Pump");
                    Note("native target="+Read(0x60ad4d0)+" blocked="+Read(0x60ad4ac)+" reason="+Read(0x60ad4b4)+" state="+(id>0?U(0x64ccc0c+0x32c*id+0xd0):0));
                }
            }
            else if(id!=0)
            {
                int mask=k==7?256:k==8?8:0x40000000;
                bool gone=id>0?U(0x64ccc0c+0x32c*id+0xd0)!=2:k==10?(U(0x4f64cf0-id*2)&0x1000)==0:(Read(0x48f71b0-id*4)&mask)==0;
                if(k==6)
                {
                    Note("tower now="+U(0x64ccc0c+0x32c*id+0xd2)+" global="+Read(0x64ccc0c+0x32c*id+0xd8)+" old="+towerGlobal);
                    gone|=Read(0x64ccc0c+0x32c*id+0xd8)!=towerGlobal;
                }
                if(k==5)
                {
                    Note("storage slot now="+U(0x64ccc0c+0x32c*id+0xd2)+" global="+Read(0x64ccc0c+0x32c*id+0xd8)+" old="+storageGlobal);
                    gone|=Read(0x64ccc0c+0x32c*id+0xd8)!=storageGlobal;
                    for(int i=1;i<4000;i++)
                        Check(U(0x64ccc0c+0x32c*i+0xd0)!=2 || Read(0x64ccc0c+0x32c*i+0x2a8)!=storageGlobal,"remaining storage member");
                }
                Note("live category="+k+" removed="+gone);
                Check(gone,"live removal "+k);
            }
        }
        step++; until=tick+16;return false;
    }
}
