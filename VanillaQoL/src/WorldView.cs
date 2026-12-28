using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using CrusaderDE;
using HarmonyLib;

namespace VanillaQoL
{
    // One hash-checked image. Cursor scope and permanent UI hooks are documented separately. See UpdateToNewDLL.md.
    internal static partial class WorldView
    {
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern int GetModuleFileNameW(IntPtr module, StringBuilder path, int capacity);

        private static IntPtr image;
        private static object sync;
        private static bool attempted;
        private const int Buildings=0x64CCC0C, Units=0x67E8A5C, Players=0x37A060C;
        internal const int BuildingLimit=4000;
        private const int Alive=2;
        private static int I(int offset) => Marshal.ReadInt32(image,offset);
        private static int U(int offset) => (ushort)Marshal.ReadInt16(image,offset);

        internal static bool Begin() => Enter(0);
        internal static bool BeginInput() => Enter(15);
        private static bool Enter(int timeout)
        {
            if(!attempted)
            {
                var module=GetModuleHandleW("CrusaderDE.dll");
                if(module==IntPtr.Zero) return false;
                attempted=true;
                try
                {
                    var path=new StringBuilder(32768);
                    int n=GetModuleFileNameW(module,path,path.Capacity);
                    if(n<=0 || n>=path.Capacity || IntPtr.Size!=8) throw new InvalidOperationException("Native module");
                    using(var file=Shared.RuntimeFiles.OpenRead(path.ToString()))
                    using(var sha=SHA256.Create())
                        if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=GatehouseTargetMarkerHeightPolicy.NativeSha256)
                            throw new InvalidOperationException("Unsupported CrusaderDE.dll");
                    var field=AccessTools.Field(typeof(EngineInterface),"threadLock");
                    if(field==null || !field.IsStatic || field.FieldType!=typeof(object) || (sync=field.GetValue(null))==null)
                        throw new InvalidOperationException("Engine lock");
                    image=module;
                    Plugin.Log.LogInfo("World view FBCB9319: units +67E8A5C/490, buildings +64CCC0C/32C, player 1 +37A060C/583C.");
                }
                catch(Exception e){ Plugin.Log.LogError("Native display disabled: "+e); }
            }
            return image!=IntPtr.Zero && Monitor.TryEnter(sync,timeout);
        }

        internal static void End() => Monitor.Exit(sync);

        internal struct Unit
        {
            internal int Hp, Max, Owner, X, Y;
            internal bool Hover;
            internal GM Material;
        }

        // All *Locked methods require a successful Begin on this thread.
        internal static bool HoverLocked(int id)=>id>0 && id<10000 && U(Units+id*0x490+0x30)!=0;

        internal static bool UnitLocked(int id,int type,out Unit value)
        {
            value=default;
            if(id<1 || id>=10000 || type<=0) return false;
            int p=Units+id*0x490;
            if(U(p+0x88)!=Alive || U(p+0x8A)!=type) return false;
            int hp=I(p+0x3C4), max=I(p+0x3C8);
            if(hp<=0 || hp>max) return false;
            value=new Unit { Hp=hp, Max=max, Material=(GM)U(p+8), Owner=U(p+0x92), X=U(p+0xC0), Y=U(p+0xC2), Hover=U(p+0x30)!=0 };
            return true;
        }

        // Only permanent, overt structures. Trap and temporary siege slots are never inferred for opponents.
        internal static bool PublicStructure(Enums.eStructs kind) =>
            Ordinary(kind) || kind==Enums.eStructs.STRUCT_BARRACKS_WOOD || kind==Enums.eStructs.STRUCT_BARRACKS_STONE ||
            kind==Enums.eStructs.STRUCT_ENGINEERS_GUILD || kind==Enums.eStructs.STRUCT_TUNNELLERS_GUILD ||
            kind==Enums.eStructs.STRUCT_TRADEPOST || kind==Enums.eStructs.STRUCT_OIL_SMELTER ||
            kind==Enums.eStructs.STRUCT_GRANARY || kind==Enums.eStructs.STRUCT_ARMOURY ||
            kind==Enums.eStructs.STRUCT_QUARRY ||
            (kind>=Enums.eStructs.STRUCT_CHURCH1 && kind<=Enums.eStructs.STRUCT_CHURCH3) ||
            (kind>=Enums.eStructs.STRUCT_KEEP_ONE && kind<=Enums.eStructs.STRUCT_KEEP_FIVE);

        internal static bool BuildingLocked(int id,int player,out int x,out int y,out float fraction)
        {
            x=y=0; fraction=0;
            if(id<=0 || id>=BuildingLimit) return false;
            int b=Buildings+id*0x32C;
            if(U(b+0xD0)!=Alive) return false;
            int owner=U(b+0xD6);
            if(owner<1 || owner>8) return false;
            var kind=(Enums.eStructs)U(b+0xD2);
            if(owner!=player && !PublicStructure(kind) &&
                !(kind>=Enums.eStructs.STRUCT_GATE_MAIN && kind<=Enums.eStructs.STRUCT_GATE_POSTERN) &&
                !(kind>=Enums.eStructs.STRUCT_TOWER1 && kind<=Enums.eStructs.STRUCT_TOWER5)) return false;
            int hp=(short)U(b+0x10C), max=U(b+0x10E);
            if(hp<=0 || hp>=max) return false;
            int size=I(b+0xF8);
            if(size<1 || size>LocalOptions.MapWidthLimit) return false;
            x=U(b+0xEE)+size/2;
            y=U(b+0xF0)+size/2;
            fraction=(float)hp/max;
            return x<LocalOptions.MapWidthLimit && y<LocalOptions.MapWidthLimit;
        }

