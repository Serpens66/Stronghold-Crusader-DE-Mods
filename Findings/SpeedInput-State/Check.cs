using R=EngineInterface.PlayStateReturnData;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
class Check {
 const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
 static Type state, export, speed, psr;
 static FieldInfo F(Type t,string f){return t.GetField(f,Flags);}
 static object Call(string m,params object[] a){return state.GetMethod(m,Flags).Invoke(null,a);}
 static void Set(byte[] raw,string name,byte n){raw[Marshal.OffsetOf(psr,name).ToInt32()]=n;}
 static object Step(byte[] raw,int id,bool shown,int kind=4){
  F(export,"StepShown").SetValue(null,shown);
  return Call("Copy",Call("Deser",raw),new int[]{id,kind});
 }
 static object Read(object o,string f){return o.GetType().GetField(f).GetValue(o);}
 static int[] Ids(object o){return (int[])Read(o,"selectedChimps");}
 static unsafe R Direct(byte[] bytes) {
  if(bytes.Length!=sizeof(R))throw new Exception("size");
  fixed(byte* p=bytes) return *(R*)p;
 }
 static unsafe void Verify(){
  var read=(Func<byte[],R>)Delegate.CreateDelegate(typeof(Func<byte[],R>),typeof(EngineInterface).GetMethod("Deserialize",Flags).MakeGenericMethod(typeof(R)));
  var copy=(Func<R,int[],EngineInterface.PlayState>)Delegate.CreateDelegate(typeof(Func<R,int[],EngineInterface.PlayState>),typeof(EngineInterface).GetMethod("CopyPlayStateStruct",Flags));
  var bytes=new byte[Marshal.SizeOf(psr)];
  Console.WriteLine("size {0} managed {1}",bytes.Length,sizeof(R));
  var random=new Random(478);
  int cases=0;
  for(int n=0;n<bytes.Length+1000;n++){
   if(n<bytes.Length){Array.Clear(bytes,0,bytes.Length);bytes[n]=255;}else random.NextBytes(bytes);
   R a=read(bytes),b=Direct(bytes);
   for(int i=0;i<bytes.Length;i++)if(((byte*)&a)[i]!=((byte*)&b)[i])throw new Exception("Mismatch "+i);
   cases++;
  }
  Console.WriteLine("byte comparisons {0} passed",cases);
  Array.Clear(bytes,0,bytes.Length);
  Set(bytes,"numSelectedChimps",1);
  var ids=new int[]{21,4};
  var prior=copy(Direct(bytes),ids);
  ids[0]=22; Set(bytes,"troops_show_attack_here_number_rocks",3);
  var next=copy(Direct(bytes),ids);
  if(Ids(prior)[0]!=21||Ids(next)[0]!=22||next.troops_show_attack_here_number_rocks!=3||Object.ReferenceEquals(Ids(prior),Ids(next)))throw new Exception("publication");
  Console.WriteLine("fresh copy passed");
  Func<byte[],R> direct=Direct;
  foreach(var reader in new[]{read,direct,direct,read}){
   var sw=System.Diagnostics.Stopwatch.StartNew();
   long sum=0;
   for(int i=0;i<100000;i++)sum+=reader(bytes).numSelectedChimps;
   Console.WriteLine("{0} {1} {2:F2}ms",reader.Method.Name,sum,sw.Elapsed.TotalMilliseconds);
  }
 }
 static void Main(string[] dirs){
  AppDomain.CurrentDomain.AssemblyResolve+=(o,e)=>{
    foreach(var dir in dirs){var file=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");if(File.Exists(file))return Assembly.LoadFrom(file);}
    return null;
  };
  var game=Assembly.LoadFrom(Path.Combine(dirs[0],"Assembly-CSharp.dll"));
  var cara=Assembly.LoadFrom(Path.Combine(dirs[1],"xCara_SpeedAndInputDE.dll"));
  psr=game.GetType("EngineInterface+PlayStateReturnData",true);
  state=cara.GetType("xCara.SpeedAndInputDE.State",true);
  export=cara.GetType("xCara.SpeedAndInputDE.Export",true);
  speed=cara.GetType("xCara.SpeedAndInputDE.SpeedPart",true);
  Verify();
  Call("Init");
  if(!(bool)F(state,"_ready").GetValue(null))throw new Exception("incompatible");
  F(speed,"StepActive").SetValue(null,true);
  Console.WriteLine("layout initialized");
  foreach(var mode in new[]{"shown","hidden","noLean","pulse","watched","reset","alias","ammo","lord","repair","type","identical"}){
   Call("Reset");
   F(state,"Lean").SetValue(null,mode!="noLean");
   var raw=new byte[Marshal.SizeOf(psr)];
   Set(raw,"numSelectedChimps",1);
   var prev=Step(raw,21,true);
   if(mode=="reset")Call("Reset");
   if(mode=="alias")Ids(prev)[0]=99;
   if(mode=="ammo")Set(raw,"troops_show_attack_here_number_rocks",3);
   if(mode=="pulse")Set(raw,"completeSelectionBox",1);
   if(mode=="watched")Set(raw,"in_chimp",1);
   if(mode=="lord")Set(raw,"lordOnlySelected",1);
   if(mode=="repair")Set(raw,"can_do_repairs",1);
   int id=mode=="lord"||mode=="repair"||mode=="type"||mode=="alias"||mode=="ammo"||mode=="identical"?21:22;
   int type=mode=="type"?5:4;
   var result=Step(raw,id,mode=="shown",type);
   bool changed=(bool)F(state,"Changed").GetValue(null);
   Call("Reset");
   var reference=Step(raw,id,true,type);
   bool diff=Ids(result)[0]!=Ids(reference)[0];
   foreach(var f in new[]{"troops_show_attack_here_number_rocks","lordOnlySelected","can_do_repairs","selectedChimpTypes"}){
    object a=Read(result,f),b=Read(reference,f);
    if(a is int[]){a=((int[])a)[0];b=((int[])b)[0];}
    if(!object.Equals(a,b)){diff=true;Console.WriteLine("  {0}={1}/{2}",f,a,b);}
   }
   if(diff!=(mode=="hidden"||mode=="alias"||mode=="ammo"||mode=="lord"||mode=="repair"||mode=="type"))throw new Exception("changed result "+mode);
   Console.WriteLine("{0} changed={1} id={2}/{3} ammo={4}/{5} shared={6}",mode,changed,Ids(result)[0],Ids(reference)[0],Read(result,"troops_show_attack_here_number_rocks"),Read(reference,"troops_show_attack_here_number_rocks"),Object.ReferenceEquals(Ids(prev),Ids(result)));
  }
 }
}
