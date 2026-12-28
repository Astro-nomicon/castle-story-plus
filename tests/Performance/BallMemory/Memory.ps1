# PowerShell 7. Run the actual label and hit-query code against scene stand-ins.
# Byte counts are for the host .NET runtime, not the Unity player.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
function Get-BallMemorySection([string]$source,[string]$start,[string]$stop){
    $a=$source.IndexOf($start)
    if($a -lt 0){throw $start}
    $b=$source.IndexOf($stop,$a)
    if($b -lt 0){throw $stop}
    $source.Substring($a,$b-$a)
}
$ui=Get-Content "$repo\src\BallistaUI.cs" -Raw
$labels=(Get-BallMemorySection $ui '    static bool Russian' '    public static void RegisterRadius')+
        (Get-BallMemorySection $ui '    static string Text(' '    static Button ActionButton')
$fire=Get-Content "$repo\src\BallistaFire.cs" -Raw
$query=Get-BallMemorySection $fire '    static readonly RaycastHit[] probe' '    bool Advance('
$supply=Get-Content "$repo\src\BoltSupply.cs" -Raw
$bottom=Get-BallMemorySection $supply '    static readonly List<Vector3> boltVertices' '    internal static void OnBench('
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
public static class BallMemory {
    enum SystemLanguage {English,Russian}
    static class Application {public static SystemLanguage systemLanguage;}
    enum BoltKind {Empty,Wood,Iron}
    class BallistaAim {
        public byte Flags;
        public bool Auto {get{return (Flags&3)==1;}}
        public bool Tracking {get{return (Flags&3)==3;}}
        public bool FixedPoint {get{return (Flags&3)==2;}}
        public bool Running {get{return (Flags&8)!=0;}}
    }
    class BallistaRack {
        public BoltKind Loaded;
        public int Count;
        public bool present;
        public TagCache label;
        public bool AtControls(bool worker){return present && worker;}
    }
    class CatapultOperations {
        public BallistaAim aim=new BallistaAim();
        public BallistaRack rack=new BallistaRack();
        public bool Operator;
        public T GetComponent<T>() where T:class {
            return (rack as T) ?? (aim as T);
        }
    }
    $($labels.Replace('public static string NameTag','static string NameTag').Replace('internal struct TagCache','struct TagCache'))
    static string Original(CatapultOperations gun){
        var rack=gun.GetComponent<BallistaRack>();
        string crew=rack.AtControls(gun.Operator)?"1/1":gun.Operator?Text("идёт","coming"):"0/1";
        string chamber=rack.Loaded==BoltKind.Empty?Text("пусто","empty"):Ammo(rack.Loaded);
        return " "+Name+" · "+Mode(gun.GetComponent<BallistaAim>())+" · "+crew+
            Text(" · Заряд "," · Loaded ")+chamber+" · "+rack.Count+"/6";
    }
    struct Vector3 {
        public float y;
        public Vector3(float y){this.y=y;}
        public static Vector3 operator -(Vector3 a,Vector3 b){return new Vector3(a.y-b.y);}
    }
    struct Quaternion {
        public static Vector3 operator *(Quaternion q,Vector3 v){return new Vector3(-v.y);}
    }
    static class Mathf {public static float Min(float a,float b){return Math.Min(a,b);}}
    class Mesh {
        public int size;
        public void GetVertices(List<Vector3> vs){
            vs.Clear();
            for(int i=0;i<size;i++)vs.Add(new Vector3(i));
        }
    }
    $bottom
    struct RaycastHit {public float distance;public object collider;}
    enum QueryTriggerInteraction {Collide}
    static class Physics {
        public static int total,arrays;
        static readonly object obstacle=new object();
        static RaycastHit Hit(int i){return new RaycastHit{distance=i,collider=obstacle};}
        public static int RaycastNonAlloc(Vector3 o,Vector3 d,RaycastHit[] dest,float l,int m,QueryTriggerInteraction q){
            int n=Math.Min(dest.Length,total);
            for(int i=0;i<n;i++)dest[i]=Hit(total-i);
            return n;
        }
        public static RaycastHit[] RaycastAll(Vector3 o,Vector3 d,float l,int m,QueryTriggerInteraction q){
            ++arrays;
            var result=new RaycastHit[total];
            for(int i=0;i<total;i++)result[i]=Hit(total-i);
            return result;
        }
    }
    $query
    static void CheckSweep(int n){
        Physics.total=n;
        RaycastHit single;
        RaycastHit[] many;
        int count=Sweep(new Vector3(1),new Vector3(2),3,4,out single,out many);
        if(count!=n || probe[0].collider!=null || probe[1].collider!=null)throw new Exception("Retained or missed hit");
        for(int i=0;i<count;i++){
            RaycastHit h=many==null?single:many[i];
            if(h.distance!=i+1 || h.collider==null)throw new Exception("Wrong hit order");
        }
    }
    static void CheckLabel(CatapultOperations gun){
        string value=NameTag(gun);
        if(value!=Original(gun)||!ReferenceEquals(value,NameTag(gun)))throw new Exception("Wrong label");
    }
    public static string Run(){
        var gun=new CatapultOperations();
        int labels=0;
        // Vary each key separately as well as across the full combination set.
        for(int i=0;i<2*16*3*3*7;i++){
            int k=i;
            Application.systemLanguage=(SystemLanguage)(k%2); k/=2;
            gun.aim.Flags=(byte)(k%16); k/=16;
            gun.rack.Loaded=(BoltKind)(k%3); k/=3;
            gun.Operator=k%3!=0;gun.rack.present=k%3==2;k/=3;
            gun.rack.Count=k;
            CheckLabel(gun);
            labels++;
        }
        gun.rack.Count=1;CheckLabel(gun);
        gun.rack.Loaded=BoltKind.Empty;CheckLabel(gun);
        gun.rack.present=false;CheckLabel(gun);
        gun.Operator=false;CheckLabel(gun);
        gun.aim.Flags^=8;CheckLabel(gun);
        gun.aim.Flags=0;CheckLabel(gun);
        Application.systemLanguage=SystemLanguage.English;CheckLabel(gun);
        var mesh=new Mesh{size=501};
        for(int n=64;n>=0;n--)CheckSweep(n);
        if(Physics.arrays!=63)throw new Exception("Wrong fallback count");
        var rotation=new Quaternion();
        var center=new Vector3(3);
        if(BoltBottom(mesh,rotation,center)!=-497)throw new Exception("Wrong bottom");
        mesh.size=6;
        long start=GC.GetAllocatedBytesForCurrentThread();
        int length=0;
        for(int i=0;i<10000;i++)length+=Original(gun).Length;
        long before=GC.GetAllocatedBytesForCurrentThread()-start;
        start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++){
            length-=NameTag(gun).Length;
            CheckSweep(i%2);
            if(BoltBottom(mesh,rotation,center)!=-2)throw new Exception("Vertex tail");
        }
        long after=GC.GetAllocatedBytesForCurrentThread()-start;
        if(length!=0 || Physics.arrays!=63 || after>=before || after>1024)throw new Exception("Hot loop allocation regression");
        return "PASS "+labels+" labels, 0..64 hits, mesh reuse. .NET 10000 old labels "+before+
            " B, cached labels + 10000 sweeps + 10000 bottom checks "+after+" B";
    }
}
"@
[BallMemory]::Run()
