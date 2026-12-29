param([Parameter(Mandatory=$true)][string]$Managed)
# Run after build.ps1. Exercise the order packet in the built mod, then compile
# the state codecs with stand-ins for scene objects and a fixed clock.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$net=New-Item -ItemType Directory -Path "$repo\build\wire-$([guid]::NewGuid())"
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
foreach($n in 'UnityEngine.dll','UnityEngine.Networking.dll','Assembly-CSharp-firstpass.dll','Brix.Core.dll','brix-common.dll','UnityEngine.UI.dll'){Copy-Item "$Managed\$n" $net.FullName}
Copy-Item "$repo\mod\CastleStoryPlus.dll" $net.FullName
Push-Location $net.FullName
try {
& $csc /nologo /out:Orders.exe /r:UnityEngine.dll /r:UnityEngine.Networking.dll /r:CastleStoryPlus.dll "$PSScriptRoot\Orders.cs"
if($LASTEXITCODE){throw 'Order probe compile failed'}
& .\Orders.exe
if($LASTEXITCODE){throw 'Order probe failed'}
& $csc /nologo /out:Groups.exe /r:UnityEngine.dll /r:UnityEngine.Networking.dll /r:CastleStoryPlus.dll "$PSScriptRoot\Groups.cs"
if($LASTEXITCODE){throw 'Group probe compile failed'}
& .\Groups.exe
if($LASTEXITCODE){throw 'Group probe failed'}
$s=Get-Content "$repo\src\BallistaNetwork.cs" -Raw
function Section([string]$text,[string]$from,[string]$to){$a=$text.IndexOf($from);$b=$text.IndexOf($to,$a);if($a -lt 0 -or $b -lt $a){throw $from};return $text.Substring($a,$b-$a)}
$wire=(Section $s '    ushort inventory;' '    internal void Strike')+(Section $s '    void WriteImpacts' '    internal void Fired')+(Section $s '    public override bool OnSerialize' '            if (!shot.visual)')+"}}"
$wire=$wire.Replace('Time.unscaledTime','now').Replace('GameObject worker','State worker').Replace('worker.GetComponent<NetworkIdentity>().netId','worker.netId').Replace('Transform frame, Transform bow','State frame, State bow')
$wire=$wire.Replace('override ','').Replace('Time.time','12f').Replace('ClientScene.FindLocalObject(hit.unit)','(object)null').Replace('BallistaBolt projectile','bool projectile').Replace('GameObject visual','bool visual')
$wire+=Section $s '    void OnDisable()' ("`n"+'}')
$load=Section (Get-Content "$repo\src\BoltSupply.cs" -Raw) '    public override bool OnSerialize' '    void Changed'
$load=$load.Replace('override ','')
$supply=Get-Content "$repo\src\BoltSupply.cs" -Raw
$release=(Section $supply '    void Changed()' '    static BallistaRack Template').Replace('NetworkServer.active','active').Replace('void ReleaseCourier','public void ReleaseCourier')
$shelf=(Section $supply '    int OnShelf' '    public bool depot').Trim()
$kit=Get-Content "$repo\src\MaceKit\Runtime.cs" -Raw
$gear=(Section $kit ' const uint GearDirty' ' [ThreadStatic]')+(Section $kit ' public static bool WriteGear' '  if(UnityEngine.Networking.NetworkServer.active && tool.isServer)')
$gear=$gear.Replace('Tool tool','int tool').Replace('SaveKind(tool)','tool')
$state=Section (Get-Content "$repo\src\BallistaRack.cs" -Raw) '    readonly BoltKind[] reserve' '    public void CyclePreference'
@"
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
enum BoltKind {Empty,Wood,Iron}
enum BoltHit {Pierce,Unit,Surface}
class Depot {
 public System.Collections.Generic.List<NetworkInstanceId> benchHands;
 public $shelf
 public uint syncVarDirtyBits;public int count;public BoltKind kind,filter;public bool manual,picked;public NetworkInstanceId hauler;
 public bool active=true,Reserved=true;
 public object courier=new object();
 public int shows,locks;
 void Show(){shows++;}
 void Lock(){locks++;}
 void SetDirtyBit(uint bits){syncVarDirtyBits|=bits;}
 $release
 $load
}
class Rack {
 void Refresh(){}
 $state
}
class Aim {
 public byte Flags;public NetworkInstanceId TargetId;public Vector3 Point;
 public void Receive(byte f,NetworkInstanceId id,Vector3 p){Flags=f;TargetId=id;Point=p;}
}
class State {
 public State parent,cord,transform;
 public Quaternion rotation,localRotation;
 NetworkInstanceId netId;
 public static implicit operator bool(State obj){return obj!=null;}
 float now;
 uint syncVarDirtyBits;
 void SetDirtyBit(uint bits){syncVarDirtyBits|=bits;}
 Rack rack=new Rack(); Aim aim=new Aim();State fire;
 int seen;
 void Bind(){}
 void RemoveShot(int i){shots[i]=null;}
 void PlayImpact(ImpactEvent e,object o){Check(e.number==++seen && e.point.x==e.number && e.rotation.w==.75f && (e.type!=BoltHit.Unit||e.unit.Value==805));}
 static void Check(bool ok){if(!ok)throw new Exception("Network round trip failed");}
 $wire
 $gear
  Check((encoded&3)==tool);
 }
 static void GearAndStock(){
  int runs=0;
  foreach(bool initial in new[]{true,false})
  for(uint bits=0;bits<8;bits++)
  for(int marker=0;marker<4;marker++)
  for(int carry=0;carry<3;carry++){
   var w=new NetworkWriter();
   bool sent=WriteGear(false,marker,w,initial,bits);
   Check(sent==(initial||(bits&4)!=0));
   var source=new Depot{count=4,kind=BoltKind.Iron,picked=carry>0,manual=carry==2,syncVarDirtyBits=1};
   source.OnSerialize(w,initial);
   var r=new NetworkReader(w.ToArray());
   ReadGear(marker,r,initial,bits);
   var copy=new Depot();
   copy.OnDeserialize(r,initial);
   Check(copy.OnShelf==(carry==0?4:3)&&copy.kind==source.kind&&copy.manual==source.manual);
   Check(r.Position==w.ToArray().Length);
   runs++;
  }
  try{ReadGear(0,new NetworkReader(new byte[]{0}),true,0);Check(false);}
  catch(InvalidDataException){}
  foreach(bool picked in new[]{true,false}){
   var d=new Depot{count=3,picked=picked};
   d.ReleaseCourier();
   Check(!d.picked && d.courier==null && d.shows==1 && d.locks>0 && d.count==3);
   Check(d.syncVarDirtyBits==(picked?1u:0u));
  }
  Console.WriteLine("PASS "+runs+" gear/stock boundaries, HUD pickup counts and invalid marker rejection");
 }
 static void Transfer(State a,State b,uint bits,bool initial) {
  a.syncVarDirtyBits=bits;
  var w=new NetworkWriter();
  Check(a.OnSerialize(w,initial)==(initial||bits!=0));
  Check(a.syncVarDirtyBits==bits);
  w.Write((byte)167);
  var r=new NetworkReader(w.ToArray());
  b.OnDeserialize(r,initial);
  Check(r.ReadByte()==167 && r.Position==w.ToArray().Length);
 }
 static void Sequence(State a) {
  var b=new State();
  // Spawn before the first LateUpdate, then change only a mode while the
  // target has not spawned on this client. Its network ID must survive.
  a.sampled=false;
  a.aim.Flags=7;
  Transfer(a,b,DrawChanged,true);
  Check(b.received && b.aim.Flags==7 && b.rack.State==a.rack.State &&
    b.yaw.Equals(a.rotation) && b.elevation.Equals(a.localRotation) && b.seen==0);
  a.sampled=true;
  a.flags=15;
  b.aim.TargetId=default(NetworkInstanceId);
  Transfer(a,b,FlagsChanged,false);
  Check(b.aim.Flags==15 && b.aim.TargetId==a.target && b.aim.Point.Equals(a.point));
  a.draw=0;
  Transfer(a,b,DrawChanged,false);
  Check(b.draw==0 && b.aim.Flags==15 && b.carrier==a.carrier);
  a.target=default(NetworkInstanceId);a.point=Vector3.zero;a.flags=1;
  a.cargo=0;a.carrier=default(NetworkInstanceId);
  a.shots[0]=null;
  var other=b.shots[1];
  uint pending=AimChanged|FirstShot|CargoChanged;
  var newcomer=new State();
  Transfer(a,newcomer,pending,true);
  Transfer(a,b,pending,false);
  Check(b.shots[0]==null && b.shots[1]==other && newcomer.shots[0]==null && newcomer.shots[1]!=null);
  Check(b.carrier.Value==0 && b.cargo==0 && b.aim.Flags==1 && b.aim.Point.Equals(Vector3.zero) && b.aim.TargetId.Value==0);
  Check(newcomer.aim.Flags==b.aim.Flags && newcomer.draw==b.draw && newcomer.rack.State==b.rack.State);
  Console.WriteLine("PASS pre-sample spawn, unresolved target, partial updates, observer join and independent shot removal");
 }
 static void PublishSequence() {
  var a=new State();a.parent=a.cord=a.transform=a.fire=a;
  var b=new State();
  a.rotation=a.localRotation=Quaternion.identity;
  a.Publish(a,a,0);
  Transfer(a,b,a.syncVarDirtyBits,false);
  Check(b.received && b.yaw.Equals(Quaternion.identity));
  a.syncVarDirtyBits=0;
  a.Carry(null,BoltKind.Empty,0);
  a.now=.06f;a.Publish(a,a,0);
  Check(a.syncVarDirtyBits==0);
  var worker=new State{netId=new NetworkInstanceId(42100)};
  a.Carry(worker,BoltKind.Iron,1);
  a.aim.Flags=15;a.aim.TargetId=new NetworkInstanceId(727);
  a.now=.12f;a.Publish(a,a,0);
  a.rack.State=0x9a69;
  a.now=.13f;a.Publish(a,a,1);
  Check(a.syncVarDirtyBits==(FlagsChanged|TargetChanged|CargoChanged));
  a.now=.18f;a.Publish(a,a,1);
  Check(a.syncVarDirtyBits==(FlagsChanged|TargetChanged|CargoChanged|RackChanged|DrawChanged));
  var late=new State();
  a.aim.Flags=1; // unsampled transient change during an observer spawn
  Transfer(a,late,a.syncVarDirtyBits,true);
  a.aim.Flags=15;
  Transfer(a,b,a.syncVarDirtyBits,false);
  Check(late.aim.Flags==15 && b.aim.Flags==15 && b.aim.TargetId.Value==727 &&
        b.carrier==worker.netId && b.cargo==6 && b.draw==255 && b.rack.State==late.rack.State);
  a.syncVarDirtyBits=0;
  a.Carry(worker,BoltKind.Iron,1);
  Check(a.syncVarDirtyBits==0);
  a.Carry(null,BoltKind.Empty,0);
  Check(a.syncVarDirtyBits==CargoChanged);
  Transfer(a,b,a.syncVarDirtyBits,false);
  Check(b.carrier.Value==0 && b.cargo==0 && b.draw==255);
  a.syncVarDirtyBits=0;
  // Tiny yaw differences must accumulate across unrelated draw changes.
  for(int i=1;i<=30;i++){
   float angle=i*.0001f;
   a.rotation=new Quaternion(0,(float)Math.Sin(angle),0,(float)Math.Cos(angle));
   a.now+=.06f;a.Publish(a,a,i/32f);
   Check((a.syncVarDirtyBits&DrawChanged)!=0);
   Transfer(a,b,a.syncVarDirtyBits,false);
   Check(b.yaw==a.rotation);
   a.syncVarDirtyBits=0;
  }
  Check(!b.yaw.Equals(Quaternion.identity));
  a.OnDisable();
  a.Publish(a,a,0);
  Check(a.syncVarDirtyBits==Initial);
  b.cargo=6;b.carrier=worker.netId;b.shots[0]=new Shot();b.shots[1]=new Shot();
  Transfer(a,b,a.syncVarDirtyBits,false);
  Check(b.cargo==0 && b.carrier.Value==0 && b.shots[0]==null && b.shots[1]==null);
  Console.WriteLine("PASS publish cadence, coalesced deltas, repeated cargo, cancelled trips and gradual rotation");
 }
 static void BenchTransfers(){
  foreach(bool initial in new[]{true,false}){
   var station=new Depot{count=1,kind=BoltKind.Wood,syncVarDirtyBits=1,
     benchHands=new System.Collections.Generic.List<NetworkInstanceId>()};
   var copy=new Depot();
   for(int i=1;i<=100;i++)station.benchHands.Add(new NetworkInstanceId((uint)i));
   for(int remaining=100;remaining>=0;remaining--){
    var w=new NetworkWriter();
    Check(station.OnSerialize(w,initial));
    w.Write((byte)77);
    var r=new NetworkReader(w.ToArray());
    copy.OnDeserialize(r,initial);
    Check(r.ReadByte()==77 && r.Position==r.Length && !copy.manual && !copy.picked && copy.OnShelf==1);
    Check(copy.benchHands!=null && copy.benchHands.Count==remaining);
    if(remaining>0){
     Check(copy.benchHands[0].Value==101-remaining && copy.benchHands[remaining-1].Value==100);
     station.benchHands.RemoveAt(0);
    }
   }
  }
  Console.WriteLine("PASS workbench snapshots, 100 concurrent carriers, individual releases and following payload");
 }
 static void Main(){
  BenchTransfers();
  GearAndStock();
  var a=new State();a.parent=a.cord=a.transform=a.fire=a;
  a.rotation=new Quaternion(1,0,0,0);a.localRotation=new Quaternion(0,0,1,0);
  a.draw=235;a.cargo=6;a.carrier=new NetworkInstanceId(40000);
  a.aim.Point=new Vector3(3.5f,-20,42);a.aim.TargetId=new NetworkInstanceId(500);
  for(int n=0;n<16;n++)a.impacts[(n+1)%16]=new ImpactEvent{number=(uint)n+1,unit=new NetworkInstanceId(805),time=11.8f,kind=BoltKind.Iron,type=(BoltHit)(n%3),point=new Vector3(n+1,0,0),rotation=new Quaternion(0,0,0,.75f)};
  for(int j=0;j<2;j++)a.shots[j]=new Shot{serial=(byte)(j+1),projectile=true,kind=(BoltKind)(j+1),time=11.5f,velocity=new Vector3(10,30,70),exit=a.aim.Point,rotation=a.rotation};
  a.impactSerial=16;
  a.sampled=true;a.inventory=a.rack.State=0x9a69;
  a.target=a.aim.TargetId;a.point=a.aim.Point;a.yaw=a.rotation;a.elevation=a.localRotation;
  int trials=0;
  uint all=Initial|ImpactsChanged;
  Check(all==2047);
  for(int init=0;init<2;init++)for(uint bits=0;bits<=all;bits++){
   var b=new State();bool initial=init==1;
   byte mode=(byte)((bits>>2)&15);
   var d=new Depot{count=6,kind=BoltKind.Wood,filter=BoltKind.Iron,hauler=a.carrier,syncVarDirtyBits=bits,manual=mode%3==2,picked=mode%3!=0};
   a.syncVarDirtyBits=bits;a.aim.Flags=a.flags=mode;
   uint sent=initial?Initial:bits;
   for(int repeat=0;repeat<2;repeat++){
    var w=new NetworkWriter();Check(a.OnSerialize(w,initial)==(initial||bits!=0));d.OnSerialize(w,initial);
    var r=new NetworkReader(w.ToArray());b.OnDeserialize(r,initial);var dest=new Depot();dest.OnDeserialize(r,initial);
    Check(r.Position==w.ToArray().Length && a.syncVarDirtyBits==bits);
    if(initial||bits!=0) Check(dest.count==6 && dest.kind==d.kind && dest.filter==d.filter && dest.picked==d.picked && dest.manual==d.manual && dest.hauler==d.hauler);
    Check(b.draw==((sent&DrawChanged)!=0?235:0) && b.rack.State==((sent&RackChanged)!=0?0x9a69:0));
    Check(b.cargo==((sent&CargoChanged)!=0?6:0) && b.carrier.Value==((sent&CargoChanged)!=0?40000:0));
    Check(b.aim.Flags==((sent&FlagsChanged)!=0?mode:0) && b.aim.TargetId.Value==((sent&TargetChanged)!=0?500:0));
    Check(b.aim.Point.Equals((sent&PointChanged)!=0?a.point:Vector3.zero));
    Check(b.yaw.Equals((sent&YawChanged)!=0?a.yaw:default(Quaternion)));
    Check(b.elevation.Equals((sent&ElevationChanged)!=0?a.elevation:default(Quaternion)));
    Check(b.received==((sent&PoseChanged)==PoseChanged));
    for(int j=0;j<2;j++){
     if((sent&(FirstShot<<j))==0){Check(b.shots[j]==null);continue;}
     Check(b.shots[j].serial==j+1&&b.shots[j].time==11.5f&&b.shots[j].kind==a.shots[j].kind&&b.shots[j].velocity.Equals(a.shots[j].velocity));
    }
    Check(b.seen==((sent&ImpactsChanged)!=0?16:0));trials++;
   }
  }
  Console.WriteLine("PASS "+trials+" initial/delta round trips, aim, ammo, cargo, storage, shots and impact deduplication");
  Sequence(a);
  PublishSequence();
 }
}
"@|Set-Content State.cs
& $csc /nologo /nowarn:0649,0169 /out:State.exe /r:UnityEngine.dll /r:UnityEngine.Networking.dll State.cs
if($LASTEXITCODE){throw 'compile'}
& .\State.exe
if($LASTEXITCODE){throw 'probe'}
} finally { Pop-Location }
