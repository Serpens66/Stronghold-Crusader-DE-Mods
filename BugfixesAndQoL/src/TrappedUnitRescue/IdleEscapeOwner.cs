using System;
using System.Collections.Generic;
using System.IO;

namespace BugfixesAndQoL.TrappedUnitRescue
{
    internal enum IdleEscapeState { Rejected, InProgress, Completed, Superseded, Expired, AwaitResources }
    internal enum IdleEscapeInspection { Changed, Waiting, Arrived }
    internal enum IdleEscapeMove { Other, NativeRefused, NativeSucceeded }
    internal sealed class IdleEscapeRequest
    {
        internal readonly long Session, Generation, OrderSerial;
        internal readonly UnitSnapshot Before;
        internal readonly RescueCandidate Candidate;
        internal readonly bool InitialCrewAliasProof;
        internal IdleEscapeRequest(long session,long generation,long orderSerial,UnitSnapshot before,RescueCandidate candidate,bool initialCrewAliasProof)
        {Session=session;Generation=generation;OrderSerial=orderSerial;Before=before;Candidate=candidate;InitialCrewAliasProof=initialCrewAliasProof;}
    }
    internal sealed class IdleEscapeTicket
    {
        internal readonly IdleEscapeRequest Request;
        internal readonly uint[] Semantic;
        internal IdleEscapeTicket(IdleEscapeRequest request,uint[] semantic)
        {Request=request??throw new ArgumentNullException(nameof(request));Semantic=semantic==null?new uint[0]:(uint[])semantic.Clone();}
        internal int UnitId=>Request.Before.Id;
    }
    internal interface IIdleEscapeWorld
    {
        bool TryCapture(IdleEscapeRequest request,out IdleEscapeTicket ticket,out string reason);
        IdleEscapeMove Move(IdleEscapeTicket ticket,Func<bool> stillOwned);
        bool HasPublishedRoute(IdleEscapeTicket ticket);
        bool CanFallback(IdleEscapeTicket ticket);
        bool RelocateAndNormalize(IdleEscapeTicket ticket);
        IdleEscapeInspection Inspect(IdleEscapeTicket ticket);
    }
    // A new, bounded escape instruction, never a read-only route query. It owns no
    // worker arrival barrier and never restores an earlier AI state or order.
    internal sealed class IdleEscapeOwner
    {
        private sealed class Receipt { internal IdleEscapeTicket Ticket;internal uint Started;internal LinkedListNode<Receipt> Node; }
        private readonly IIdleEscapeWorld world;
        private readonly int capacity,perTick;
        private readonly uint deadline;
        private readonly Dictionary<int,Receipt> receipts=new Dictionary<int,Receipt>();
        private readonly LinkedList<Receipt> schedule=new LinkedList<Receipt>();
        // The native inspector captures 34 words + 6 dwords and 12 siege values.
        // Snapshot payloads retain the existing pending codec's 16 KiB wire bound.
        private const int MaximumSemanticWords=52,MaximumSnapshotBytes=16384;
        private const int ResyncHeaderBytes=36,ResyncReceiptBytes=4+8+1+16+4+MaximumSnapshotBytes+4+MaximumSemanticWords*4;
        private const uint ResyncSignature=0x49455253;
        internal const int MaximumResyncBytes=ResyncHeaderBytes+NativeRelocation.MaximumUnitId*ResyncReceiptBytes;
        internal int ResyncMaximumBytes=>ResyncHeaderBytes+Math.Min(capacity,NativeRelocation.MaximumUnitId)*ResyncReceiptBytes;
        private bool executing,requiresResyncBinding;
        private bool hasAdvanced;
        private uint lastAdvanced;
        internal bool IsExecutingNativeCall=>executing;
        internal long CompletedCount {get;private set;}
        internal int Count=>receipts.Count;
        internal IdleEscapeState LastState {get;private set;}=IdleEscapeState.Rejected;
        internal IdleEscapeOwner(IIdleEscapeWorld world,int capacity=64,int perTick=8,uint deadlineTicks=600)
        {
            if(capacity<1 || perTick<1 || deadlineTicks<1 || deadlineTicks>=0x80000000u)throw new ArgumentOutOfRangeException();
            this.world=world??throw new ArgumentNullException(nameof(world));this.capacity=capacity;this.perTick=perTick;deadline=deadlineTicks;
        }
        internal bool Owns(IdleEscapeTicket ticket)=>ticket!=null && receipts.TryGetValue(ticket.UnitId,out var receipt) && ReferenceEquals(receipt.Ticket,ticket);
        internal bool Contains(int unitId)=>receipts.ContainsKey(unitId);
        // A new proved trap may retire its own existing observation before TryStart.
        // This query itself never releases it or permits a duplicate instruction.
        internal bool HasCapacityFor(int unitId)=>!executing && (receipts.Count<capacity || receipts.ContainsKey(unitId));
        internal void Release(int unitId)
        {if(receipts.TryGetValue(unitId,out var receipt)){if(receipt.Node!=null)schedule.Remove(receipt.Node);receipts.Remove(unitId);}}
        internal void Clear(){receipts.Clear();schedule.Clear();hasAdvanced=false;requiresResyncBinding=false;}
        internal bool TryStart(IdleEscapeRequest request,uint tick,out string reason)
        {
            LastState=IdleEscapeState.Rejected;reason="idle-escape-rejected";
            if(executing || requiresResyncBinding || request?.Before==null)return false;
            if(receipts.ContainsKey(request.Before.Id)){reason="idle-escape-already-owned";return false;}
            if(receipts.Count>=capacity){LastState=IdleEscapeState.AwaitResources;reason="idle-escape-capacity";return false;}
            IdleEscapeTicket ticket;
            try {if(!world.TryCapture(request,out ticket,out reason) || ticket==null || !ReferenceEquals(ticket.Request,request))return false;}
            catch {reason="idle-escape-capture-failed";return false;}
            var receipt=new Receipt{Ticket=ticket,Started=tick};receipts.Add(ticket.UnitId,receipt);
            // Reservation precedes every native call, including synchronous callbacks.
            executing=true;
            try
            {
                var move=world.Move(ticket,()=>Owns(ticket));
                if(!Owns(ticket)){LastState=IdleEscapeState.Superseded;reason="idle-escape-authority-lost";return false;}
                if(move==IdleEscapeMove.NativeSucceeded && world.HasPublishedRoute(ticket))
                {
                    var state=world.Inspect(ticket);
                    if(!Owns(ticket)){LastState=IdleEscapeState.Superseded;reason="idle-escape-authority-lost";return false;}
                    if(state==IdleEscapeInspection.Arrived){Release(ticket.UnitId);CompletedCount++;LastState=IdleEscapeState.Completed;reason="idle-escape-arrived";return true;}
                    if(state==IdleEscapeInspection.Waiting){receipt.Node=schedule.AddLast(receipt);LastState=IdleEscapeState.InProgress;reason="idle-escape-native-route-in-progress";return true;}
                }
                else if(move==IdleEscapeMove.NativeRefused && world.CanFallback(ticket) && Owns(ticket) &&
                    world.RelocateAndNormalize(ticket) && Owns(ticket) && world.Inspect(ticket)==IdleEscapeInspection.Arrived && Owns(ticket))
                {Release(ticket.UnitId);CompletedCount++;LastState=IdleEscapeState.Completed;reason="idle-escape-native-refusal-local-arrival";return true;}
                Release(ticket.UnitId);reason="idle-escape-not-proven";return false;
            }
            catch {Release(ticket.UnitId);reason="idle-escape-call-failed";return false;}
            finally {executing=false;}
        }
        internal bool HasSameConfiguration(IdleEscapeOwner other)=>other!=null &&
            capacity==other.capacity && perTick==other.perTick && deadline==other.deadline;

