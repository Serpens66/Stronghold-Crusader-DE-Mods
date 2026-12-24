using System;
using System.Threading;

namespace Spectator.LordOverview {
 // One producer claims a prepared job; the main thread consumes only after the release publication.
 // Cancel never clears storage owned by a running producer. Its result is discarded on completion.
 internal sealed class DeferredRead {
  private readonly Action copy;
  private int state; // idle, queued, running, complete
  private bool retired;
  private Exception error;
  private double fallbackAt;
  internal DeferredRead(Action copy){this.copy=copy;}
  internal bool Busy=>Volatile.Read(ref state)!=0;
  internal bool Complete=>Volatile.Read(ref state)==3;
  internal void Queue(double now=0){if(Busy)throw new InvalidOperationException("Read still owns its buffer.");retired=false;error=null;fallbackAt=now+2;Volatile.Write(ref state,1);}
  internal bool Poll(double now,PreparedRead reader){
   if(Volatile.Read(ref state)==1 && now>=fallbackAt){fallbackAt=now+2;reader.TryRead();}
   return Complete;
  }
  internal void Run(){if(Interlocked.CompareExchange(ref state,2,1)!=1)return;try{copy();}catch(Exception failure){error=failure;}finally{Volatile.Write(ref state,3);}}
  internal void Cancel(){retired=true;Interlocked.CompareExchange(ref state,0,1);}
  internal bool Take(out Exception failure){failure=null;if(!Complete)return false;bool valid=!retired;failure=error;Volatile.Write(ref state,0);return valid;}
 }
 // Both production and fixtures execute this exact nonblocking critical section.
 internal sealed class PreparedRead {
  private readonly object gate;
  private readonly Action copy;
  private int reading;
  internal PreparedRead(object gate,Action copy){this.gate=gate;this.copy=copy;}
  internal bool TryRead(){
   if(Interlocked.CompareExchange(ref reading,1,0)!=0)return false;
   bool taken=false;
   try {Monitor.TryEnter(gate,ref taken);if(!taken)return false;copy();return true;}
   finally {if(taken)Monitor.Exit(gate);Volatile.Write(ref reading,0);}
  }
 }

 internal struct ResourceSnapshot {internal bool Present,Defeated;internal uint Popularity;internal int Fear;}
 // Private working storage, never delivered to providers or the view. Prepare runs before TryEnter.
 internal sealed class RawSnapshot {
  internal readonly int[] Merit=new int[9*5];
  internal readonly ResourceSnapshot[] Resources=new ResourceSnapshot[9];
  internal readonly byte[] History;
  internal bool HasHistory,LocalValid,Eliminated;
  internal int Controlled;
  internal RawSnapshot(int historyBytes){History=new byte[historyBytes];}
  internal void Prepare(bool historyDue,RawSnapshot previous){
   Array.Clear(Merit,0,Merit.Length);Array.Clear(Resources,0,Resources.Length);Controlled=0;LocalValid=Eliminated=false;
   if(historyDue)Array.Clear(History,0,History.Length);else Buffer.BlockCopy(previous.History,0,History,0,History.Length);
   HasHistory=historyDue || previous.HasHistory;
  }
  internal void Clear(){Array.Clear(Merit,0,Merit.Length);Array.Clear(Resources,0,Resources.Length);Array.Clear(History,0,History.Length);HasHistory=LocalValid=Eliminated=false;Controlled=0;}
 }

 // OnTick only counts. All clock/cadence decisions belong to the GUI/main thread.
 internal sealed class OverviewRefreshGate {
  private const double RefreshSeconds=3;
  private long ticks,lastReadTick;
  private int requested,attemptRequest;
  private bool retry,working;
  private double nextAttempt=double.NegativeInfinity;
  internal long TickVersion=>Interlocked.Read(ref ticks);
  internal void Tick(bool visible){if(visible)Interlocked.Increment(ref ticks);}
  internal void Request(){requested++;}
  internal void Reset(){working=false;Cancel();}
  internal void Cancel(){lastReadTick=TickVersion;attemptRequest=requested;retry=false;nextAttempt=double.NegativeInfinity;}
  internal bool TryBegin(double now){
   if(working || now<nextAttempt)return false;
   if(requested==attemptRequest && !retry && TickVersion==lastReadTick)return false;
   working=true;nextAttempt=now+RefreshSeconds;attemptRequest=requested;return true;
  }
  internal void End(double now,bool success,long readTick=0){
   working=false;retry=!success;
   if(success){lastReadTick=readTick;nextAttempt=now+RefreshSeconds;}
  }
 }
}
