using System;
using System.Collections.Generic;
using Vector3=UnityEngine.Vector3;
using Ray=UnityEngine.Ray;
using Mathf=UnityEngine.Mathf;
using NetworkInstanceId=System.Int32;

enum Mode { Direct, Auto, Point, Track }
enum BoltKind { Empty, Wood }
enum UnityLayer { UnitPhysics, UnitsPicking }
enum QueryTriggerInteraction { Collide }
class Time {public static float time;}
class Item {public static implicit operator bool(Item o){return o!=null;}}
class Faction {
    public static int reads;
    public static Faction GetFaction(GameObject o){reads++;return o.team;}
}
class Affiliation {
    public static int checks;
    public static bool IsEnemy(Faction a,Faction b){checks++;return a!=null && b!=null && a!=b;}
    public static bool IsEnemy(GameObject a,GameObject b){return IsEnemy(Faction.GetFaction(a),Faction.GetFaction(b));}
}
struct Quaternion {
    float angle;
    public static Quaternion LookRotation(Vector3 f){return new Quaternion();}
    public static Quaternion Euler(float a,float b,float c){return new Quaternion();}
    public static Quaternion operator *(Quaternion a,Quaternion b){return a;}
    public static Quaternion AngleAxis(float a,Vector3 axis){return new Quaternion{angle=a*Mathf.Deg2Rad};}
    public Vector3 Rotate(Vector3 v){return new Vector3(v.x*Mathf.Cos(angle)-v.y*Mathf.Sin(angle),v.y*Mathf.Cos(angle)+v.x*Mathf.Sin(angle),v.z);}
}
class Transform {
    public static int reads;
    public Vector3 p;
    public Quaternion rotation,localRotation;
    public Vector3 position {get{reads++;return p;}}
    public Vector3 TransformPoint(Vector3 v){return p+localRotation.Rotate(v);}
}
class GameObject : Item {
    public bool activeInHierarchy=true;
    public Faction team;
    public BricktronDamageReceiver hp;
    public T GetComponentInParent<T>() where T:class{return hp as T;}
}
class DamageReceiver : Item {}
class BricktronDamageReceiver : DamageReceiver {
    public int netId;
    public float CurrentHP,MaxHP;
    public bool shielded,blocked;
    public bool IsInvincible {get{if(!gameObject.activeInHierarchy)throw new Exception("inactive");return shielded;}}
    public GameObject gameObject=new GameObject();
    public Transform transform=new Transform();
    public T GetComponentInChildren<T>() where T:class{return null;}
}
class UnitBars {public static List<Item> Units=new List<Item>();}
class CatapultOperations {public bool Operator=true;}
class Rack {
    public BoltKind Loaded;
    public int Count;
    public CatapultOperations Operations=new CatapultOperations();
    public void UpdateOperator(){}
}
class NetworkServer {public static bool active;}
class Sync {
    public void Publish(Transform frame,Transform bow,float previous){}
    public void Render(Transform frame,Transform bow){}
}
class Catapult {
    Rig rig;
    public Catapult(Rig r){rig=r;}
    public T GetComponent<T>() where T:class{return rig as T;}
    public void ArreterDeViser(){throw new Exception("unexpected catapult");}
}
struct RaycastHit {public GameObject collider;public float distance;public Vector3 point;}
class VoxelRaycastHit {
    public GameObject HitRelevantGameObject;
    public Ray LastRay=new Ray(Vector3.zero,Vector3.forward);
    public RaycastHit RayHit=new RaycastHit{point=Vector3.forward*75};
    public bool HasHit=true;
}
class StoryProbe : Item {
    public float farClipPlane=500;
    public static StoryProbe MainCamera(){return null;}
    public Ray ScreenPointToRay(Vector3 p){return new Ray();}
}
class SignificantParent<T> {public static Item Of(RaycastHit hit){return hit.collider.hp;}}
class SkinnedMeshRenderer : Item {public Bounds bounds;public bool enabled;}
struct Bounds {
    public Vector3 size;
    Vector3 center;
    public Bounds(Vector3 p,Vector3 s){center=p;size=s;}
    public void Expand(float s){}
    public bool IntersectRay(Ray r,out float d){d=center.z;return Mathf.Abs(center.x)<.75f;}
}
class Physics {
    public static int reads,arrays;
    public static RaycastHit[] hits;
    public static Vector3 gravity {get{reads++;return new Vector3(0,-9.81f,0);}}
    public static RaycastHit[] RaycastAll(Ray r,float n,int mask,QueryTriggerInteraction q){arrays++;return hits;}
    public static int RaycastNonAlloc(Ray r,RaycastHit[] buf,float n,int mask,QueryTriggerInteraction q){
        int k=Math.Min(buf.Length,hits.Length);Array.Copy(hits,buf,k);return k;
    }
}
class Line : Item {
    public int calls;
    public bool enabled;
    public Vector3[] points=new Vector3[33];
    public void SetPosition(int i,Vector3 p){calls++;points[i]=p;}
    public void SetPositions(Vector3[] p){calls++;Array.Copy(p,points,p.Length);}
}
struct Snapshot {
    public bool ok,has,ready,run;
    public int id;
    public float next;
    public Vector3 position;
    public Mode mode;
}
abstract class Rig : Item {
    // Physics and actual discharge are covered separately in Ballista/AutoFire.
    protected Rig fire {get{return this;}}
    public int probes;
    public bool CanHit(BricktronDamageReceiver hp,Vector3 center){
        probes++;
        if(!center.Equals(hp.transform.p+Vector3.up))throw new Exception("stale aim point");
        return !hp.blocked;
    }
    public bool hovering,overEnemy,selected;
    public float released,previous;
    public Vector3 cursor;
    public Sync sync=new Sync();
    public Rig aim {get{return this;}}
    public Vector3 Point {get{return point;}}
    public bool FixedPoint {get{return mode==Mode.Point;}}
    protected bool Selected(){return selected;}
    protected void ShowPath(Vector3 p){Plot(p);}
    protected void AimAndFire(){if(!hovering && FixedPoint && HasTarget && Selected())Plot(point);}
    public abstract void Render();
    public abstract void Clear(bool disable);
    public Transform transform=new Transform(),frame=new Transform(),bow=new Transform();
    public GameObject gameObject=new GameObject();
    public BricktronDamageReceiver target;
    public int targetId;
    public Mode mode=Mode.Auto;
    public bool running=true,wasReady,HasTarget,pathVisible;
    public float nextScan;
    public Rack rack=new Rack();
    public Vector3 point;
    public Line path=new Line();
    public Vector3[] pathPoints=new Vector3[33];
    public const float Speed=78f;
    public static Vector3 Stroke=new Vector3(1.114f,.174f,0),Tip=new Vector3(2.0553f,.816f,0);
    public static float Incline=Mathf.Atan2(Stroke.y,Stroke.x)*Mathf.Rad2Deg;
    public T GetComponent<T>() where T:class{return rack.Operations as T;}
    public void ResetAim(){mode=Mode.Direct;target=null;targetId=0;HasTarget=wasReady=false;nextScan=0;}
    public abstract Snapshot Tick();
    public abstract bool Plot(Vector3 p);
    public abstract bool Hover(VoxelRaycastHit hit);
    public abstract int Click(VoxelRaycastHit hit);
}
class Test {
    static Rig old=new Before(),current=new After();
    static Faction friends=new Faction(),foes=new Faction();
    static void Check(bool good,string msg){if(!good)throw new Exception(msg);}
    static int Tick(){
        var a=old.Tick();var b=current.Tick();
        Check(a.Equals(b),"resolve "+Time.time);return a.id;
    }
    // Both selectors agree on open ground with full-health enemies. Check
    // wounded enemies and sustained tracking separately.
    static int FirstPick(){
        old.ResetAim();current.ResetAim();
        old.mode=current.mode=Mode.Auto;
        return Tick();
    }
    static void Expect(After rig,BricktronDamageReceiver enemy,string action){
        var s=rig.Tick();
        Check(s.ok && s.has && s.run && s.mode==Mode.Auto && s.id==enemy.netId &&
            s.position.Equals(enemy.transform.p+Vector3.up),action+": expected "+enemy.netId+", got "+s.id);
    }
    static void Rank(){
        var rig=new After();
        rig.gameObject.team=friends;
        rig.rack.Loaded=BoltKind.Wood;
        var small=new BricktronDamageReceiver{netId=1,MaxHP=300,CurrentHP=300};
        var heavy=new BricktronDamageReceiver{netId=2,MaxHP=2400,CurrentHP=50};
        var other=new BricktronDamageReceiver{netId=3,MaxHP=2400,CurrentHP=2400};
        foreach(var hp in new[]{small,heavy,other}){
            hp.transform.p=new Vector3(10*hp.netId,0,0);
            hp.gameObject.team=foes;
        }
        UnitBars.Units.Add(small);UnitBars.Units.Add(heavy);
        Expect(rig,heavy,"wounded heavy before healthy small enemy");
        heavy.blocked=true;
        Time.time+=.25f;
        Expect(rig,small,"ignore unreachable heavy");
        heavy.blocked=false;
        Time.time+=.25f;
        Expect(rig,small,"keep current target when heavy reappears");
        UnitBars.Units.Insert(0,other);
        small.CurrentHP=0;
        Expect(rig,heavy,"nearest on equal max HP despite lower current HP");
        heavy.CurrentHP=0;
        small.CurrentHP=small.MaxHP;
        other.blocked=true;
        Time.time+=.25f;
        Expect(rig,small,"ignore dead and obstructed high max HP enemies");
        UnitBars.Units.Clear();Time.time=0;
    }
    static void Focus(){
        var rig=new After();
        rig.gameObject.team=friends;
        rig.rack.Loaded=BoltKind.Wood;
        var first=new BricktronDamageReceiver{netId=1,MaxHP=2400,CurrentHP=2400};
        var second=new BricktronDamageReceiver{netId=2,MaxHP=2100,CurrentHP=2100};
        var third=new BricktronDamageReceiver{netId=3,MaxHP=3000,CurrentHP=3000};
        foreach(var hp in new[]{first,second,third}){
            hp.transform.p=new Vector3(30-hp.netId,0,0);
            hp.gameObject.team=foes;
        }
        UnitBars.Units.Add(second);UnitBars.Units.Add(first);
        rig.rack.Operations.Operator=false;
        Check(!rig.Tick().has,"no acquisition without an operator");
        rig.rack.Operations.Operator=true;
        rig.rack.Loaded=BoltKind.Empty;
        Check(!rig.Tick().has,"wait for bolt before acquisition");
        rig.rack.Loaded=BoltKind.Wood;
        Expect(rig,first,"highest HP");
        first.CurrentHP-=480;
        first.transform.p=new Vector3(35,1,7);
        Time.time+=.125f;
        Expect(rig,first,"follow moving wounded target");
        Check(rig.probes==1,"repeated trajectory check before poll");
        Time.time+=.125f;
        Expect(rig,first,"lower HP at poll");
        Check(rig.probes==2,"recheck current trajectory at poll");
        UnitBars.Units.Add(third);
        Time.time+=.25f;
        Expect(rig,first,"stronger enemy arrived");
        int probes=rig.probes;
        rig.rack.Loaded=BoltKind.Empty;
        rig.AfterShot();
        for(int i=0;i<12;i++){
            Time.time+=.25f;
            Expect(rig,first,"reloading");
        }
        Check(rig.probes==probes,"trajectory checked with empty chamber");
        rig.rack.Loaded=BoltKind.Wood;
        Expect(rig,first,"reload complete");
        first.CurrentHP=0;
        Expect(rig,third,"death");
        third.transform.p=new Vector3(61,0,0);
        Expect(rig,second,"too far");
        first.CurrentHP=2400;
        second.transform.p=new Vector3(9,0,0);
        Expect(rig,first,"too close");
        second.transform.p=new Vector3(18,0,0);
        first.gameObject.team=friends;
        Expect(rig,second,"changed faction");
        first.gameObject.team=foes;
        second.blocked=true;
        Time.time+=.25f;
        Expect(rig,first,"lost clear shot");
        rig.rack.Loaded=BoltKind.Empty;
        rig.AfterShot();
        Time.time+=.25f;
        Expect(rig,first,"second reload");
        second.blocked=false;first.blocked=true;
        rig.rack.Loaded=BoltKind.Wood;
        Expect(rig,second,"obstruction on reload");
        first.blocked=false;second.netId=4;
        Expect(rig,first,"pooled unit reused");
        first.shielded=true;
        Expect(rig,second,"invincible");
        second.blocked=true;
        Time.time+=.25f;
        Check(!rig.Tick().ok && !rig.HasTarget && !rig.target && rig.running,"no clear shot");
        second.blocked=false;
        Time.time+=.25f;
        Expect(rig,second,"line of fire reopened");
        first.shielded=false;
        rig.rack.Loaded=BoltKind.Empty;
        rig.AfterShot();
        second.gameObject.activeInHierarchy=false;
        Check(!rig.Tick().has && !rig.target && rig.targetId==0,"target lost during reload");
        rig.rack.Loaded=BoltKind.Wood;
        Expect(rig,first,"acquire on reload after despawn");
        UnitBars.Units.Clear();Time.time=0;
    }
    static void Reset(){Transform.reads=Faction.reads=Affiliation.checks=Physics.reads=0;}
    static int Main(){
        try{Run();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    static void Run(){
        Rank();
        Focus();
        old.gameObject.team=current.gameObject.team=friends;
        old.rack.Loaded=current.rack.Loaded=BoltKind.Wood;
        var units=new BricktronDamageReceiver[101];
        for(int i=0;i<units.Length;i++){
            var hp=units[i]=new BricktronDamageReceiver{netId=i+1,MaxHP=100+i,CurrentHP=100+i};
            hp.transform.p=new Vector3(20,0,0);
            hp.gameObject.hp=hp;hp.gameObject.team=i==0?null:foes;
            UnitBars.Units.Add(hp);
        }
        foreach(var rig in new[]{old,current}){
            Reset();Check(rig.Tick().id==101,"highest HP");
            Console.WriteLine(rig.GetType()+" positions "+Transform.reads+", faction reads "+Faction.reads+", relations "+Affiliation.checks);
        }
        for(int i=1;i<units.Length;i++)units[i].gameObject.team=friends;
        Check(Tick()==0,"null faction");
        units[1].gameObject.team=units[2].gameObject.team=foes;
        units[1].MaxHP=units[1].CurrentHP=units[2].MaxHP=units[2].CurrentHP=200;
        Time.time=.2f;Check(Tick()==0,"before poll");
        Time.time=.25f;Check(Tick()==2,"first on tie");
        units[2].transform.p=new Vector3(0,0,10);
        Check(FirstPick()==3,"nearest on tie and minimum");
        units[2].transform.p=new Vector3(0,0,9.9f);
        units[1].transform.p=new Vector3(0,0,60);
        Check(Tick()==2,"maximum");
        units[1].transform.p=new Vector3(0,0,60.1f);
        Check(Tick()==0,"out of range");
        var random=new Random(1225);
        for(int i=0;i<10000;i++){
            var hp=units[random.Next(units.Length)];
            hp.transform.p=new Vector3(random.Next(-60,61),random.Next(-10,11),random.Next(-60,61));
            hp.MaxHP=hp.CurrentHP=random.Next(0,5)*100;
            hp.shielded=random.Next(5)==0;
            hp.gameObject.activeInHierarchy=random.Next(4)>0;
            hp.gameObject.team=random.Next(3)==0?null:random.Next(2)==0?foes:friends;
            Time.time+=.05f;
            FirstPick();
        }
        old.mode=current.mode=Mode.Track;
        old.target=current.target=units[1];old.targetId=current.targetId=2;
        units[1].gameObject.activeInHierarchy=false;
        Check(Tick()==0 && !current.running,"track lost");
        old.mode=current.mode=Mode.Point;
        old.point=current.point=new Vector3(10,8,0);
        Tick();Check(current.HasTarget,"point");
        UnitBars.Units.Clear();
        for(int i=0;i<20;i++){
            var hp=units[i];hp.gameObject.activeInHierarchy=true;hp.CurrentHP=5;hp.shielded=false;
            hp.gameObject.team=i<16?friends:foes;
        }
        var cursor=new VoxelRaycastHit();
        foreach(int n in new[]{0,1,16,17,20,3,0}){
            Physics.hits=new RaycastHit[n];
            for(int i=0;i<n;i++)Physics.hits[i]=new RaycastHit{collider=units[i].gameObject,distance=11};
            Check(old.Hover(cursor)==current.Hover(cursor) && old.Click(cursor)==current.Click(cursor),"ray "+n);
        }
        units[19].transform.p=new Vector3(0,0,12);UnitBars.Units.Add(units[19]);
        Check(current.Hover(cursor) && current.Click(cursor)==20,"mesh fallback");
        for(int i=0;i<2000;i++){
            var p=new Vector3(random.Next(-65,66),random.Next(-30,31),random.Next(-65,66));
            bool a=old.Plot(p),b=current.Plot(p);Check(a==b,"range");
            if(a)for(int j=0;j<33;j++)Check(old.path.points[j].Equals(current.path.points[j]),"path "+i);
        }
        for(int i=0;i<128;i++){
            NetworkServer.active=(i&1)!=0;
            foreach(var rig in new[]{old,current}){
                rig.hovering=(i&2)!=0;rig.overEnemy=(i&4)!=0;
                rig.selected=(i&8)!=0;rig.HasTarget=(i&16)!=0;
                rig.mode=(i&32)!=0?Mode.Point:Mode.Track;
                rig.cursor=Vector3.forward*((i&64)!=0?7:35);
                rig.Render();
            }
            Check(old.path.enabled==current.path.enabled,"preview visibility "+i);
        }
        foreach(bool disable in new[]{false,true}){
            current.hovering=true;current.overEnemy=false;
            current.cursor=Vector3.forward*18;current.Render();
            Check(current.path.enabled,"preview");
            current.Clear(disable);
            Check(!current.pathVisible && !current.path.enabled && !current.hovering,"preview reset");
        }
        foreach(var rig in new[]{old,current}){
            Reset();rig.path.calls=0;rig.Plot(new Vector3(25,2,3));
            Console.WriteLine(rig.GetType()+" path writes "+rig.path.calls+", gravity reads "+Physics.reads);
        }
        Console.WriteLine("PASS 10000 first picks, max HP ranking, auto focus and loss, reload, boundaries, manual and hover, 2000 trajectories");
    }
}