        // Capture/prepare inspect managed evidence only. No planner, relocation,
        // or world callback is invoked, and original process-local IDs stay local.
        internal bool TryCaptureResync(out byte[] data)
        {
            data=null;
            if(executing || receipts.Count!=schedule.Count || receipts.Count>NativeRelocation.MaximumUnitId ||
                CompletedCount<0 || !Enum.IsDefined(typeof(IdleEscapeState),LastState))return false;
            try
            {
                using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream))
                {
                    writer.Write(ResyncSignature);writer.Write((ushort)1);
                    writer.Write(capacity);writer.Write(perTick);writer.Write(deadline);
                    writer.Write(CompletedCount);writer.Write((byte)LastState);writer.Write(hasAdvanced);writer.Write(lastAdvanced);
                    writer.Write(receipts.Count);
                    var seen=new HashSet<int>();
                    foreach(var receipt in schedule)
                    {
                        var ticket=receipt.Ticket;var request=ticket?.Request;var before=request?.Before;
                        if(before==null || !Owns(ticket) || !seen.Add(before.Id) || receipt.Node==null ||
                            !ReferenceEquals(receipt.Node.List,schedule) || !ReferenceEquals(receipt.Node.Value,receipt) ||
                            request.OrderSerial<0 || ticket.Semantic.Length>MaximumSemanticWords || !ValidCandidate(request) ||
                            !RescuePendingCodec.TryEncode(new RescuePendingCandidate<UnitSnapshot>("idle-escape-resync",before,0,0,0),out byte[] snapshot))return false;
                        writer.Write(receipt.Started);writer.Write(request.OrderSerial);writer.Write(request.InitialCrewAliasProof);
                        var candidate=request.Candidate;writer.Write(candidate.X);writer.Write(candidate.Y);writer.Write(candidate.Tile);writer.Write(candidate.Distance);
                        writer.Write(snapshot.Length);writer.Write(snapshot);
                        writer.Write(ticket.Semantic.Length);foreach(uint value in ticket.Semantic)writer.Write(value);
                    }
                    writer.Flush();if(stream.Length>ResyncMaximumBytes)return false;
                    data=stream.ToArray();return true;
                }
            }
            catch(InvalidDataException){return false;}catch(IOException){return false;}catch(ArgumentException){return false;}catch(OverflowException){return false;}
        }
        internal static bool TryPrepareResync(byte[] data,IIdleEscapeWorld sameStableWorld,out IdleEscapeOwner replacement)
        {
            replacement=null;if(data==null || data.Length<ResyncHeaderBytes || data.Length>MaximumResyncBytes || sameStableWorld==null)return false;
            try
            {
                using(var stream=new MemoryStream(data,false))using(var reader=new BinaryReader(stream))
                {
                    if(reader.ReadUInt32()!=ResyncSignature || reader.ReadUInt16()!=1)return false;
                    int capacity=reader.ReadInt32(),perTick=reader.ReadInt32();uint deadline=reader.ReadUInt32();
                    long completed=reader.ReadInt64();var state=(IdleEscapeState)reader.ReadByte();bool advanced=ReadBoolean(reader);
                    uint last=reader.ReadUInt32();int count=reader.ReadInt32();
                    if(capacity<1 || perTick<1 || deadline<1 || deadline>=0x80000000u || completed<0 ||
                        !Enum.IsDefined(typeof(IdleEscapeState),state) || count<0 || count>capacity || count>NativeRelocation.MaximumUnitId ||
                        count>(stream.Length-stream.Position)/37)return false;
                    var prepared=new IdleEscapeOwner(sameStableWorld,capacity,perTick,deadline)
                    {CompletedCount=completed,LastState=state,hasAdvanced=advanced,lastAdvanced=last,requiresResyncBinding=true};
                    if(data.Length>prepared.ResyncMaximumBytes)return false;
                    for(int i=0;i<count;i++)
                    {
                        uint started=reader.ReadUInt32();long order=reader.ReadInt64();bool crew=ReadBoolean(reader);
                        var candidate=new RescueCandidate{X=reader.ReadInt32(),Y=reader.ReadInt32(),Tile=reader.ReadInt32(),Distance=reader.ReadInt32()};
                        int length=reader.ReadInt32();
                        if(order<0 || length<1 || length>MaximumSnapshotBytes || length>stream.Length-stream.Position)return false;
                        if(!RescuePendingCodec.TryDecode(RescuePendingCodec.ReadExact(reader,length),out var record) ||
                            record.Source!="idle-escape-resync" || record.Age!=0 || record.Attempts!=0 || record.RetryIn!=0)return false;
                        int semantic=reader.ReadInt32();
                        if(semantic<0 || semantic>MaximumSemanticWords || semantic>(stream.Length-stream.Position)/sizeof(uint))return false;
                        var values=new uint[semantic];for(int j=0;j<semantic;j++)values[j]=reader.ReadUInt32();
                        var request=new IdleEscapeRequest(0,0,order,record.Snapshot,candidate,crew);
                        if(!ValidCandidate(request) || prepared.receipts.ContainsKey(record.Snapshot.Id))return false;
                        var receipt=new Receipt{Ticket=new IdleEscapeTicket(request,values),Started=started};
                        prepared.receipts.Add(receipt.Ticket.UnitId,receipt);receipt.Node=prepared.schedule.AddLast(receipt);
                    }
                    if(stream.Position!=stream.Length)return false;
                    replacement=prepared;return true;
                }
            }
            catch(InvalidDataException){return false;}catch(IOException){return false;}catch(ArgumentException){return false;}catch(OverflowException){return false;}
        }
        private static bool ReadBoolean(BinaryReader reader)
        {byte value=reader.ReadByte();if(value>1)throw new InvalidDataException("Invalid idle resync boolean.");return value!=0;}
        private static bool ValidCandidate(IdleEscapeRequest request)
        {
            var candidate=request.Candidate;
            foreach(var old in request.Before.Candidates)
                if(old.X==candidate.X && old.Y==candidate.Y && old.Tile==candidate.Tile && old.Distance==candidate.Distance)return true;
            return false;
        }
        // Completion runs after APIShared reopens this peer's new world. Tickets
        // are re-created atomically; pre-repair ticket identities never regain ownership.
        internal bool RebindResync(long session,long generation,Func<int,long> currentOrderSerial)
        {
            if(executing || session<=0 || generation<=0 || currentOrderSerial==null)return false;
            // A disabled or retired world may already have cleared every receipt.
            // No old authority remains to bind, and the next mission can start fresh.
            if(!requiresResyncBinding)return receipts.Count==0;
            var rebound=new List<KeyValuePair<Receipt,IdleEscapeTicket>>(schedule.Count);
            foreach(var receipt in schedule)
            {
                var old=receipt.Ticket;long order=currentOrderSerial(old.UnitId);if(order<0)return false;
                var r=old.Request;
                rebound.Add(new KeyValuePair<Receipt,IdleEscapeTicket>(receipt,new IdleEscapeTicket(
                    new IdleEscapeRequest(session,generation,order,r.Before,r.Candidate,r.InitialCrewAliasProof),old.Semantic)));
            }
            foreach(var item in rebound)item.Key.Ticket=item.Value;
            requiresResyncBinding=false;return true;
        }
        internal int Advance(uint tick)
        {
            if(executing || requiresResyncBinding || hasAdvanced && lastAdvanced==tick)return 0;
            hasAdvanced=true;lastAdvanced=tick;
            int processed=0,available=Math.Min(perTick,schedule.Count);
            while(processed<available && schedule.Count!=0)
            {
                var receipt=schedule.First.Value;schedule.RemoveFirst();receipt.Node=null;var ticket=receipt.Ticket;
                if(!Owns(ticket))continue;
                processed++;
                if(unchecked(tick-receipt.Started)>=deadline)
                {Release(ticket.UnitId);LastState=IdleEscapeState.Expired;continue;}
                IdleEscapeInspection state;
                try {state=world.Inspect(ticket);}catch{state=IdleEscapeInspection.Changed;}
                if(!Owns(ticket))continue;
                if(state==IdleEscapeInspection.Waiting)receipt.Node=schedule.AddLast(receipt);
                else {Release(ticket.UnitId);if(state==IdleEscapeInspection.Arrived)CompletedCount++;LastState=state==IdleEscapeInspection.Arrived?IdleEscapeState.Completed:IdleEscapeState.Superseded;}
            }
            return processed;
        }
    }
}
