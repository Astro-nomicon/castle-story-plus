using System;
using System.Collections.Generic;
using Old=Before.BoltSupply;
using New=After.BoltSupply;
using Brix.Game;
namespace Brix.Game {
    sealed class Faction{public static Faction us=new Faction(),them=new Faction();}
}
class Meter {
    public static int distances,available,visits,components,positions,factions,times,capacities,small;
    public static void Reset(){distances=available=visits=components=positions=factions=times=capacities=small=0;}
    public static string Summary(){return String.Format("Distance {0}, Available {1}, GetComponent {2}, position {3}, faction {4}, time {5}, capacity {6}, sources visits {7}, stocked visits {8}",distances,available,components,positions,factions,times,capacities,visits,small);}
}
class NetworkServer {public static bool active=true;}
class Time{public static float time{get{Meter.times++;return 5;}}}
enum BoltKind {Empty,Wood,Iron}
struct Vector3 {
    public float x,y,z;
    public Vector3(float x,float y=0,float z=0){this.x=x;this.y=y;this.z=z;}
    public static float Distance(Vector3 a,Vector3 b){
        Meter.distances++;
        float x=a.x-b.x,y=a.y-b.y,z=a.z-b.z;
        return (float)Math.Sqrt(x*x+y*y+z*z);
    }
}
class Transform{public Vector3 p;public Vector3 position {get{Meter.positions++;return p;}}}
class Affiliation:WorldObject {public Faction f=Faction.us;public Faction faction{get{Meter.factions++;return f;}}}
class WorldObject {
    public int id;
    public GameObject gameObject;
    public Transform transform=new Transform();
    public bool isActiveAndEnabled=true;
    public static implicit operator bool(WorldObject o){return o!=null;}
    public virtual T GetComponent<T>() where T:class{return gameObject.GetComponent<T>();}
}
class GameObject:WorldObject {
    public Recepteur store;
    public override T GetComponent<T>() {Meter.components++;return store as T;}
}
class CatapultOperations {public Affiliation affiliation=new Affiliation();}
class BallistaRack:WorldObject {
    public static List<BallistaRack> All=new List<BallistaRack>();
    public Labor Carrier;
    public CatapultOperations ops=new CatapultOperations();
    CatapultOperations operations;
    internal void ResetCache(){operations=null;}
    internal CatapultOperations Operations {
        get {
            if(operations==null)operations=GetComponent<CatapultOperations>();
            return operations;
        }
    }
    public BoltKind ReturnKind,Preferred;
    public int FreeSlots;
    public int Count {get{return 6-FreeSlots;}}
    public override T GetComponent<T>(){Meter.components++;return ops as T;}
    public static BallistaRack Gun(BoltKind k,float x,bool full=false,bool swap=true) {
        var g=new BallistaRack{id=All.Count,Preferred=k,FreeSlots=full?0:1};
        if(full && k!=BoltKind.Empty && swap)g.ReturnKind=k==BoltKind.Wood?BoltKind.Iron:BoltKind.Wood;
        g.transform.p=new Vector3(x);
        All.Add(g);
        return g;
    }
}
class PlankBlock{}
class Rope{}
class Recepteur:WorldObject {
    public Affiliation affiliation;
    public object ExclusiveRessource;
    public GameObject item;
    public bool ExcludeAll;
    public bool HasExclusions(){return ExcludeAll||ExclusiveRessource!=null;}
    public bool IsEmpty(){return item==null;}
    public bool FirstObject(out GameObject obj){obj=item;return obj!=null;}
    public object FirstResource(){return item!=null?new PlankBlock():null;}
    public bool IsExcluding(object o){return HasExclusions()||ExcludeAll;}
    public bool HasRoomFor(GameObject o){return true;}
    public Recepteur BaseCapacity{get{return this;}}
    public int Value(PlankBlock o){Meter.capacities++;return 10;}
    public int Value(Type o){if(o!=typeof(PlankBlock))throw new Exception("capacity key");Meter.capacities++;return 10;}
}
class Labor:WorldObject {
    public Affiliation affiliation=new Affiliation();
    public Recepteur recepteur=new Recepteur();
    public GameObject BestRecepteurToStore(GameObject item){return item.store!=null?item:null;}
}
class Node {
    public static Node Empty=new Node(-1);
    public int source,to,gun,back;
    public Node(int s,int d=-1,int g=-1,int b=-1){source=s;to=d;gun=g;back=b;}
    public static string Action(Node n){return n==null?"none":n.back>=0?n.source==n.back?"reuse":"exchange":n.gun>=0?"gun":n.to>=0?"depot":"cleanup";}
    public override string ToString(){return Action(this)+" "+source+","+to+","+gun+","+back;}
}
class Source {
    public Vector3 pos;
    public bool depot,active=true,booked,picked,sorting,collecting,excluded,native,wrong,clearable=true;
    public Faction team=Faction.us;
    public float retry;
    public BoltKind filter,kind;
    public int amount;
    public Source(BoltKind k=BoltKind.Empty,int n=0,float x=0,bool bench=false){
        depot=!bench;kind=k;amount=n;pos=new Vector3(x);
    }
}
class Tests {
    const BoltKind W=BoltKind.Wood,I=BoltKind.Iron,E=BoltKind.Empty;
    static Labor worker=new Labor();
    static Random rand=new Random(1224);
    static Dictionary<string,int> actions=new Dictionary<string,int>();
    static int checks;
    static void Set(params Source[] all){Old.Setup(all,worker);New.Setup(all,worker);}
    static Node Check(int index,string expected=null){
        Node a=Old.Choose(worker,false),b=New.Choose(worker,false);
        Node c=Old.Choose(worker,true),d=New.Choose(worker,true);
        foreach(var team in new[]{Faction.us,Faction.them}){
            int ow,oi,nw,ni;
            Old.StoredBolts(team,out ow,out oi);
            New.StoredBolts(team,out nw,out ni);
            if(ow!=nw || oi!=ni)throw new Exception("stored bolts, case "+index);
        }
        if((a!=null && a!=Node.Empty) || (b!=null && b!=Node.Empty) ||
           (a==null)!=(b==null) || (a==null)!=(c==null) || (b==null)!=(d==null) ||
           !Equals(c+"",d+"") || (expected!=null && expected!=c+""))
            throw new Exception("case "+index+" check "+checks+" old="+c+" new="+d+" probe="+(a!=null)+"/"+(b!=null)+" expected="+expected);
        string key=Node.Action(c);
        int n;actions.TryGetValue(key,out n);actions[key]=n+1;checks++;
        return c;
    }
    static void Samples(){
        Set();Check(-1,"");
        Set(new Source(E,0){wrong=true,native=true});
        Check(-2,"cleanup 0,-1,-1,-1");
        Set(new Source(W,1,1,true),new Source(E,0,2),new Source(E,0,7){filter=W});
        Check(-3,"depot 0,2,-1,-1");
        BallistaRack.Gun(W,15,true);
        Check(-4,"exchange 0,-1,0,1");
        Set(new Source(W,1,2),new Source(W,1,2));
        Check(-5,"reuse 1,-1,0,1");
        BallistaRack.Gun(I,15,true);
        Set(new Source(W,1,1,true),new Source(I,1,1,true),new Source(E,0,2));
        Check(-6,"exchange 1,-1,1,2");
        BallistaRack.Gun(W,12);
        Check(-7,"gun 0,-1,2,-1");
        Old.Book(0,worker);New.Book(0,worker);
        Check(-8,"exchange 1,-1,1,2");
        Set(new Source(W,1,3),new Source(W,1,3));
        Check(-9,"gun 0,-1,2,-1");
        Old.Flip(0);New.Flip(0);
        Check(-10,"gun 1,-1,2,-1");
        Old.Flip(0);New.Flip(0);
        Check(-11,"gun 0,-1,2,-1");
        BallistaRack.All.Clear();
    }
    static bool Chance(int d){return rand.Next(d)==0;}
    static float Pos(int i){return i%8==0?1:i%12==1?rand.Next(50000):rand.Next(-30,30)+rand.Next(4)*.00001f;}
    static void RandomCase(int i){
        BallistaRack.All.Clear();
        worker.transform.p=new Vector3(Pos(i),Pos(i),Pos(i));
        int racks=rand.Next(7),count=rand.Next(1,21);
        for(int j=0;j<racks;j++){
            var gun=BallistaRack.Gun((BoltKind)rand.Next(3),Pos(i),!Chance(3),!Chance(3));
            if(Chance(6))gun.Carrier=worker;
            if(Chance(5))gun.ops.affiliation.f=Faction.them;
            gun.isActiveAndEnabled=!Chance(8);
        }
        var a=new Source[count];
        for(int j=0;j<count;j++){
            bool bench=Chance(5);
            int n=Chance(2)?0:bench?1:Chance(2)?1:rand.Next(2,11);
            a[j]=new Source(n==0?E:(BoltKind)rand.Next(1,3),n,Pos(i),bench){
                filter=bench||Chance(2)?E:(BoltKind)rand.Next(1,3),
                active=!Chance(14),booked=Chance(8),picked=j%2==0,sorting=Chance(12),collecting=Chance(12),
                retry=Chance(10)?6:5,team=Chance(5)?Faction.them:Faction.us,
                native=!bench&&Chance(5),wrong=!bench&&Chance(6),clearable=!Chance(3),
                excluded=Chance(8)
            };
        }
        Set(a);
        var selected=Check(i);
        int affected=selected==null?rand.Next(count):selected.source;
        // A second worker may book this source before the first order starts.
        Old.Book(affected,worker);New.Book(affected,worker);Check(i);
        int n2=rand.Next(count);
        Old.Flip(n2);New.Flip(n2);Check(i);
        Old.Reuse(n2);New.Reuse(n2);Check(i);
    }
    static void Benchmark(string label,Source[] sources,int workers,bool book=false){
        Set(sources);
        foreach(var gun in BallistaRack.All)gun.ResetCache();
        Console.WriteLine(label);
        // Offers test the probe alone when nothing can be done. When available
        // run selection too. The final scenario reserves every successful trip.
        string before=null;
        foreach(var choose in new Func<Labor,bool,Node>[] {Old.Choose,New.Choose}){
            foreach(var gun in BallistaRack.All)gun.Carrier=null;
            Meter.Reset();
            var list=new List<string>();
            for(int j=0;j<workers;j++){
                worker=new Labor();
                worker.transform.p=new Vector3(j,0,0);
                if(choose(worker,false)==null)continue;
                var r=choose(worker,true);
                if(r==null)throw new Exception("inconsistent offer");
                list.Add(j+"="+r);
                if(book){
                    if(before==null)Old.Reserve(r,worker);
                    else New.Reserve(r,worker);
                }
            }
            string choices=String.Join("|",list.ToArray());
            if(before!=null && choices!=before)throw new Exception("reservation sequence changed");
            before=choices;
            Console.WriteLine(" "+choose.Method.DeclaringType.Namespace+" ("+list.Count+" offers) "+Meter.Summary());
        }
    }
    static void Timing(string label,Source[] stock,int offers){
        const int rounds=20;
        var times=new[]{new double[rounds],new double[rounds]};
        var workers=new Labor[100];
        for(int i=0;i<workers.Length;i++){
            workers[i]=new Labor();
            workers[i].transform.p=new Vector3(i);
        }
        var results=new Node[workers.Length];
        string reference=null;
        var watch=new System.Diagnostics.Stopwatch();
        for(int round=-4;round<rounds;round++)for(int pass=0;pass<2;pass++){
            int side=(round&1)^pass;
            Func<Labor,bool,Node> choose=Old.Choose;
            Action<Node,Labor> reserve=Old.Reserve;
            if(side==1){choose=New.Choose;reserve=New.Reserve;}
            // Reset the scene and all reservations outside the measured interval.
            Set(stock);
            foreach(var gun in BallistaRack.All){gun.Carrier=null;gun.ResetCache();}
            Meter.Reset();
            watch.Restart();
            for(int j=0;j<workers.Length;j++){
                var w=workers[j];
                results[j]=null;
                if(choose(w,false)==null)continue;
                var r=choose(w,true);
                if(r==null)throw new Exception("inconsistent offer");
                results[j]=r;
                reserve(r,w);
            }
            watch.Stop();
            if(round>=0)times[side][round]=watch.Elapsed.TotalMilliseconds;
            var actions=new List<string>();
            for(int j=0;j<workers.Length;j++)if(results[j]!=null)actions.Add(j+"="+results[j]);
            string choices=String.Join("|",actions.ToArray());
            if(actions.Count!=offers || (reference!=null && choices!=reference))throw new Exception("reservation sequence changed");
            reference=choices;
        }
        foreach(var series in times)Array.Sort(series);
        double before=(times[0][rounds/2-1]+times[0][rounds/2])/2;
        double after=(times[1][rounds/2-1]+times[1][rounds/2])/2;
        Console.WriteLine("PASS {0}, {1} offers, median per 100 workers {2:F4} -> {3:F4} ms ({4:F1}%)",label,offers,before,after,100*(after/before-1));
    }
    static void Main(string[] args){
        bool timing=args[0]=="timing";
        if(timing)Console.WriteLine(".NET scene stand-ins, counters off. 4 warmup pairs, 20 alternating pairs.");
        else{
            Samples();
            int n=int.Parse(args[0]);
            for(int i=0;i<n;i++)RandomCase(i);
            Console.WriteLine("PASS routes "+checks+" (probe and execution)");
            foreach(var item in actions)Console.WriteLine(item.Key+" "+item.Value);
        }
        BallistaRack.All.Clear();
        var stock=new Source[200];
        for(int i=0;i<stock.Length;i++)stock[i]=new Source(E,0,i);
        if(timing)Timing("200 empty depots",stock,0);
        else Benchmark("200 empty depots, 100 workers",stock,100);
        stock[0]=new Source(W,1,0,true);
        stock[1]=new Source(I,1,1,true);
        if(!timing)Benchmark("2 benches + 198 empty depots, 100 workers",stock,100);
        for(int j=0;j<12;j++)BallistaRack.Gun(j%2==0?I:W,j+30,true);
        if(!timing)Benchmark("same + 12 full racks, 100 workers",stock,100);
        for(int i=0;i<12;i++)BallistaRack.Gun(i%2==0?I:W,i);
        if(!timing)Benchmark("same + 12 open racks, 100 workers",stock,100);
        for(int i=0;i<40;i++)stock[i]=new Source(i%2==0?W:I,1,i,true);
        for(int i=40;i<100;i++)stock[i]=new Source(i%2==0?W:I,5,i);
        for(int i=100;i<120;i++)stock[i]=new Source(E,0,i){filter=i%2==0?W:I};
        if(timing)Timing("40 benches + 160 depots + 24 racks",stock,40);
        else Benchmark("40 benches + 160 depots + 24 racks, 100 workers reserving accepted routes in sequence",stock,100,true);
    }
}
