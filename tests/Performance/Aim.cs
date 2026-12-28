using System;
using System.Collections.Generic;
using Vector3=UnityEngine.Vector3;
using Ray=UnityEngine.Ray;
using Mathf=UnityEngine.Mathf;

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
    public float CurrentHP;
    public bool shielded;
    public bool IsInvincible {get{if(!gameObject.activeInHierarchy)throw new Exception("inactive");return shielded;}}
    public GameObject gameObject=new GameObject();
    public Transform transform=new Transform();
    public T GetComponentInChildren<T>() where T:class{return null;}
}
class UnitBars {public static List<Item> Units=new List<Item>();}
class CatapultOperations {public bool Operator=true;}
class Rack {
    public BoltKind Loaded;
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
    static void Reset(){Transform.reads=Faction.reads=Affiliation.checks=Physics.reads=0;}
    static void Main(){
        old.gameObject.team=current.gameObject.team=friends;
        var units=new BricktronDamageReceiver[101];
        for(int i=0;i<units.Length;i++){
            var hp=units[i]=new BricktronDamageReceiver{netId=i+1,CurrentHP=100+i};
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
        units[1].CurrentHP=units[2].CurrentHP=200;
        Time.time=.2f;Check(Tick()==0,"before poll");
        Time.time=.25f;Check(Tick()==2,"first on tie");
        units[2].transform.p=new Vector3(0,0,10);
        old.rack.Loaded=current.rack.Loaded=BoltKind.Wood;
        Check(Tick()==3,"reload and minimum");
        units[2].transform.p=new Vector3(0,0,9.9f);
        units[1].transform.p=new Vector3(0,0,60);
        Check(Tick()==2,"maximum");
        units[1].transform.p=new Vector3(0,0,60.1f);
        Check(Tick()==0,"out of range");
        var random=new Random(1225);
        for(int i=0;i<10000;i++){
            var hp=units[random.Next(units.Length)];
            hp.transform.p=new Vector3(random.Next(-60,61),random.Next(-10,11),random.Next(-60,61));
            hp.CurrentHP=random.Next(0,5)*100;
            hp.shielded=random.Next(5)==0;
            hp.gameObject.activeInHierarchy=random.Next(4)>0;
            hp.gameObject.team=random.Next(3)==0?null:random.Next(2)==0?foes:friends;
            Time.time+=.05f;
            old.rack.Operations.Operator=current.rack.Operations.Operator=random.Next(4)!=0;
            old.rack.Loaded=current.rack.Loaded=(BoltKind)random.Next(2);
            Tick();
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
        Console.WriteLine("PASS 10000 auto ticks, boundaries, manual and hover, 2000 trajectories");
    }
}
