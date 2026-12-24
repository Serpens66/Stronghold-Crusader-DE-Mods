using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using APIShared.Units;
using SHCDESE.Interop;

namespace TrappedUnitRescueTest.Tests
{
    internal static class IdleEscapeFixture
    {
        private static int checks;
        private static void Require(bool value,string why){checks++;if(!value)throw new Exception("Idle escape: "+why);}
        private static IdleEscapeRequest Request(int id=1,long session=1,long generation=1,long order=1)=>
            new IdleEscapeRequest(session,generation,order,new UnitSnapshot{Id=id,GlobalId=(uint)(100+id),X=10,Y=10,TileId=50},
                new RescueCandidate{X=11,Y=10,Tile=51},false);
        internal static void Run()
        {
            checks=0;
            var world=new World();var owner=new IdleEscapeOwner(world,2,1,8);
            world.DuringMove=t=>{Require(owner.Owns(t),"reservation already owns native call");Require(!owner.HasCapacityFor(t.UnitId) && !owner.HasCapacityFor(2),"executing owner cannot grant replacement capacity");Require(!owner.TryStart(Request(2),1,out _),"nested instruction rejected");};
            Require(owner.TryStart(Request(),1,out _) && owner.LastState==IdleEscapeState.InProgress && owner.Count==1,"positive publication remains in progress");
            Require(world.Moves==1 && world.Relocations==0,"publication is not teleported");
            Require(!owner.TryStart(Request(),1,out _) && world.Moves==1 && owner.LastState==IdleEscapeState.Rejected,"duplicate does not become a resource shortage");
            world.DuringMove=null;
            Require(owner.TryStart(Request(2),1,out _),"second independent receipt");
            int beforeCaptures=world.Captures;
            Require(!owner.HasCapacityFor(3) && owner.HasCapacityFor(1),"full owner admits only its own replaceable observation in capacity query");
            Require(!owner.TryStart(Request(3),1,out var reason) && reason=="idle-escape-capacity" && world.Moves==2 && world.Captures==beforeCaptures &&
                owner.LastState==IdleEscapeState.AwaitResources,"capacity is explicit resource wait before capture or native movement");
            Require(owner.Advance(2)==1 && owner.Count==2,"fixed inspection budget");
            world.States[2]=IdleEscapeInspection.Arrived;
            Require(owner.Advance(2)==0 && owner.Count==2,"duplicate tick cannot spend inspection budget twice");
            Require(owner.Advance(3)==1 && owner.Count==1 && owner.LastState==IdleEscapeState.Completed && owner.CompletedCount==1 && owner.HasCapacityFor(3),"fair rotation observes actual second arrival and releases a resource slot");
            world.States[1]=IdleEscapeInspection.Changed;
            Require(owner.Advance(4)==1 && owner.Count==0 && owner.LastState==IdleEscapeState.Superseded && owner.CompletedCount==1,"foreign intent releases without restoring or counting success");
            owner.Clear();Require(owner.CompletedCount==1,"completion metric survives Clear");
            Require(world.Moves==2 && world.Relocations==0,"monitor never retries or restores");
            foreach(var actual in new[]{IdleEscapeMove.Other,IdleEscapeMove.NativeSucceeded,IdleEscapeMove.NativeRefused})
            {
                world=new World{Actual=actual,Published=false};owner=new IdleEscapeOwner(world);
                bool accepted=owner.TryStart(Request(),0,out _);
                Require(accepted==(actual==IdleEscapeMove.NativeRefused),"only exact actual zero permits fallback "+actual);
                Require(world.Relocations==(actual==IdleEscapeMove.NativeRefused?1:0),"veto/redirect/failed publication never relocates "+actual);
                Require(owner.Count==0,"terminal instruction releases receipt "+actual);
                Require(owner.CompletedCount==(accepted?1:0),"only actual physical arrival increments metric "+actual);
            }
            world=new World{Actual=IdleEscapeMove.NativeRefused,Fallback=false};owner=new IdleEscapeOwner(world);
            Require(!owner.TryStart(Request(),0,out _) && world.Relocations==0,"changed AI/context/source forbids refusal fallback");
            world=new World{Actual=IdleEscapeMove.NativeRefused,Relocated=false};owner=new IdleEscapeOwner(world);
            Require(!owner.TryStart(Request(),0,out _) && world.Relocations==1 && owner.Count==0,"failed relocation never reported rescued");
            world=new World{Actual=IdleEscapeMove.NativeRefused,ArrivalAfterRelocate=false};owner=new IdleEscapeOwner(world);
            Require(!owner.TryStart(Request(),0,out _) && owner.Count==0,"physical postcondition required after relocation");
            world=new World{ThrowMove=true};owner=new IdleEscapeOwner(world);
            Require(!owner.TryStart(Request(),0,out _) && world.Relocations==0 && owner.Count==0,"throw does not masquerade as native refusal");
            world=new World{ThrowCapture=true};owner=new IdleEscapeOwner(world);
            Require(!owner.TryStart(Request(),0,out _) && world.Moves==0 && owner.Count==0,"capture exception isolated before reservation");
            world=new World();owner=new IdleEscapeOwner(world);
            world.DuringMove=t=>owner.Release(t.UnitId);
            Require(!owner.TryStart(Request(),0,out _) && owner.LastState==IdleEscapeState.Superseded && world.Relocations==0,"nested foreign authority wins");
            world=new World{Actual=IdleEscapeMove.NativeRefused};owner=new IdleEscapeOwner(world);
            world.DuringFallback=t=>owner.Clear();
            Require(!owner.TryStart(Request(),0,out _) && world.Relocations==0,"fallback revalidates reservation after observer");
            world=new World();owner=new IdleEscapeOwner(world,1,1,8);
            Require(owner.TryStart(Request(),uint.MaxValue-3,out _),"deadline starts before native wrap");
            Require(owner.Advance(2)==1 && owner.Count==1,"wrap age six is not expired");
            Require(owner.Advance(4)==1 && owner.Count==0 && owner.LastState==IdleEscapeState.Expired,"wrap age eight expires without replay");
            world=new World();owner=new IdleEscapeOwner(world,1,1,8);
            for(int i=0;i<1000;i++)
            {Require(owner.TryStart(Request(),0,out _),"replacement can reserve after release "+i);owner.Release(1);}
            Require(owner.Advance(0)==0 && owner.Count==0 && world.Inspections==1000,"released receipts leave no stale unbounded scan");
            foreach(bool changedSession in new[]{true,false})
            {
                world=new World();owner=new IdleEscapeOwner(world);
                Require(owner.TryStart(Request(),0,out _),"identity watch admission");
                if(changedSession)world.Session=2;else world.Order=2;
                Require(owner.Advance(1)==1 && owner.Count==0 && owner.LastState==IdleEscapeState.Superseded,"session/new order cancels owned escape");
                Require(world.Moves==1 && world.Relocations==0,"identity invalidation has no native side effect");
            }
            world=new World{Accept=false};owner=new IdleEscapeOwner(world);
            Require(!owner.TryStart(Request(),0,out _) && world.Moves==0,"admission rejection cannot issue goal");
            world=new World();owner=new IdleEscapeOwner(world,2,2);
            Require(owner.TryStart(Request(),0,out _) && owner.TryStart(Request(2),0,out _),"two receipts before simultaneous invalidation");
            world.DuringInspect=t=>owner.Clear();
            Require(owner.Advance(1)==1 && owner.Count==0 && owner.CompletedCount==0,"world invalidation during inspection cannot enqueue stale receipts or overrun empty schedule");
            world=new World();world.States[1]=IdleEscapeInspection.Arrived;owner=new IdleEscapeOwner(world);
            Require(owner.TryStart(Request(),0,out _) && owner.Count==0 && owner.CompletedCount==1 && world.Relocations==0,"synchronous native physical arrival counted once");
            ResyncRoundtrip();
            NativeResults();
            NativePhase();
            ArcherIdlePhase();
            PhysicalExit();
            Console.WriteLine("IdleEscapeFixture: "+checks+" checks passed");
        }
        private static IdleEscapeRequest ResyncRequest(int id=1)
        {
            var before=new UnitSnapshot{Id=id,GlobalId=(uint)(100+id),Type=(int)eChimps.CHIMP_TYPE_SPEARMAN,Owner=2,Health=500,AIState=2,
                X=10,Y=10,TileId=50,NextX=10,NextY=10,NextTileId=50,RequestedX=10,RequestedY=10,
                CurrentWasOrdinary=true,AffectedCurrent=true,Flags=0,Substep=8,CrewIdentity=Array.Empty<uint>()};
            Require(CommandJourneySnapshot.TryCaptureStationary((eChimps)before.Type,before.AIState,
                offset=>offset==0x6E4?(ushort)2:offset==0x6E6?(ushort)before.Type:offset==0x918?(ushort)before.AIState:
                    offset==0x6EE?(ushort)before.Owner:offset==0xA9E?(ushort)1:(ushort)0,
                offset=>offset==0x6F0?before.GlobalId:0,out before.Command),"idle resync uses actual stationary snapshot schema");
            var candidate=new RescueCandidate{X=11,Y=10,Tile=51,Distance=1};before.Candidates.Add(candidate);
            return new IdleEscapeRequest(1,1,1,before,candidate,false);
        }
        private static void ResyncRoundtrip()
        {
            var sourceWorld=new World();var source=new IdleEscapeOwner(sourceWorld,3,1,8);
            sourceWorld.DuringMove=t=>Require(!source.TryCaptureResync(out var rejected) && rejected==null,"resync cannot publish an in-flight native receipt");
            Require(source.TryStart(ResyncRequest(),uint.MaxValue-3,out _) && source.TryStart(ResyncRequest(2),uint.MaxValue-3,out _),"two original routes published before repair");
            sourceWorld.DuringMove=null;
            sourceWorld.DuringInspect=t=>Require(!source.TryCaptureResync(out _),"inspected receipt cannot be captured halfway through scheduler rotation");
            Require(source.Advance(uint.MaxValue-2)==1,"rotate original FIFO before snapshot");sourceWorld.DuringInspect=null;
            Require(source.TryCaptureResync(out var bytes),"capture complete managed idle receipt snapshot");
            var firstWorld=new World{Session=11,Order=7};var secondWorld=new World{Session=22,Order=8};
            Require(IdleEscapeOwner.TryPrepareResync(bytes,firstWorld,out var first),"host data prepares peer one");
            Require(IdleEscapeOwner.TryPrepareResync(bytes,secondWorld,out var second),"same host data prepares independent peer two");
            Require(first.HasSameConfiguration(source) && !first.HasSameConfiguration(new IdleEscapeOwner(firstWorld,4,1,8)),"production owner configuration is part of the transfer contract");
            Require(firstWorld.Captures==0 && firstWorld.Moves==0 && firstWorld.Relocations==0 && firstWorld.Inspections==0 && secondWorld.Moves==0,"prepare invokes no world or planner callbacks");
            Require(first.Advance(0)==0 && !first.TryStart(ResyncRequest(3),0,out _),"prepared state cannot run before local-world rebinding");
            Require(!first.RebindResync(0,101,id=>7) && !first.RebindResync(11,101,id=>id==2?-1:7),"invalid rebind does not partly publish local identities");
            Require(first.RebindResync(11,101,id=>7) && second.RebindResync(22,202,id=>8),"each peer rebinds its own session generation and order counters");
            Require(!first.RebindResync(11,101,id=>7),"a bound receipt owner is not silently rebound twice");
            firstWorld.DuringInspect=t=>Require(t.Request.Session==11 && t.Request.Generation==101 && t.Request.OrderSerial==7,"peer one uses local world identity");
            secondWorld.DuringInspect=t=>Require(t.Request.Session==22 && t.Request.Generation==202 && t.Request.OrderSerial==8,"peer two uses local world identity");
            Require(first.Advance(uint.MaxValue-2)==0 && second.Advance(uint.MaxValue-2)==0,"duplicate map tick guard survives repair");
            firstWorld.States[2]=secondWorld.States[2]=IdleEscapeInspection.Arrived;
            Require(first.Advance(uint.MaxValue-1)==1 && second.Advance(uint.MaxValue-1)==1 && first.Count==1 && second.Count==1 && first.CompletedCount==1 && second.CompletedCount==1,"FIFO continues with same second receipt and one arrival on both peers");
            Require(first.Advance(0)==1 && second.Advance(0)==1 && first.Count==1 && second.Count==1,"original wrapped start/deadline survives repair");
            int inspections=firstWorld.Inspections;
            Require(first.Advance(4)==1 && second.Advance(4)==1 && first.Count==0 && second.Count==0 && first.LastState==IdleEscapeState.Expired && second.LastState==IdleEscapeState.Expired && firstWorld.Inspections==inspections,"deadline expiry never replays movement or calls native inspection");
            Require(firstWorld.Moves==0 && firstWorld.Relocations==0 && secondWorld.Moves==0 && secondWorld.Relocations==0,"all restored progression is inspection only");
            Require(source.Count==2 && sourceWorld.Moves==2,"prepared peers never mutate original live owner");
            Require(first.TryCaptureResync(out var empty) && IdleEscapeOwner.TryPrepareResync(empty,firstWorld,out var emptyCopy) && emptyCopy.CompletedCount==1 && emptyCopy.LastState==IdleEscapeState.Expired,"empty transfer preserves outcome counters and state");
            for(int length=0;length<bytes.Length;length++)
            {var truncated=new byte[length];Array.Copy(bytes,truncated,length);Require(!IdleEscapeOwner.TryPrepareResync(truncated,firstWorld,out _),"truncated idle receipt archive rejected");}
            var trailing=new byte[bytes.Length+1];Array.Copy(bytes,trailing,bytes.Length);
            Require(!IdleEscapeOwner.TryPrepareResync(trailing,firstWorld,out _),"trailing idle archive data rejected");
            foreach(int offset in new[]{0,4,6,10,14,18,26,27,32})
            {
                var invalid=(byte[])bytes.Clone();invalid[offset]=255;
                if(offset==6 || offset==10 || offset==14 || offset==18 || offset==32)
                    for(int i=1;i<4;i++)invalid[offset+i]=255;
                if(offset==18)for(int i=4;i<8;i++)invalid[offset+i]=255;
                Require(!IdleEscapeOwner.TryPrepareResync(invalid,firstWorld,out _),"invalid idle header field rejected at "+offset);
            }
            var starts=new List<int>();var ends=new List<int>();int semanticOffset;
            using(var stream=new MemoryStream(bytes,false))using(var reader=new BinaryReader(stream))
            {
                stream.Position=36;semanticOffset=0;
                for(int i=0;i<2;i++)
                {
                    starts.Add((int)stream.Position);stream.Position+=4+8+1+16;
                    int length=reader.ReadInt32();stream.Position+=length;semanticOffset=(int)stream.Position;
                    int count=reader.ReadInt32();stream.Position+=count*sizeof(uint);ends.Add((int)stream.Position);
                }
            }
            Require(ends[0]-starts[0]==ends[1]-starts[1],"duplicate-record wire counterexample has equal-size snapshots");
            var duplicate=(byte[])bytes.Clone();Array.Copy(bytes,starts[0],duplicate,starts[1],ends[0]-starts[0]);
            Require(!IdleEscapeOwner.TryPrepareResync(duplicate,firstWorld,out _),"duplicate unit lifetime cannot occupy two scheduler nodes");
            var badSemantic=(byte[])bytes.Clone();for(int i=0;i<4;i++)badSemantic[semanticOffset+i]=255;
            Require(!IdleEscapeOwner.TryPrepareResync(badSemantic,firstWorld,out _),"malformed semantic vector is rejected before allocation");
            var detached=(byte[])bytes.Clone();Require(IdleEscapeOwner.TryPrepareResync(detached,firstWorld,out var detachedOwner),"prepare owns its complete byte-independent state");
            Require(IdleEscapeOwner.TryPrepareResync(bytes,firstWorld,out var retired),"prepare owner before aborted repair and mission transition");
            retired.Clear();
            Require(retired.Count==0 && retired.RebindResync(44,55,_=>0),"empty retired owner needs no stale binding authority");
            firstWorld.Session=44;firstWorld.Order=9;firstWorld.DuringInspect=null;
            Require(retired.TryStart(Request(3,44,55,9),200,out _),"new mission can start an idle escape after discarding an unbound repair owner");
            Array.Clear(detached,0,detached.Length);
            Require(detachedOwner.RebindResync(11,101,id=>7) && detachedOwner.Count==2,"subsequent caller-byte mutation cannot change prepared tickets");
        }
        private static void NativeResults()
        {
            // Construct SDK immutable facts through reflection, never invoking a
            // native entry or using the mutable legacy Post result as evidence.
            foreach(UnitMoveRunStatus status in Enum.GetValues(typeof(UnitMoveRunStatus)))
            {
                var result=Result(status,status==UnitMoveRunStatus.NativeSucceeded?1:0);
                var expected=status==UnitMoveRunStatus.NativeSucceeded?IdleEscapeMove.NativeSucceeded:
                    status==UnitMoveRunStatus.NativeRefused?IdleEscapeMove.NativeRefused:IdleEscapeMove.Other;
                Require(NativeIdleEscapeWorld.ClassifyMove(result,true)==expected,"all SDK statuses distinguish actual result "+status);
                Require(NativeIdleEscapeWorld.ClassifyMove(result,false)==IdleEscapeMove.Other,"foreign source always wins "+status);
            }
            foreach(string fact in new[]{"NativeInvoked","NativeReturned","WrapperReturned","IsCurrentWorld"})
            {
                var result=Result(UnitMoveRunStatus.NativeRefused,0);Set(result,fact,false);
                Require(NativeIdleEscapeWorld.ClassifyMove(result,true)==IdleEscapeMove.Other,"refusal requires "+fact);
            }
            foreach(string failure in new[]{"Failure","WrapperFailure"})
            {
                var result=Result(UnitMoveRunStatus.NativeRefused,0);Set(result,failure,new InvalidOperationException());
                Require(NativeIdleEscapeWorld.ClassifyMove(result,true)==IdleEscapeMove.Other,"exceptions forbid fallback "+failure);
            }
            Require(NativeIdleEscapeWorld.ClassifyMove(Result(UnitMoveRunStatus.NativeRefused,1),true)==IdleEscapeMove.Other,"classification alone cannot forge zero");
            Require(NativeIdleEscapeWorld.ClassifyMove(Result(UnitMoveRunStatus.NativeSucceeded,0),true)==IdleEscapeMove.Other,"classification alone cannot forge success");
            Require(NativeIdleEscapeWorld.ClassifyMove(Result(UnitMoveRunStatus.NativeRefused,-1),true)==IdleEscapeMove.Other,"unsupported native negative is not zero");
            var overridden=Result(UnitMoveRunStatus.NativeRefused,0);Set(overridden,"WrapperResult",1L);
            Require(NativeIdleEscapeWorld.ClassifyMove(overridden,true)==IdleEscapeMove.NativeRefused,"legacy Post success cannot conceal native refusal");
            overridden=Result(UnitMoveRunStatus.NativeSucceeded,1);Set(overridden,"WrapperResult",0L);
            Require(NativeIdleEscapeWorld.ClassifyMove(overridden,true)==IdleEscapeMove.NativeSucceeded,"legacy Post zero cannot hide native publication");
            var postThrew=Result(UnitMoveRunStatus.NativeSucceeded,1);Set(postThrew,"WrapperFailure",new Exception());Set(postThrew,"WrapperReturned",false);
            var actual=NativeIdleEscapeWorld.ClassifyMove(postThrew,true);
            Require(actual==IdleEscapeMove.NativeSucceeded,"native one survives a legacy Post exception as read-only monitoring evidence");
            foreach(bool published in new[]{true,false})
            {
                var world=new World{Actual=actual,Published=published};var owner=new IdleEscapeOwner(world);
                Require(owner.TryStart(Request(),0,out _)==published,"Postthrow actual one still requires coherent live publication "+published);
                Require(world.Relocations==0 && owner.CompletedCount==0,"Postthrow cannot gain a relocation or unobserved completion "+published);
            }
            Set(postThrew,"NativeResult",0L);Set(postThrew,"Status",UnitMoveRunStatus.NativeRefused);
            Require(NativeIdleEscapeWorld.ClassifyMove(postThrew,true)==IdleEscapeMove.Other,"Postthrow actual zero never permits fallback");
        }
        private static UnitMoveRunResult Result(UnitMoveRunStatus status,long actual)
        {
            var result=(UnitMoveRunResult)Activator.CreateInstance(typeof(UnitMoveRunResult),true);
            Set(result,"Status",status);Set(result,"NativeResult",actual);
            foreach(string fact in new[]{"NativeInvoked","NativeReturned","WrapperReturned","IsCurrentWorld"})Set(result,fact,true);
            return result;
        }
        private static void Set(UnitMoveRunResult result,string property,object value)=>
            typeof(UnitMoveRunResult).GetProperty(property,BindingFlags.Public|BindingFlags.Instance).GetSetMethod(true).Invoke(result,new[]{value});
        private static UnitMoveContext Context(long session=1,long generation=1,int unit=1,int x=11,int y=10,int extra=0,string owner="ours")=>
            (UnitMoveContext)Activator.CreateInstance(typeof(UnitMoveContext),BindingFlags.Instance|BindingFlags.NonPublic,null,
                new object[]{1L,0L,session,generation,unit,x,y,extra,owner},null);
        private static UnitMoveCompletion Completion(UnitMoveContext context)=>
            (UnitMoveCompletion)Activator.CreateInstance(typeof(UnitMoveCompletion),BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{context},null);
        private static void NativePhase()
        {
            foreach(var wrong in new[]{Context(session:2),Context(generation:2),Context(unit:2),Context(x:12),Context(y:11),Context(extra:1),Context(owner:null),Context(owner:"foreign")})
            {
                var phase=new IdleEscapeSourcePhase("ours",Request());
                Require(phase.TryBegin(wrong)==null && !phase.Finished,"wrong/nested invocation cannot relax source guard");
            }
            var exact=Context();var current=new IdleEscapeSourcePhase("ours",Request());
            var receipt=current.TryBegin(exact);
            Require(receipt!=null && !current.Finished,"own begin retains source guard through final observer check");
            receipt.Complete(Completion(Context()));
            Require(!current.Finished,"different immutable completion cannot finish source phase");
            receipt.Complete(null);Require(!current.Finished,"null completion cannot finish source phase");
            Require(current.TryBegin(Context())==null,"one phase cannot bind a second original");
            receipt.Complete(Completion(exact));Require(current.Finished,"matching completion relaxes only source phase for final identity check");
            // Even a noninvoked/failed completion ends this pre-original phase;
            // NativeResults independently rejects its missing actual-zero facts.
            receipt.Complete(Completion(exact));Require(current.Finished,"completion is idempotent");
        }
        private static void ArcherIdlePhase()
        {
            foreach(int state in new[]{7,8,11})
            {
                var memory=new CommandJourneyFixture.Memory(eChimps.CHIMP_TYPE_ARCHER,state);
                Require(CommandJourneySnapshot.TryCaptureStationary(eChimps.CHIMP_TYPE_ARCHER,state,memory.Word,memory.Dword,out var intent),"Archer source fixture captures actual idle schema");
                Func<bool> unchanged=()=>intent.Matches(eChimps.CHIMP_TYPE_ARCHER,memory.Word(0x918),memory.Word,memory.Dword);
                var phase=new IdleEscapeSourcePhase("ours",Request());var context=Context();var receipt=phase.TryBegin(context);
                Require(receipt!=null && phase.IsCurrent(true,unchanged),"Archer source proof remains required after own Begin");
                // Model an actual final-original observer changing the native
                // target after our Begin: the SAME production phase callback
                // must deny the original; no source-phase completion occurred.
                memory.Word(0x99C,123);
                Require(!phase.IsCurrent(true,unchanged),"foreign ranged target before final original invalidates Archer authority");
                memory.Word(0x99C,0);memory.Dword(0x6F8,0x10000);
                Require(!phase.IsCurrent(true,unchanged),"foreign target lifetime high word invalidates original and refusal fallback source");
                memory.Dword(0x6F8,0);memory.Word(0x748,20);
                Require(!phase.IsCurrent(true,unchanged),"new deferred order before original defeats source proof");
                memory.Word(0x748,0);memory.Word(0x918,101);
                Require(!phase.IsCurrent(true,unchanged),"native phase change before original supersedes old idle proof");
                receipt.Complete(Completion(context));
                Require(phase.IsCurrent(true,unchanged),"after exact completion only native-output pose may change; outcome checks remain separate");
                Require(!phase.IsCurrent(false,unchanged),"completion never overrides persistent order/world authority");
                Require(!unchanged(),"native phase supersession still defeats later semantic monitoring/fallback");
            }
        }
        private static void PhysicalExit()
        {
            var c=new RescueCandidate{X=10,Y=10,Tile=50};
            Func<int,int,int> northOnly=(x,y)=>x==10 && y==9?91:-1;
            Require(!NativeIdleEscapeWorld.HasPhysicalExit(c,northOnly,t=>false,t=>255),"stale connection bits into blocked terrain are not a physical exit");
            Require(!NativeIdleEscapeWorld.HasPhysicalExit(c,(x,y)=>-1,t=>true,t=>255),"inactive map boundary is not an exit");
            Require(!NativeIdleEscapeWorld.HasPhysicalExit(c,northOnly,t=>true,t=>0),"ordinary neighbour without a connection is not an exit");
            Require(NativeIdleEscapeWorld.HasPhysicalExit(c,northOnly,t=>true,t=>(byte)(t==50?1:0)),"source north edge reaches actual ordinary neighbour");
            Require(NativeIdleEscapeWorld.HasPhysicalExit(c,northOnly,t=>true,t=>(byte)(t==91?16:0)),"reverse neighbour south edge matches native symmetric edge policy");
            Require(!NativeIdleEscapeWorld.HasPhysicalExit(c,northOnly,t=>true,t=>(byte)(t==50?2:0)),"unrelated diagonal connection does not prove northern exit");
        }
        private sealed class World : IIdleEscapeWorld
        {
            internal IdleEscapeMove Actual=IdleEscapeMove.NativeSucceeded;
            internal bool Accept=true,Published=true,Fallback=true,Relocated=true,ArrivalAfterRelocate=true,ThrowMove,ThrowCapture;
            internal int Moves,Relocations,Inspections,Captures;
            internal long Session=1,Order=1;
            internal Action<IdleEscapeTicket> DuringMove,DuringFallback,DuringInspect;
            internal readonly Dictionary<int,IdleEscapeInspection> States=new Dictionary<int,IdleEscapeInspection>();
            public bool TryCapture(IdleEscapeRequest r,out IdleEscapeTicket t,out string reason)
            {Captures++;if(ThrowCapture)throw new Exception();t=Accept?new IdleEscapeTicket(r,new uint[]{7}):null;reason=null;return Accept;}
            public IdleEscapeMove Move(IdleEscapeTicket t,Func<bool> current)
            {Moves++;if(ThrowMove)throw new Exception();DuringMove?.Invoke(t);return current()?Actual:IdleEscapeMove.Other;}
            public bool HasPublishedRoute(IdleEscapeTicket t)=>Published;
            public bool CanFallback(IdleEscapeTicket t){DuringFallback?.Invoke(t);return Fallback;}
            public bool RelocateAndNormalize(IdleEscapeTicket t)
            {Relocations++;if(Relocated && ArrivalAfterRelocate)States[t.UnitId]=IdleEscapeInspection.Arrived;return Relocated;}
            public IdleEscapeInspection Inspect(IdleEscapeTicket t)
            {Inspections++;DuringInspect?.Invoke(t);return t.Request.Session!=Session || t.Request.OrderSerial!=Order?IdleEscapeInspection.Changed:
                States.TryGetValue(t.UnitId,out var state)?state:IdleEscapeInspection.Waiting;}
        }
    }
}
