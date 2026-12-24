using System;
using System.Collections.Generic;
using SHCDESE.Interop;

namespace TrappedUnitRescueTest.Tests
{
    internal static class WorkerResumeLedgerFixture
    {
        private static int checks;
        private static void Check(bool value,string message){checks++;if(!value)throw new InvalidOperationException(message);}
        private static WorkerResumeTicket Ticket(int id)
        {
            WorkerTravelPolicy.TryDescribe(eChimps.CHIMP_TYPE_QUARRY_OX,1,out var rule);
            Func<int,ushort> word=offset=>offset==0x6E6?(ushort)eChimps.CHIMP_TYPE_QUARRY_OX:offset==0x918 || offset==0x990 || offset==0x98E?(ushort)1:offset==0x6EE?(ushort)2:(ushort)0;
            Func<int,uint> dword=offset=>offset==0x6F0?(uint)id:offset==0x93C?33u:0;
            Check(WorkerJourneySnapshot.TryCapture(rule,word,dword,out var job),"fixture snapshot");
            return new WorkerResumeTicket(id,(uint)id,rule.UnitType,1,2,2,33,123,456,job,
                new WorkerBindingSnapshot(rule.RequiredExternalBindings,1,0,1,0,0,0));
        }
        internal static void Run()
        {
            checks=0;var ledger=new WorkerResumeLedger();Check(ledger.CanReserveSlot,"empty ledger has a reservation resource");
            var ticket=Ticket(1);
            Check(ledger.TryReserve(ticket,out var token),"reserve before native mutation");
            Check(!ledger.TryReserve(ticket,out _),"duplicate unit forbidden");
            Check(!ledger.TrySerialize(out _),"transient reservation cannot save");
            Check(ledger.CommitPark(token,10),"commit failed resume");
            Check(!ledger.CommitPark(token,10),"commit once");
            int called=0;
            Check(ledger.Drain(9,512,4,t=>{called++;return WorkerResumeDecision.Retry;})==0 && called==0,"deadline");
            Check(ledger.Drain(10,512,1,t=>{called++;return WorkerResumeDecision.Retry;})==1,"attempt budget");
            Check(ledger.Drain(11,512,1,t=>{called++;return WorkerResumeDecision.Retry;})==0,"backoff");
            for(int i=0;i<8;i++)ledger.Drain(1000+i*1000,512,1,t=>{called++;return WorkerResumeDecision.Retry;});
            Check(called==6 && ledger.Count==1,"bounded retries retain dormant receipt");
            Check(ledger.Drain(20000,512,10,t=>{throw new Exception();})==0,"dormant constant time");
            ledger.MarkWorldMutation();
            Check(ledger.Drain(20000,512,1,t=>WorkerResumeDecision.WaitForGeometry)==1,"geometry rearm");
            ledger.Drain(20001,512,1,t=>{called++;return WorkerResumeDecision.Release;});
            Check(called==6 && ledger.Count==1,"same geometry signal consumed once");
            ledger.MarkWorldMutation();
            Check(ledger.Drain(20002,512,1,t=>WorkerResumeDecision.Release)==1 && ledger.Count==0,"explicit terminal ownership ack");
            Check(!ledger.Release(token),"released token stale");

            ledger.TryReserve(Ticket(2),out var resetToken);ledger.Reset();ledger.TryReserve(Ticket(3),out var newToken);
            Check(!ledger.Release(resetToken) && ledger.Count==1,"reset generation rejects stale token");
            ledger.CommitPark(newToken,0);
            Check(ledger.Drain(0,512,1,t=>{throw new InvalidOperationException();})==1 && ledger.Count==1,"exception retains ownership");
            ledger.MarkWorldMutation();
            Check(ledger.Drain(0,512,1,t=>{Check(!ledger.CanReserveSlot,"draining ledger exposes no new reservation capacity");Check(!ledger.Release(newToken),"callback cannot mutate receipts");return WorkerResumeDecision.Invalidated;})==1 && ledger.Count==0,"new order ack");

            for(int i=1;i<=WorkerResumeLedger.Capacity;i++)
            {Check(ledger.TryReserve(Ticket(i),out var entry),"bounded capacity");Check(ledger.CommitPark(entry,0),"park capacity");}
            Check(!ledger.TryReserve(Ticket(999),out _) && ledger.Count==512 && !ledger.CanReserveSlot,"capacity fails before mutation");
            called=0;
            Check(ledger.Drain(0,7,2,t=>{called++;return WorkerResumeDecision.Release;})==2 && called==2 && ledger.CanReserveSlot,"native cap releases resource slots");
            Check(ledger.Drain(0,1,20,t=>{called++;return WorkerResumeDecision.Release;})==1 && called==3,"visit cap");
            Check(ledger.TrySerialize(out var bytes),"serialize parked");
            var roundtrip=new WorkerResumeLedger();
            Check(roundtrip.TryRestore(bytes,100) && roundtrip.Count==509,"roundtrip all remaining");
            Check(roundtrip.Drain(99,512,2,t=>WorkerResumeDecision.Release)==0,"restore world tick rebound");
            Check(roundtrip.Drain(100,512,2,t=>{Check(t.RequestedX==123 && t.RequestedY==456 && t.TribeGlobalId==33,"goal and identity");return WorkerResumeDecision.Release;})==2,"restore retry");
            // Every truncation is malformed, never partially replaces existing ownership.
            var single=new WorkerResumeLedger();single.TryReserve(Ticket(700),out var singleToken);single.CommitPark(singleToken,0);
            single.TrySerialize(out var one);
            for(int length=0;length<one.Length;length++)
            {var cut=new byte[length];Array.Copy(one,cut,length);Check(!single.TryRestore(cut,0) && single.Count==1,"truncated atomic parse");}
            Mutate(single,one,0,0,"signature");Mutate(single,one,4,255,"version");Mutate(single,one,6,255,"count");
            Mutate(single,one,18,255,"unit type");Mutate(single,one,22,255,"state");
            Mutate(single,one,45,255,"receipt kind");Mutate(single,one,46,255,"binding flags");Mutate(single,one,50,255,"workplace id");
            Mutate(single,one,74,255,"field count");Mutate(single,one,78,255,"field offset");Mutate(single,one,82,255,"field width");
            var extra=new byte[one.Length+1];Array.Copy(one,extra,one.Length);Check(!single.TryRestore(extra,0),"trailing data");
            var two=new byte[10+(one.Length-10)*2];Array.Copy(one,two,one.Length);two[6]=2;
            Array.Copy(one,10,two,one.Length,one.Length-10);Check(!single.TryRestore(two,0),"duplicate ids");
            Check(single.TrySerialize(out var unchanged) && Equal(one,unchanged),"failures preserve exact data");
            Check(single.Drain(0,512,1,t=>{Check(!single.TrySerialize(out _),"save blocked during recovery");return WorkerResumeDecision.WaitForGeometry;})==1,"recovery save gate");
            Check(single.TrySerialize(out var dormant),"dormant save");
            var sleeping=new WorkerResumeLedger();Check(sleeping.TryRestore(dormant,42),"dormant restore");
            Check(sleeping.Drain(999,512,2,t=>WorkerResumeDecision.Release)==0 && sleeping.Count==1,"save never expires hold");
            sleeping.MarkWorldMutation();Check(sleeping.Drain(999,512,2,t=>WorkerResumeDecision.Release)==1,"dormant restore rearm");
            ResyncSnapshot();
            Console.WriteLine("PASS: worker resume ledger "+checks+" checks; bounded ownership, retries, generation and strict binary records; no game execution.");
        }
        private static WorkerResumeTicket LegacyTicket(int id)
        {
            Check(WorkerTravelPolicy.TryDescribeHistorical(eChimps.CHIMP_TYPE_FARMER_WHEAT,2,out var rule),"legacy fixture schema");
            var offsets=new int[rule.FieldCount];var widths=new int[rule.FieldCount];var values=new uint[rule.FieldCount];
            for(int i=0;i<values.Length;i++)
            {
                var field=rule.Field(i);offsets[i]=field.NativeOffset;widths[i]=field.Width;
                values[i]=field.NativeOffset==0x6E6?(uint)rule.UnitType:field.NativeOffset==0x918?2u:
                    field.NativeOffset==0x6EE?2u:field.NativeOffset==0x6F0?(uint)id:
                    field.NativeOffset==0x990 || field.NativeOffset==0x9C0?1u:0u;
            }
            Check(WorkerJourneySnapshot.TryRestoreKnownSnapshot(rule.UnitType,2,offsets,widths,values,out var job),"legacy fixture payload");
            var value=new WorkerResumeTicket(id,(uint)id,rule.UnitType,2,2,0,0,20,30,job,
                new WorkerBindingSnapshot(rule.RequiredExternalBindings,1,1,0,0,0,0));
            Check(value.IsValid,"legacy receipt valid");return value;
        }
        private static void ResyncSnapshot()
        {
            var source=new WorkerResumeLedger();var tokens=new List<WorkerResumeToken>();
            for(int id=1;id<=4;id++)
            {Check(source.TryReserve(Ticket(id),out var token) && source.CommitPark(token,10),"resync source park");tokens.Add(token);}
            Check(source.Release(tokens[1]),"resync source sparse slot");
            Check(source.TryReserve(Ticket(5),out var uncertain),"resync stable uncertain ownership");
            Check(source.ReservedCount==1 && !source.TrySerialize(out _),"save format still rejects uncertain reservations");
            // Advance both schedulers through real operations, rather than assigning private cursors.
            for(int id=201;id<=206;id++)
            {Check(source.TryReserve(LegacyTicket(id),out var token) && source.CommitPark(token,10),"resync legacy park");}
            Check(source.Release(tokens[2]),"resync retains a genuinely sparse slot after later reservations");
            source.Drain(10,4,2,t=>t.UnitId==1?WorkerResumeDecision.Retry:WorkerResumeDecision.WaitForGeometry);
            source.DrainLegacyCivilian(7,1,_=>WorkerLegacyRetirement.Deferred);
            source.MarkWorldMutation();source.Drain(11,2,1,_=>WorkerResumeDecision.Retry);
            Check(source.TryCaptureResync(out var encoded),"resync captures sparse slots, scheduling and reserved uncertainty");
            Check(WorkerResumeLedger.TryPrepareResync(encoded,out var restored),"resync independent prepare");
            Check(restored.Count==source.Count && restored.ReservedCount==1 && restored.LegacyCivilianCount==6,"resync owner counts");
            var old=source.CopyTickets();var fresh=restored.CopyTickets();
            for(int i=0;i<old.Length;i++)Check(old[i].UnitId==fresh[i].UnitId && !ReferenceEquals(old[i],fresh[i]) &&
                !ReferenceEquals(old[i].Job,fresh[i].Job),"resync owns independently decoded immutable ticket data");
            Check(!restored.Release(tokens[0]) && !restored.Release(uncertain),"pre-repair tokens cannot revoke repaired ownership");
            EquivalentResync(source,restored);
            for(int tick=11;tick<45;tick++)
            {
                if(tick==19 || tick==31){source.MarkWorldMutation();restored.MarkWorldMutation();}
                var a=new List<int>();var b=new List<int>();
                WorkerResumeDecision Decision(int id)=>id%3==0?WorkerResumeDecision.WaitForGeometry:WorkerResumeDecision.Retry;
                int attempts=source.Drain(tick,3,2,t=>{a.Add(t.UnitId);return Decision(t.UnitId);});
                int other=restored.Drain(tick,3,2,t=>{b.Add(t.UnitId);return Decision(t.UnitId);});
                Check(attempts==other && string.Join(",",a)==string.Join(",",b),"resync preserves next bounded drain and due/backoff timing");
                a.Clear();b.Clear();
                int legacy=source.DrainLegacyCivilian(3,1,t=>{a.Add(t.UnitId);return WorkerLegacyRetirement.Deferred;});
                int legacyOther=restored.DrainLegacyCivilian(3,1,t=>{b.Add(t.UnitId);return WorkerLegacyRetirement.Deferred;});
                Check(legacy==legacyOther && string.Join(",",a)==string.Join(",",b),"resync preserves exact legacy cursor");
                EquivalentResync(source,restored);
            }
            source.MarkWorldMutation();
            Check(source.Drain(1000,512,1,ticket=>{Check(!source.TryCaptureResync(out _),"resync rejects an active drain callback");return WorkerResumeDecision.WaitForGeometry;})==1,"active resync capture rejection actually executed");
            byte[] original=null;
            Check(WorkerResumeLedger.TryPrepareResync(encoded,out var atomic) && atomic.TryCaptureResync(out original),"atomic prepare fixture");
            // Explicit format-negative cases; the source and a previously prepared ledger stay untouched.
            void Reject(byte[] bytes,string reason)
            {
                Check(!WorkerResumeLedger.TryPrepareResync(bytes,out var rejected) && rejected==null,reason);
                Check(atomic.TryCaptureResync(out var after) && Equal(original,after),"failed prepare cannot mutate published replacement");
            }
            for(int length=0;length<encoded.Length;length++)
            {var cut=new byte[length];Array.Copy(encoded,cut,length);Reject(cut,"resync truncation");}
            var trailing=new byte[encoded.Length+1];Array.Copy(encoded,trailing,encoded.Length);Reject(trailing,"resync trailing data");
            Reject(new byte[WorkerResumeLedger.MaximumResyncBytes+1],"resync bounded envelope");
            void BadInt(int at,int value,string reason)
            {var bytes=(byte[])encoded.Clone();Array.Copy(BitConverter.GetBytes(value),0,bytes,at,4);Reject(bytes,reason);}
            BadInt(22,-1,"resync negative scheduler cursor");BadInt(26,WorkerResumeLedger.Capacity+1,"resync invalid dirty count");
            BadInt(30,WorkerResumeLedger.Capacity,"resync invalid legacy cursor");BadInt(34,int.MaxValue,"resync invalid ticket payload length");
            int metadata=42+BitConverter.ToInt32(encoded,34);
            BadInt(metadata+25,BitConverter.ToInt32(encoded,metadata),"resync duplicate or unordered slot");
            BadInt(metadata+4,9999,"resync ticket metadata identity mismatch");
            var duplicateSerial=(byte[])encoded.Clone();Array.Copy(encoded,metadata+8,duplicateSerial,metadata+25+8,8);Reject(duplicateSerial,"resync duplicate serial");
            var negativeDue=(byte[])encoded.Clone();Array.Copy(BitConverter.GetBytes(-1L),0,negativeDue,metadata+16,8);Reject(negativeDue,"resync negative due time");
            var invalidPark=(byte[])encoded.Clone();invalidPark[metadata+24]=2;Reject(invalidPark,"resync strict parked discriminator");
            var full=new WorkerResumeLedger();
            for(int id=1;id<=WorkerResumeLedger.Capacity;id++)Check(full.TryReserve(Ticket(id),out _),"resync full uncertain owner domain");
            Check(full.TryCaptureResync(out var maximum) && maximum.Length<=WorkerResumeLedger.MaximumResyncBytes &&
                WorkerResumeLedger.TryPrepareResync(maximum,out var all) && all.ReservedCount==WorkerResumeLedger.Capacity,
                "resync retains every bounded uncertain owner without changing save format");
        }
        private static void EquivalentResync(WorkerResumeLedger a,WorkerResumeLedger b)
        {
            byte[] left=null,right=null;
            Check(a.TryCaptureResync(out left) && b.TryCaptureResync(out right),"equivalence capture");
            // Resync deliberately revokes token generations; every scheduling and identity byte otherwise agrees.
            Array.Clear(left,6,sizeof(long));Array.Clear(right,6,sizeof(long));
            Check(Equal(left,right),"exact resync scheduling state remains equivalent after the same operations");
        }
        private static void Mutate(WorkerResumeLedger ledger,byte[] source,int index,byte value,string name)
        {var copy=(byte[])source.Clone();copy[index]=value;Check(!ledger.TryRestore(copy,0) && ledger.Count==1,name);}
        private static bool Equal(byte[] a,byte[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
    }
}
