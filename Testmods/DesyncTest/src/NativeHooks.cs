using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Security.Cryptography;
using APIShared.NativeSites;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using RedBird.Abstractions.Hooks.Transaction;
using SHCDESE.API.LowLevel;
using static Iced.Intel.AssemblerRegisters;

namespace DesyncTest
{
    internal sealed unsafe partial class NativeHooks
    {
        internal const string NativeHash="FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        // Offline build provenance. Runtime publication checks the actual hook spans and patch shape.
        internal const string BackendHash="9A29E3E87C8EF60D26D3B5039C15C14B222D9AFBBD77247F53502EC0E86B30B4";
        internal const string InlineBackendHash="415D256BC79A1A8394775D0A8A4086A723487937A35FB47AEB709D6EC2BF0169";
        internal const string AssemblerHash="CC915D1C2E7BE60933C5B129842CA3D08D1FE3CDA6C6D6ADE8824DCDDE16191F";
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Dispatch(IntPtr target);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void V1(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void V2(IntPtr p,int mode);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Field(IntPtr p,IntPtr field,int size,int scheduled,int unpack);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Receive(int player,IntPtr data,int length);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Forced(IntPtr text,int tick,int expected,int started,int now);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Worker(IntPtr manager,ushort role,int building,int player,int ordinal);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Entrance(IntPtr manager,int building,int ordinal,int expansion);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Candidate(int tile,int effectiveHeight,int referenceHeight,int keepRegion,int pass);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void CandidateResult(int result,int kind);
        private readonly NativeCapture capture;
        private readonly List<IHook> roots=new List<IHook>();
        private readonly List<Delegate> delegates=new List<Delegate>();
        private HookTransaction inline;
        private bool published;
        private ulong module;
        private readonly byte[][] observationPatches=new byte[Sites.Length][];
        private readonly bool[] observationFailureReported=new bool[Sites.Length];
        private readonly Action<string> report;
        internal NativeHooks(NativeCapture capture,Action<string> report=null) { this.capture=capture;this.report=report; }
        internal sealed class Site
        {
            internal readonly string Name;internal readonly int Rva;internal readonly byte[] Bytes;
            internal Site(string name,int rva,string hex){Name=name;Rva=rva;Bytes=new byte[hex.Length/2];for(int i=0;i<Bytes.Length;i++)Bytes[i]=Convert.ToByte(hex.Substring(i*2,2),16);}
        }
        internal static readonly Site[] Sites={
            new Site("checksum",0x22020,"89542410534881ec9000000083b9a80d000000"),
            new Site("scheduler",0xD1AD0,"48895c2408574883ec20448b8118383a00"),
            new Site("field",0x1F5F0,"4585c00f8e9300000048895c2408"),
            new Site("receive",0x86480,"418bc083f9ff751c3bc17518833d39ec4e0800"),
            new Site("worker-choice",0x190B30,"48895c240848896c24104889742418"),
            new Site("worker-entrance",0xBB3D0,"44894c2420448944241848894c2408"),
            new Site("terrain-update",0x7C0A0,"4c8bdc534881ecb000000083b92ce6040200"),
            new Site("execute",0x1F88B,"41ff14c7ffc6c6841f010c0b000a"),
            new Site("pack",0x23A98,"41ff14c48b8bd44c08004489bbf80b3700"),
            new Site("local-immediate",0x23B85,"4c89bb0cd01400480fbe87000c0b0041ff14c4"),
            new Site("measure",0x2400F,"41ff14c6488d0d2e9608068b93d44c0800"),
            new Site("remote-immediate",0x24084,"41ff14c6418bd4488bcbe81d9dffff"),
            new Site("forced",0x1BFAD,"e89e8a18004c8b1def3f32008b1d999f6403"),
            new Site("ox-candidate-main",0xBB56A,"428b84aab0718f04a9811450507428"),
            new Site("ox-candidate-corners",0xBB784,"8b8482b0718f04a9811450507424"),
            new Site("ox-candidate-fallback",0xBB967,"438b84a0b0718f04a981145050741f"),
            new Site("ox-vegetation-main",0xBB583,"418bd7488d0db32e2203e8cebb0400"),
            new Site("ox-vegetation-corners",0xBB79C,"418bd7488d0d9a2c2203e8b5b90400"),
            new Site("ox-vegetation-fallback",0xBB97C,"8bd5488d0dbb2a2203e8d6b70400"),
            new Site("ox-region-main",0xBB5D2,"488d0d8720ff0533c0448bc589442420e829700200"),
            new Site("ox-region-corners",0xBB7E1,"488d0d781eff0533c0448bc589442420e81a6e0200"),
            new Site("farm-constructor-access",0xB4D08,"4533c9448bc68bd7498bcee8b8660000"),
            new Site("farm-recheck-access",0xC92BD,"448b8424800000004533c98bd5498bcfe8fe20ffff")};
        internal const int EntrySiteCount=7;
        internal void Install(CrusaderLibraryLoadContext context)
        {
            module=unchecked((ulong)context.ModuleHandle.ToInt64());
            var claims=new List<Site>();
            try
            {
              oxDemand=Marshal.AllocHGlobal(sizeof(int));
              *(int*)oxDemand=0;
              foreach(var s in Sites)
              {
                if(s.Rva<0||s.Rva+s.Bytes.Length>context.Memory.Length)throw new InvalidOperationException("Site outside image: "+s.Name);
                var pristine=context.Memory.Slice(s.Rva,s.Bytes.Length);byte[] live=new byte[s.Bytes.Length];Marshal.Copy((IntPtr)(long)(module+(uint)s.Rva),live,0,live.Length);
                for(int i=0;i<live.Length;i++)if(pristine[i]!=s.Bytes[i]||live[i]!=s.Bytes[i])
                    throw new InvalidOperationException(PatchMismatch(s,s.Bytes,live));
                using(var sha=SHA256.Create())
                {
                    var claim=NativeSiteRegistry.Register(DesyncTestPlugin.Guid,"DesyncTest."+s.Name,s.Rva,s.Bytes.Length,NativeSiteMode.Exclusive,Hex(sha.ComputeHash(s.Bytes)));
                    if(!claim.Succeeded)throw new InvalidOperationException("Native site refused: "+claim.Reason);
                    claims.Add(s);
                }
              }
                NativeDetour<V2> checksum=null;
                checksum=Prepare(Sites[0],(V2)((p,mode)=>{
                    bool ran=false;
                    if(capture.Active)try{ran=Marshal.ReadInt32(p,0xDA8)==0&&Marshal.ReadInt32(p,0x279FA4)==0;}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    checksum.Original(p,mode);
                    if(capture.Active)try{capture.Checksum(ran,mode);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                }));
                NativeDetour<V1> scheduler=null;
                scheduler=Prepare(Sites[1],(V1)(p=>{scheduler.Original(p);if(capture.Active)try{capture.Sample();}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}}));
                NativeDetour<Field> field=null;
                field=Prepare(Sites[2],(Field)((p,f,n,s,u)=>{if(capture.Active)try{capture.BeforeField(p,f,n,s,u);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}field.Original(p,f,n,s,u);}));
                NativeDetour<Receive> receive=null;
                receive=Prepare(Sites[3],(Receive)((p,d,n)=>{if(capture.Active)try{capture.Arrival(p,d,n);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}return receive.Original(p,d,n);}));
                NativeDetour<Worker> worker=null;
                worker=Prepare(Sites[4],(Worker)((p,role,building,player,ordinal)=>{
                    if(!capture.ObserveWorker(player))return worker.Original(p,role,building,player,ordinal);
                    var previous=workerScope;
                    workerScope=new WorkerScope{Owner=this,UnitManager=p,Building=building,Player=player,Role=role,Ordinal=ordinal,
                        FirstResult=-1,FirstView=-1,UnitStateBefore=-1};
                    try
                    {
                        int result=worker.Original(p,role,building,player,ordinal);
                        try
                        {
                            var scope=workerScope;
                            capture.WorkerDecision(building,player,role,ordinal,scope.EntranceCalls,result);
                            capture.WorkerInputs(building,player,role,ordinal,scope.Candidate,result,scope.EntranceCalls,scope.FirstResult,
                                scope.FirstX,scope.FirstY,scope.FirstView,scope.UnitGlobalBefore,scope.UnitStateBefore);
                        }
                        catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                        return result;
                    }
                    finally{workerScope=previous;}
                }));
                NativeDetour<Entrance> entrance=null;
                entrance=Prepare(Sites[5],(Entrance)((p,building,ordinal,expansion)=>{
                    byte* ox=null;
                    int* oxDetails=stackalloc int[29];
                    try
                    {
                        ox=capture.ObserveOxEntrance(p,building);
                        if(ox!=null)
                        {
                            NativeCapture.CopyOxEntrance(ox,oxDetails);
                            for(int i=19;i<29;i++)oxDetails[i]=0;
                            oxDetails[26]=*(int*)(ox+0xF8);
                            oxDetails[27]=*(short*)(ox+0xEC);
                        }
                    }
                    catch{ox=null;Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    bool selected=workerScope.Owner==this&&workerScope.Building==building;
                    bool first=selected&&workerScope.EntranceCalls==0;
                    if(first)try
                    {
                        workerScope.Candidate=capture.FindWorkerCandidate(workerScope.UnitManager,workerScope.Player);
                        var unit=capture.ReadWorker(workerScope.Candidate);
                        if(unit!=null)
                        {
                            workerScope.UnitGlobalBefore=unchecked((int)unit->r_GlobalId);
                            workerScope.UnitStateBefore=(int)unit->r_AIState;
                        }
                        workerScope.FirstView=capture.ReadView();
                    }
                    catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    var previousOx=capture.BeginOxSearch(ox,building,ordinal,expansion);
                    var previousAccessOwner=workerAccessOwner;
                    var previousAccess=workerAccess;
                    bool observingWorker=selected&&capture.CandidateSitesAvailable;
                    workerAccessOwner=observingWorker?this:null;
                    workerAccess=observingWorker?capture.BeginWorkerAccess():default;
                    WorkerAccessTrace observedAccess=default;
                    bool observingCandidates=capture.OxSearchActive||observingWorker;
                    if(observingCandidates)Interlocked.Increment(ref *(int*)oxDemand);
                    int result;
                    try{result=entrance.Original(p,building,ordinal,expansion);}
                    finally
                    {
                        if(observingCandidates)Interlocked.Decrement(ref *(int*)oxDemand);
                        observedAccess=workerAccess;
                        workerAccessOwner=previousAccessOwner;
                        workerAccess=previousAccess;
                        try{capture.EndOxSearch(previousOx,oxDetails);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    }
                    if(ox!=null)try{capture.OxEntrance(ox,building,ordinal,expansion,result,oxDetails);}
                    catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    if(selected)
                    {
                        int call=++workerScope.EntranceCalls;
                        try
                        {
                            if(first)
                            {
                                workerScope.FirstResult=result;
                                capture.ReadEntrance(building,out workerScope.FirstX,out workerScope.FirstY);
                            }
                            capture.WorkerEntrance(building,workerScope.Player,workerScope.Role,workerScope.Ordinal,call,ordinal,expansion,result,
                                observingWorker?observedAccess:(WorkerAccessTrace?)null);
                        }
                        catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    }
                    return result;
                }));
                NativeDetour<V1> terrain=null;
                terrain=Prepare(Sites[6],(V1)(p=>{
                    bool observed=false,completed=false;
                    try{observed=capture.BeginTerrain(p);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    try{terrain.Original(p);completed=true;}
                    finally
                    {
                        if(observed)try{capture.EndTerrain(p,completed);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    }
                }));

                Dispatch dispatch=capture.Dispatch;delegates.Add(dispatch);
                ulong dispatchAddress=unchecked((ulong)Marshal.GetFunctionPointerForDelegate(dispatch).ToInt64());
                var dummy=Marshal.GetDelegateForFunctionPointer<Forced>((IntPtr)(long)(module+0x1A4A50));delegates.Add(dummy);
                Forced forced=(text,tick,expected,started,now)=>{
                    if(capture.Active)try{capture.Forced(tick,expected,started,now);}catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                    dummy(text,tick,expected,started,now);
                };delegates.Add(forced);
                ulong forcedAddress=unchecked((ulong)Marshal.GetFunctionPointerForDelegate(forced).ToInt64());
                Candidate candidate=(tile,height,reference,keep,pass)=>{
                    try
                    {
                        if(workerAccessOwner==this)
                            workerAccess.Visit(tile,capture.WorkerTileRegion(tile),height,reference,keep,pass);
                        if(farmAccessOwner==this)
                            VisitFarmCandidate(tile,height,reference,keep,pass);
                        capture.OxCandidateStep(tile,height,reference,keep,pass);
                    }
                    catch{Interlocked.Increment(ref capture.Recorder.CallbackFailures);}
                };
                CandidateResult candidateResult=(value,kind)=>{
                    if(workerAccessOwner==this)workerAccess.Result(value,kind);
                    if(farmAccessOwner==this)RecordFarmCandidateResult(value,kind);
                    capture.OxCandidateResult(value,kind);
                };
                delegates.Add(candidate);
                delegates.Add(candidateResult);
                ulong candidateAddress=unchecked((ulong)Marshal.GetFunctionPointerForDelegate(candidate).ToInt64());
                ulong candidateResultAddress=unchecked((ulong)Marshal.GetFunctionPointerForDelegate(candidateResult).ToInt64());
                var farmEntrances=PrepareFarmEntrances();
                inline=new HookTransaction(context.Region,SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                    new HookTransactionOptions{FailureMode=TransactionFailureMode.RollbackAndThrow,InstallOnCommit=false,OwnsHooks=true});
                var handles=new List<HookHandle<X64InlineHook>>();
                for(int i=EntrySiteCount;i<Sites.Length;i++)
                {
                    var site=Sites[i];var handle=new HookHandle<X64InlineHook>();handles.Add(handle);
                    inline.AddInline(handle,HookTarget.FromAddress(module+(uint)site.Rva),(a,ins,ret)=>{
                        if(IsOxCandidateSite(site))EmitOxInline(a,ins,site,(ulong)oxDemand.ToInt64(),candidateAddress,candidateResultAddress);
                        else if(IsFarmEntranceSite(site))EmitFarmEntrance(a,ins,module+0xBB3D0,farmEntrances[site.Rva]);
                        else EmitInline(a,ins,site,dispatchAddress,forcedAddress);
                    },hookSize:site.Bytes.Length);
                }
                var result=inline.Commit();if(!result.IsCompleteSuccess)throw new InvalidOperationException("Inline transaction incomplete.");
                for(int i=0;i<handles.Count;i++)if(!handles[i].Success||handles[i].IsInstalled||handles[i].Hook.DisplacedByteCount!=Sites[i+EntrySiteCount].Bytes.Length)
                    throw new InvalidOperationException("Inline displaced span mismatch: "+Sites[i+EntrySiteCount].Name);
                // Finish every relocation before the first executable write.
                foreach(var s in Sites)
                {
                    var decoder=Decoder.Create(64,new ByteArrayCodeReader(s.Bytes));var lengths=new List<int>();
                    while(decoder.IP<(ulong)s.Bytes.Length){decoder.Decode(out var instruction);if(instruction.IsInvalid)throw new InvalidOperationException("Invalid instruction span.");lengths.Add(instruction.Length);}
                    var next=context.Memory.Slice(s.Rva+s.Bytes.Length,16).ToArray();var follow=Decoder.Create(64,new ByteArrayCodeReader(next));follow.Decode(out var first);
                    if(first.IsInvalid)throw new InvalidOperationException("Invalid continuation.");
                    report?.Invoke("DESYNC_SITE "+s.Name+" rva=0x"+s.Rva.ToString("X")+" end=0x"+(s.Rva+s.Bytes.Length).ToString("X")+" length="+s.Bytes.Length+" instructions="+string.Join(",",lengths)+" next="+first.Code);
                }
                // Every native original and callback is rooted before publication. No transaction can
                // roll published hooks back: its commit above only constructed inactive candidates.
                published=true;
                foreach(var h in roots)h.Enable();
                foreach(var h in handles)h.Hook.Enable();
                // Validate the exact backend-generated entry shape after publication too.
                foreach(var check in checks)check();
                for(int i=0;i<observationPatches.Length;i++)observationPatches[i]=ReadLive(Sites[i]);
            }
            catch
            {
                if(!published){foreach(var h in roots)((IDisposable)h).Dispose();inline?.Dispose();foreach(var s in claims)NativeSiteRegistry.Unregister(DesyncTestPlugin.Guid,"DesyncTest."+s.Name);if(oxDemand!=IntPtr.Zero)Marshal.FreeHGlobal(oxDemand);}
                throw;
            }
        }
        internal bool RecheckObservationSites(Action<string> error)
        {
            bool coreValid=true;
            for(int i=0;i<observationPatches.Length;i++)
            {
                var expected=observationPatches[i];
                if(expected==null)return false;
                var site=Sites[i];
                var live=ReadLive(site);
                for(int j=0;j<expected.Length;j++)
                {
                    if(expected[j]==live[j])continue;
                    if(IsOxCandidateSite(site))capture.DisableOxCandidates();
                    else if(IsFarmEntranceSite(site))farmAccessDisabled=true;
                    else if(i==6)capture.DisableTerrain();
                    else if(i==4||i==5)
                    {
                        capture.DisableWorkerDecisions();
                        if(i==5)capture.DisableOxEntrance();
                    }
                    else coreValid=false;
                    if(!observationFailureReported[i])error(PatchMismatch(site,expected,live));
                    observationFailureReported[i]=true;
                    break;
                }
            }
            return coreValid;
        }
        private byte[] ReadLive(Site site)
        {
            var bytes=new byte[site.Bytes.Length];
            Marshal.Copy((IntPtr)(long)(module+(uint)site.Rva),bytes,0,bytes.Length);
            return bytes;
        }
        private static string PatchMismatch(Site site,byte[] expected,byte[] live) =>
            "DesyncTest "+site.Name+" RVA=0x"+site.Rva.ToString("X")+" expected="+Hex(expected)+" live="+Hex(live);
        private readonly List<Action> checks=new List<Action>();
        [ThreadStatic] private static WorkerScope workerScope;
        [ThreadStatic] private static NativeHooks workerAccessOwner;
        [ThreadStatic] private static WorkerAccessTrace workerAccess;
        private struct WorkerScope
        {
            internal NativeHooks Owner;
            internal IntPtr UnitManager;
            internal int Building,Player,Role,Ordinal,EntranceCalls;
            internal int Candidate,FirstResult,FirstX,FirstY,FirstView,UnitGlobalBefore,UnitStateBefore;
        }
        internal static void EmitInline(Assembler a,ReadOnlySpan<Instruction> instructions,Site site,ulong dispatchAddress,ulong forcedAddress)
        {
            bool replaced=false;
            foreach(var instruction in instructions)
            {
                if(!replaced&&instruction.FlowControl==FlowControl.IndirectCall)
                {
                    if(site.Rva==0x1F88B)a.mov(rcx,__qword_ptr[r15+rax*8]);
                    else if(site.Rva==0x23A98||site.Rva==0x23B85)a.mov(rcx,__qword_ptr[r12+rax*8]);
                    else a.mov(rcx,__qword_ptr[r14+rax*8]);
                    a.AddUnrestrictedCall(dispatchAddress);replaced=true;
                }
                else if(!replaced&&site.Rva==0x1BFAD&&instruction.FlowControl==FlowControl.Call)
                {a.AddUnrestrictedCall(forcedAddress);replaced=true;}
                else a.AddInstruction(instruction);
            }
            if(!replaced)throw new InvalidOperationException("Audited call missing: "+site.Name);
        }
        private NativeDetour<T> Prepare<T>(Site site,T callback) where T:Delegate
        {
            delegates.Add(callback);
            var backend=new NativeDetourBackend(new NativeDetourOptions{AllowedSchemes=DetourScheme.Absolute,FollowCalls=false,FollowJumps=false,
                Chaining=HookChainingPolicy.Refuse,FunctionScanLimit=site.Bytes.Length,SuspendThreadsDuringPatch=false});
            var request=new DetourRequest<T>{Name="DesyncTest."+site.Name,TargetAddress=module+(uint)site.Rva,Callback=callback};
            var h=(NativeDetour<T>)backend.CreateDetour(in request);roots.Add(h);
            Action validate=()=>{
                if(h.Scheme!=DetourScheme.Absolute||h.DisplacedByteCount!=site.Bytes.Length||h.TargetAddress!=module+(uint)site.Rva||h.TrampolineAddress==IntPtr.Zero||h.HookEntryPointAddress==IntPtr.Zero||h.PointerSlot!=IntPtr.Zero)
                    throw new InvalidOperationException("Native detour contract mismatch: "+site.Name);
                if(h.IsInstalled)
                {
                    byte[] bytes=new byte[site.Bytes.Length];Marshal.Copy((IntPtr)(long)(module+(uint)site.Rva),bytes,0,bytes.Length);
                    if(bytes[0]!=0xFF||bytes[1]!=0x25||BitConverter.ToInt32(bytes,2)!=0||BitConverter.ToInt64(bytes,6)!=h.HookEntryPointAddress.ToInt64())throw new InvalidOperationException("Native detour patch mismatch.");
                }
            };
            validate();checks.Add(validate);return h;
        }
        internal static string HashFile(string path) {using(var s=File.OpenRead(path))using(var h=SHA256.Create())return Hex(h.ComputeHash(s));}
        private static string Hex(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","");
    }
}
