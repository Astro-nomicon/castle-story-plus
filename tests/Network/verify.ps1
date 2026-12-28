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
$s=Get-Content "$repo\src\BallistaNetwork.cs" -Raw
function Section([string]$text,[string]$from,[string]$to){$a=$text.IndexOf($from);$b=$text.IndexOf($to,$a);if($a -lt 0 -or $b -lt $a){throw $from};return $text.Substring($a,$b-$a)}
$wire=(Section $s '    const uint StateChanged' '    internal void Strike')+(Section $s '    void WriteImpacts' '    internal void Carry')+(Section $s '    sealed class Shot' '    internal void Fired')+(Section $s '    public override bool OnSerialize' '            if (!shot.visual)')+"}}"
$wire=$wire.Replace('override ','').Replace('Time.time','12f').Replace('ClientScene.FindLocalObject(hit.unit)','(object)null').Replace('BallistaBolt projectile','bool projectile').Replace('GameObject visual','bool visual')
$load=Section (Get-Content "$repo\src\BoltSupply.cs" -Raw) '    public override bool OnSerialize' '    void Changed'
$load=$load.Replace('override ','')
$supply=Get-Content "$repo\src\BoltSupply.cs" -Raw
$shelf=(Section $supply '    int OnShelf' '    public bool depot').Trim()
$kit=Get-Content "$repo\src\MaceKit\Runtime.cs" -Raw
$gear=(Section $kit ' const uint GearDirty' ' [ThreadStatic]')+(Section $kit ' public static bool WriteGear' '  if(UnityEngine.Networking.NetworkServer.active && tool.isServer)')
$gear=$gear.Replace('Tool tool','int tool').Replace('SaveKind(tool)','tool')
$state=Section (Get-Content "$repo\src\BallistaRack.cs" -Raw) '    readonly BoltKind[] reserve' '    public void CyclePreference'
@"
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
enum BoltKind {Empty,Wood,Iron}
enum BoltHit {Pierce,Unit,Surface}
class Depot {
 public $shelf
 public uint syncVarDirtyBits;public int count;public BoltKind kind,filter;public bool manual,picked;public NetworkInstanceId hauler;
 void Show(){}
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
 public Quaternion rotation,localRotation,yaw,elevation;
 byte draw,cargo;NetworkInstanceId carrier;bool received;
 uint syncVarDirtyBits;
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
  Console.WriteLine("PASS "+runs+" gear/stock boundaries, HUD pickup counts and invalid marker rejection");
 }
 static void Main(){
  GearAndStock();
  var a=new State();a.parent=a.cord=a.transform=a.fire=a;
  a.rotation=new Quaternion(1,0,0,0);a.localRotation=new Quaternion(0,0,1,0);
  a.draw=235;a.cargo=6;a.carrier=new NetworkInstanceId(40000);
  a.aim.Point=new Vector3(3.5f,-20,42);a.aim.TargetId=new NetworkInstanceId(500);
  for(int n=0;n<16;n++)a.impacts[(n+1)%16]=new ImpactEvent{number=(uint)n+1,unit=new NetworkInstanceId(805),time=11.8f,kind=BoltKind.Iron,type=(BoltHit)(n%3),point=new Vector3(n+1,0,0),rotation=new Quaternion(0,0,0,.75f)};
  for(int j=0;j<2;j++)a.shots[j]=new Shot{serial=(byte)(j+1),projectile=true,kind=(BoltKind)(j+1),time=11.5f,velocity=new Vector3(10,30,70),exit=a.aim.Point,rotation=a.rotation};
  a.impactSerial=16;
  int trials=0;
  for(int init=0;init<2;init++)for(uint bits=0;bits<8;bits++)for(byte flags=0;flags<16;flags++){
   var b=new State();bool initial=init==1;
   var d=new Depot{count=6,kind=BoltKind.Wood,filter=BoltKind.Iron,hauler=a.carrier,syncVarDirtyBits=bits,manual=flags%3==2,picked=flags%3!=0};
   a.syncVarDirtyBits=bits;a.aim.Flags=flags;
   a.rack.State=0x9a69;
   for(int repeat=0;repeat<2;repeat++){
    var w=new NetworkWriter();Check(a.OnSerialize(w,initial)==(initial||bits!=0));d.OnSerialize(w,initial);
    var r=new NetworkReader(w.ToArray());b.OnDeserialize(r,initial);var dest=new Depot();dest.OnDeserialize(r,initial);
    Check(r.Position==w.ToArray().Length);
    if(initial||bits!=0) Check(dest.count==6 && dest.kind==d.kind && dest.filter==d.filter && dest.picked==d.picked && dest.manual==d.manual && dest.hauler==d.hauler);
    if(initial||(bits&1)!=0)Check(b.received&&b.draw==235&&b.cargo==6&&b.carrier==a.carrier&&b.rack.State==0x9a69&&b.aim.Flags==flags && b.aim.Point.Equals(a.aim.Point)&&b.aim.TargetId==a.aim.TargetId&&b.yaw.Equals(a.rotation)&&b.elevation.Equals(a.localRotation));
    if(initial||(bits&2)!=0)for(int j=0;j<2;j++)Check(b.shots[j].serial==j+1&&b.shots[j].time==11.5f&&b.shots[j].kind==a.shots[j].kind&&b.shots[j].velocity.Equals(a.shots[j].velocity));
    Check(b.seen==(!initial&&(bits&4)!=0?16:0));trials++;
   }
  }
  Console.WriteLine("PASS "+trials+" initial/delta round trips, aim, ammo, cargo, storage, shots and impact deduplication");
 }
}
"@|Set-Content State.cs
& $csc /nologo /nowarn:0649,0169 /out:State.exe /r:UnityEngine.dll /r:UnityEngine.Networking.dll State.cs
if($LASTEXITCODE){throw 'compile'}
& .\State.exe
if($LASTEXITCODE){throw 'probe'}
} finally { Pop-Location }
