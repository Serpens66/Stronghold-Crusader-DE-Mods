using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using CrusaderDE;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal static void InputSites()
        {
            if(!BeginInput()) return;
            try { LocalInputSites.Start(image); }
            catch(Exception e) { Plugin.Log.LogError(e); }
            finally { End(); }
        }
    }

    // Only installed under EngineInterface.threadLock before the simulation starts.
    // These are leaf fragments. No managed callbacks, stack changes or calls.
    internal static class LocalInputSites
    {
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr at,UIntPtr size,uint type,uint protection);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool VirtualProtect(IntPtr at,UIntPtr size,uint protection,out uint prior);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool FlushInstructionCache(IntPtr process,IntPtr at,UIntPtr size);

        static readonly Dictionary<int,byte[]> installed=new Dictionary<int,byte[]>();
        static readonly HashSet<int> reported=new HashSet<int>();
        static IntPtr module,page;
        const int Active=0x67E8414,Saved=0x67E8410;
        internal static void Install()
        {
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"startSimThread"),
                prefix:new HarmonyMethod(typeof(WorldView),nameof(WorldView.InputSites)));
        }

        // All offsets relative to the audited image. Only fixed sites below are emitted.
        sealed class Fragment
        {
            readonly int start;
            internal readonly List<byte> bytes=new List<byte>();
            internal Fragment(int rva) { start=rva; }
            internal void Emit(params byte[] data) => bytes.AddRange(data);
            internal void D(int value) => Emit(BitConverter.GetBytes(value));
            internal void Rel(int dest,int trailing=0) => D(checked(dest-(start+bytes.Count+4+trailing)));
            internal void Jump(int dest) { Emit(0xe9); Rel(dest); }
            internal void If(bool equal,int dest) { Emit(0x0f,equal?(byte)0x84:(byte)0x85); Rel(dest); }
            internal void Set(int dest,int value) { Emit(0xc7,5); Rel(dest,4); D(value); }
            internal void Mode(int dest) { Emit(0x83,0x3d); Rel(dest,1); Emit(5); }
            internal void Reset()
            {
                Set(Active,1); Set(Saved,1); Set(0x60AD548,0); Set(0x60AD54C,0x6b);
            }
            internal void State(int field,byte value,bool word=true)
            {
                if(word) Emit(0x66);
                Emit(word?(byte)0x83:(byte)0x80,0xbc,0x2a); D(field); Emit(value);
            }
        }

        // Generated offline from Modpack TribeMemberLookupCode.EmitLookup (Iced 1.21).
        // No runtime assembler or API dependency. CheckLookup.ps1 compares both bodies.
        const int MemberLookup=0x119F90;
        const string LookupHash="CD5DAE0B455BA6CBFC20D0193849591A8250C710C8B77BBDCFFF6908FBD1544F";
        static readonly byte[] LookupCode={
            0x48,0x63,0xC2,0x48,0x69,0xC0,0x88,0x06,0x00,0x00,0x48,0x01,0xC8,0x66,0x83,0x78,
            0x40,0x02,0x75,0x52,0x44,0x0F,0xBF,0x48,0x5C,0x45,0x39,0xC8,0x7D,0x48,0x45,0x85,
            0xC0,0x78,0x43,0x45,0x89,0xC1,0x4C,0x8D,0x50,0x60,0x45,0x31,0xDB,0x41,0x81,0xFB,
            0x9C,0x00,0x00,0x00,0x74,0x06,0x4B,0x8B,0x04,0xDA,0xEB,0x08,0x41,0x0F,0xB7,0x82,
            0xE0,0x04,0x00,0x00,0x48,0x85,0xC0,0x74,0x11,0x45,0x85,0xC9,0x74,0x1B,0x41,0xFF,
            0xC9,0x48,0x8D,0x50,0xFF,0x48,0x21,0xD0,0x75,0xEF,0x41,0xFF,0xC3,0x41,0x81,0xFB,
            0x9D,0x00,0x00,0x00,0x72,0xC7,0x31,0xC0,0xC3,0x48,0x0F,0xBC,0xC0,0x41,0xC1,0xE3,
            0x06,0x44,0x01,0xD8,0xC3,
        };
        static bool OriginalLookup()
        {
            var body=new byte[0x8c];
            for(int i=0;i<body.Length;i++) body[i]=Marshal.ReadByte(module,MemberLookup+i);
            using(var sha=System.Security.Cryptography.SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(body)).Replace("-","")==LookupHash)return true;
            Plugin.Log.LogError("Tribe lookup +119F90 modified. Keeping external code.");
            return false;
        }

        internal static byte[] Code(int site,int start)
        {
            var f=new Fragment(start);
            switch(site)
            {
                case MemberLookup:return LookupCode;
                case 0x186382:
                    // Same ID comparison as Vanilla. Both exits overwrite flags (inc/add).
                    f.Emit(0x39,0x8c,0x2a,0xf0,6,0,0);
                    f.If(false,0x18639a);
                    // 1917EA is common to all types. Do not copy the other selection
                    // exclusions (passengers, temporary incapacity, workers).
                    f.State(0x918,0x6e); f.If(true,0x18639a);
                    f.State(0x918,0x6d); f.If(false,0x18638b);
                    f.State(0x922,1); f.If(false,0x18638b);
                    f.State(0x9ca,1); f.If(false,0x18638b);
                    f.State(0x987,1,false); f.If(true,0x18639a);
                    f.Jump(0x18638b);
                    break;
                case 0x90729:
                    // Special modes have already branched away. Exit clears EAX and flags.
                    f.Mode(Active); f.Emit(0x75,9);
                    f.Mode(Saved); f.Emit(0x74,15);
                    f.Set(Active,5); f.Jump(0x90733);
                    f.Reset(); f.Jump(0x9075b);
                    break;
                case 0x8fa31:
                case 0x8fc08:
                    // AFTER the original call. Wall retains EBX, building retains
                    // its stack local. Flags dead after CALL. No argument edits.
                    if(site==0x8fa31) f.Emit(0x83,0x7c,0x24,0x60,0x24);
                    else f.Emit(0x83,0xfb,0x23);
                    f.Emit(0x75,58);
                    f.Mode(Active); f.Emit(0x75,49);
                    f.Mode(Saved); f.Emit(0x75,40);
                    f.Reset();
                    if(site==0x8fa31)
                    {
                        f.Emit(0x85,0xdb); f.If(true,0x8fa41);
                        f.Emit(0x66,0x42,0x83,0xbc,0x27,0x2e,1,0,0,0x44);
                        f.Jump(0x8fa3f);
                    }
                    else { f.Emit(0x8b,0x15); f.Rel(0x7cc6720); f.Jump(0x8fc0e); }
                    break;
                default:throw new ArgumentOutOfRangeException();
            }
            return f.bytes.ToArray();
        }

        static bool Match(int site,byte[] expected)
        {
            var address=module+site;
            var bytes=new byte[expected.Length];
            for(int i=0;i<bytes.Length;i++) bytes[i]=Marshal.ReadByte(address,i);
            if(BitConverter.ToString(bytes)==BitConverter.ToString(expected)) {reported.Remove(site);return true;}
            if(reported.Add(site))
            {
                string hint="";
                try
                {
                    long target=0;
                    if(bytes[0]==0xe9) target=address.ToInt64()+5+BitConverter.ToInt32(bytes,1);
                    if(bytes[0]==0xff && bytes[1]==0x25)
                        target=Marshal.ReadInt64(address+6+BitConverter.ToInt32(bytes,2));
                    if(target!=0)
                    {
                        hint=" jump "+target.ToString("X");
                        foreach(System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                            if((ulong)(target-m.BaseAddress.ToInt64())<(ulong)m.ModuleMemorySize) hint+=" "+m.ModuleName;
                    }
                }
                catch(Exception) {hint+=" unknown module";}
                Plugin.Log.LogError($"{DateTime.Now:O} {(site==MemberLookup?"Tribe lookup":site==0x186382?"Groups":"Attack Here")} +{site:X} expected {BitConverter.ToString(expected)} found {BitConverter.ToString(bytes)}{hint}");
            }
            return false;
        }
        static void Protect(IntPtr address,int size,uint flags,out uint old)
        {
            if(!VirtualProtect(address,(UIntPtr)size,flags,out old))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        static void Copy(IntPtr address,byte[] bytes)
        {
            Marshal.Copy(bytes,0,address,bytes.Length);
            if(!FlushInstructionCache(new IntPtr(-1),address,(UIntPtr)bytes.Length))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        internal static void Start(IntPtr image)
        {
            if(module!=IntPtr.Zero)
            {
                if(module!=image) throw new InvalidOperationException("CrusaderDE reloaded");
                foreach(var p in installed) Match(p.Key,p.Value);
                return;
            }
            module=image;
            var sites=new Dictionary<int,byte[]> {
                {0x186382,new byte[]{0x39,0x8c,0x2a,0xf0,6,0,0,0x75,15}},
                {0x90729,new byte[]{0xc7,5,0xe1,0x7c,0x75,6,5,0,0,0}},
                {0x8fa31,new byte[]{0x85,0xdb,0x74,12,0x66,0x42,0x83,0xbc,0x27,0x2e,1,0,0,0x44}},
                {0x8fc08,new byte[]{0x8b,0x15,0x12,0x6b,0xc3,7}}
            };
            if(OriginalLookup())
                sites.Add(MemberLookup,new byte[]{0x48,0x89,0x5c,0x24,8,0x48,0x63,0xc2,0x45,0x33,0xc9,0x48,0x69,0xd0,0x88,6,0,0});
            for(int delta=0x10000000;delta<0x60000000 && page==IntPtr.Zero;delta+=0x10000)
                page=VirtualAlloc(module+delta,(UIntPtr)4096,0x3000,4);
            if(page==IntPtr.Zero) throw new InvalidOperationException("No local input page");
            var patches=new Dictionary<int,byte[]>();
            int pos=0;
            foreach(var pair in sites)
            {
                int offset=checked((int)(page.ToInt64()-module.ToInt64())+pos);
                var code=Code(pair.Key,offset);
                if(code.Length>256) throw new InvalidOperationException();
                Copy(page+pos,code);
                var patch=new Fragment(pair.Key);
                patch.Jump(offset);
                while(patch.bytes.Count<pair.Value.Length) patch.Emit(0x90);
                patches.Add(pair.Key,patch.bytes.ToArray());
                pos+=256;
            }
            Protect(page,4096,0x20,out _);
            foreach(var pair in sites)
            {
                int site=pair.Key;
                if((site==MemberLookup && !OriginalLookup()) || !Match(site,pair.Value)) continue;
                IntPtr at=image+site;
                var patch=patches[site];
                Protect(at,patch.Length,0x40,out uint old);
                try { installed.Add(site,patch); Copy(at,patch); }
                finally { Protect(at,patch.Length,old,out _); }
                Match(site,patch);
            }
            bool fast=installed.ContainsKey(MemberLookup);
            Plugin.Log.LogInfo("Local input sites "+(installed.Count-(fast?1:0))+"/4, tribe lookup="+fast);
        }
    }
}