        internal static bool Keep(int player,out int x,out int y,out int direction)
        {
            direction=0;
            x=y=-1;
            if(player<1 || player>8 || !Begin()) return false;
            try
            {
                int id=I(Players+(player-1)*0x583C+0x94);
                if(id<=0 || id>=BuildingLimit) return false;
                int b=Buildings+id*0x32C;
                int type=U(b+0xD2);
                if(U(b+0xD0)!=Alive || U(b+0xD6)!=player ||
                    type<(int)Enums.eStructs.STRUCT_KEEP_ONE || type>(int)Enums.eStructs.STRUCT_KEEP_FIVE) return false;
                if(!CastlePlanner.KeepRotationPolicy.TryNormalize(U(b+0x92),out direction))return false;
                x=U(b+0xEE); y=U(b+0xF0);
                return x<LocalOptions.MapWidthLimit && y<LocalOptions.MapWidthLimit;
            }
            finally { End(); }
        }

        // 81870/427 and D7AD0 use raw pitch for either pitch code.
        private static int StockLocked(int player,int good)
        {
            if(good==(int)Enums.Goods.STORED_PITCH_REFINED) good=(int)Enums.Goods.STORED_PITCH_RAW;
            return I(Players+(player-1)*0x583C+0x4D0+good*4);
        }

        internal static bool CanDeliverLocked(int me,int to,int good,int amount,int reserve,int limit)
        {
            return ActorLocked(me) && to!=me && to>=1 && to<=8 && good>0 && good<(int)Enums.Goods.Count &&
                Deliveries.StockAllows(amount,StockLocked(me,good),reserve) &&
                (limit==0 || BelowLimit(to,good,amount,limit)) && RoomLocked();
        }

        internal static bool BelowLimit(int player,int good,int amount,int limit)
        {
            if(player<1 || player>8 || good<1 || good>=25 || amount<=0 || limit<amount || !Begin()) return false;
            try
            {
                int stock=StockLocked(player,good);
                return stock>=0 && stock<=limit-amount;
            }
            finally { End(); }
        }

        internal static int? FearLocked(int player)
        {
            if(player<1 || player>8) return null;
            int value=I(Players+(player-1)*0x583C+0x2134);
            return value>=-5 && value<=5 ? (int?)value : null;
        }

        internal static int PopularityLocked(int player)
        {
            if(player<1 || player>8) return -1;
            int value=I(Players+(player-1)*0x583C+0x60);
            return (uint)value<=10000 ? value/100 : -1;
        }

        private static readonly int[] fadeStart=new int[BuildingLimit], identity=new int[BuildingLimit];
        internal static void Reset() => Array.Clear(identity,0,identity.Length);

        internal static bool RuinLocked(int x,int y)
        {
            if((uint)x>=LocalOptions.MapWidthLimit || (uint)y>=LocalOptions.MapWidthLimit) return false;
            int index=I(0x402FF2C+12*y)+x;
            const int tiles=0x405EDB0;
            return (uint)index<320800 && Marshal.ReadByte(image,tiles+0xD7E5A0+index)==8 &&
                Marshal.ReadByte(image,tiles+0xDCCAC0+index)==8 && Marshal.ReadByte(image,tiles+0xEB7A20+index)==8 &&
                I(tiles+0x4EC680+4*index)==0;
        }

        internal static short TannerLocked(int id,int frame,short raw,int tick)
        {
            if(id<=0 || id>=BuildingLimit) return raw;
            int b=Buildings+id*0x32C;
            if(U(b+0xD0)!=Alive || U(b+0xD2)!=(int)Enums.eStructs.STRUCT_TANNERS_WORKSHOP) return raw;
            int global=I(b+0xD8);
            if(U(b+0x118)>5 || raw<1 || raw>31 || frame<1 || frame>25 || global==0)
            { identity[id]=0; return raw; }
            if(global!=identity[id] || tick<fadeStart[id] || (frame==12 && raw==31 && tick-fadeStart[id]>64))
            {
                identity[id]=global;
                fadeStart[id]=tick;
            }
            return (short)Math.Min(raw,Math.Max(0,31-(tick-fadeStart[id])/2));
        }

        internal static void Install()
        {
            var method=AccessTools.Method(typeof(GameMap),"addUpdatePixie",new[]{typeof(int),typeof(int),typeof(int),
                typeof(int),typeof(int),typeof(float),typeof(int),typeof(int),typeof(bool),typeof(int),typeof(int),typeof(int)});
            if(method==null || method.ReturnType!=typeof(void)) throw new MissingMethodException("GameMap.addUpdatePixie");
            Plugin.Patches.Patch(method,prefix:new HarmonyMethod(typeof(WorldView),nameof(Marker)));
        }

        private static void Marker(GameMap __instance,int x,int y,int tile_x,ref int tile_y,int file,int image,bool hiMode)
        {
            if(file!=107 || !GatehouseTargetMarkerHeightPolicy.IsMoveTarget(file,image,tile_x,hiMode)) return;
            var tile=__instance.getMapTile(x,y);
            if(tile==null || (uint)tile.gameMapX>=LocalOptions.MapWidthLimit || (uint)tile.gameMapY>=LocalOptions.MapWidthLimit || !Begin()) return;
            try
            {
                int index=I(0x402FF2C+12*tile.gameMapY)+tile.gameMapX;
                if((uint)index>=320800) return;
                int id=U(0x4B6AA50+2*index);
                if(id<=0 || id>=BuildingLimit) return;
                GatehouseTargetMarkerHeightPolicy.TryAdjust(true,file,image,tile_x,hiMode,
                    I(0x60AD43C)!=0,I(0x60AD444)!=0,I(0x60AD44C)!=0,(uint)I(0x48F71B0+4*index),
                    U(Buildings+id*0x32C+0xD2),ref tile_y);
            }
            finally { End(); }
        }
    }
}
