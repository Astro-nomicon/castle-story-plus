using System;
using System.Collections.Generic;
using System.Reflection;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Legacy;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// Scene stand-ins. Use the actual production zone, growth, save and network
// sources, the game's coordinate packing and UNet readers and writers.
namespace UnityEngine {
    public class MonoBehaviour {
        public GameObject gameObject;
        public Transform transform;
        public T GetComponent<T>() where T:class{return gameObject.GetComponent<T>();}
        public T GetComponentInParent<T>() where T:class{return GetComponent<T>();}
        public static IEnumerable<T> FindObjectsOfType<T>() where T:class{
            foreach(var obj in TreeRegistry.Instance.orders.Values){
                var part=obj.GetComponent<T>();
                if(part!=null)yield return part;
            }
        }
        public static implicit operator bool(MonoBehaviour m){return m!=null;}
    }
    public class GameObject:MonoBehaviour {
        public bool activeInHierarchy;
        public HarvestProject order;
        public HarvestData data;
        public ForestZone zone;
        public new T GetComponent<T>() where T:class{return order as T ?? data as T ?? zone as T;}
    }
    public static class Time {public static float time;}
    public static class Debug {public static void LogWarning(string message){}}
}
namespace UnityEngine.Networking {
    public class NetworkConnection {
        public bool isReady=true,backPressure;
        public readonly Queue<byte[]> frames=new Queue<byte[]>();
        public bool Send(short id,MessageBase packet){
            if(backPressure)return false;
            var writer=new NetworkWriter();
            writer.StartMessage(id);packet.Serialize(writer);writer.FinishMessage();
            var reader=new NetworkReader(writer.ToArray());
            int n=reader.ReadUInt16();
            Session.Check(reader.ReadInt16()==24874 && reader.Length==n+4,"frame");
            var body=reader.ReadBytes(n);
            int header=body[0]==4 ? 6 : 2;
            Session.Check(body[1]<=192 && n==header+5*body[1],"packet size");
            frames.Enqueue(body);
            return true;
        }
    }
    delegate void NetworkMessageDelegate(NetworkMessage msg);
    class NetworkMessage {public NetworkConnection conn;public NetworkReader reader;public int channelId=0;}
    static class NetworkServer {public static bool active;public static void UnSpawn(GameObject obj){throw new NotSupportedException();}}
    static class ClientScene {
        public static NetworkConnection readyConnection;
        public static GameObject FindLocalObject(NetworkInstanceId id){
            GameObject target;
            TreeRegistry.Instance.orders.TryGetValue(id.Value,out target);
            return target;
        }
    }
    class NetworkClient {
        public Dictionary<short,NetworkMessageDelegate> handlers=new Dictionary<short,NetworkMessageDelegate>();
        public void RegisterHandler(short id,NetworkMessageDelegate callback){handlers.Add(id,callback);}
    }
}
namespace Brix.Network {
    class UNetManager {
        public static UNetManager instance=new UNetManager();
        public NetworkClient LocalNetworkClient=new NetworkClient();
    }
}
namespace Brix.Game {
    public class User:MonoBehaviour {
        public static User LocalUser=new User();
        public bool LevelReady=true;
        public Faction faction;
        public NetworkConnection connectionToClient=new NetworkConnection();
    }
    public class Faction:MonoBehaviour {}
    public class Beacon:MonoBehaviour {
        public XYZ position;
        public int radius;
        public bool Editing,Showing;
    }
}
namespace Brix.Game.AI {
    public class HarvestProject:MonoBehaviour {
        public Faction faction;
        public Beacon Balise;
        public bool selection,continuous;
        public bool ReadyToAssignGoals(){return true;}
        public void RequestDelete(){throw new NotSupportedException();}
    }
    public class TreeGoal:MonoBehaviour {public Beacon voxel;}
}
namespace Brix.Lifecycle.Pooling {
    static class ObjectPoolSingleton {public static void Release(GameObject obj){throw new NotSupportedException();}}
}
public class HarvestData:MonoBehaviour {
    public NetworkInstanceId netId;
    HashSet<XYZ> CSP_ForestSown=new HashSet<XYZ>(), CSP_ForestReclaimed=new HashSet<XYZ>();
    public void Load(XYZ p){CSP_ForestSown.Add(p);CSP_ForestReclaimed.Add(p);}
}
static class ForestOrders {
    public static bool Placing {get{return false;}}
    public static bool Continuous(HarvestProject order){return order.continuous;}
    public static bool IsForest(HarvestProject order){return order;}
    public static void OnChanged(HarvestProject order){
        var target=order.gameObject;
        if(!target.zone)target.zone=new ForestZone{gameObject=target};
        target.zone.Bind(order);
    }
}
static class VoxelEngine {public static int GetColumnTop(int x,int z){return 145;}}
static class Voxel {public static bool IsBlock(XYZ p){return ForestTree.IsStump(p);}}
class ForestPreview {
    public void Rebuild(List<XYZ> sites){}
    public void Draw(){}
    public void Dispose(){}
}
namespace Brix.Engine {public static class Neo {public static bool IsMultiplayer=true;}}
namespace Brix.Legacy {
    public class TreeRegistry:MonoBehaviour {
        public static TreeRegistry Instance;
        public new TreeRegistry gameObject {get{return this;}}
        public readonly Dictionary<uint,GameObject> orders=new Dictionary<uint,GameObject>();
        public readonly HashSet<XYZ> stumps=new HashSet<XYZ>();
        public ForestGrowth host;
        public Dictionary<XYZ,int> trees=new Dictionary<XYZ,int>();
        public T AddComponent<T>() where T:MonoBehaviour,new(){
            var c=new T();host=(ForestGrowth)(object)c;return c;
        }
        public static int GetPseudoRandomArbreInfo(int key){return 1+key%14;}
        public int GetTree(XYZ p){int n;return trees.TryGetValue(p,out n)?n:0;}
        public bool Add(XYZ p,int info){trees.Add(p,info);return true;}
        public void ModifyTree(XYZ p,int info){trees[p]=info;}
        public void Remove(XYZ p){if(trees.Remove(p))ForestGrowth.Removed(this,p);}
    }
}
public class Journee {public static Journee instance=new Journee();}
static class GameSignals {
    public const int LevelReady=1;
    public static Action ready;
    public static void LateConnectOnce(int signal,Action a,object arg){ready=a;}
}
class ForestClock {
    public static double delta;
    public float Phase=13;
    public void Resume(float phase){Phase=phase;}
    public void Reset(){}
    public double Advance(){return delta;}
}
public class ForestSeedlings {
    public readonly Dictionary<XYZ,int> visible=new Dictionary<XYZ,int>();
    public void Set(XYZ p,int n){visible[p]=n;}
    public void Remove(XYZ p){visible.Remove(p);}
    public void Draw(){}
    public void Dispose(){visible.Clear();}
}
class ForestTree {
    public const int FullSize=15, Headroom=11;
    XYZ root;
    int data;
    static TreeRegistry World {get{return TreeRegistry.Instance;}}
    public bool Intact {get{return data==World.GetTree(root);}}
    public static bool SeedIntact(XYZ p){return World.GetTree(p)==0;}
    public static bool IsStump(XYZ p){return World.stumps.Contains(p);}
    public static bool CanPlant(XYZ p,bool planning){return SeedIntact(p) && !ForestGrowth.IsYoung(p);}
    public static bool Plan(XYZ p,List<GameObject> logs){return CanPlant(p,true);}
    public static bool Prepare(XYZ p,out bool b){b=World.stumps.Remove(p);return !b && CanPlant(p,false);}
    public static ForestTree Adopt(XYZ p,int size){
        int info=World.GetTree(p);
        return info!=0 && (info>>4)==size ? new ForestTree{root=p,data=info}:null;
    }
    public static bool Sprout(XYZ p,out ForestTree t){
        World.Add(p,TreeRegistry.GetPseudoRandomArbreInfo(p.ToScalaire()));t=Adopt(p,0);return true;
    }
    public bool TryGrow(int size){data=(size<<4)|(data&15);World.ModifyTree(root,data);return true;}
}
public sealed partial class ForestGrowth {
    public static void Switch(TreeRegistry world){
        TreeRegistry.Instance=world;
        current=world.host;
    }
    public void Tick(double hours){
        ForestClock.delta=hours;
        Time.time++;
        LateUpdate();
    }
    public double Age(XYZ p){return hours-growing[p].born;}
}
class Session {
    static TreeRegistry server=new TreeRegistry();
    static readonly User hostUser=new User();
    static XYZ Tile(int i){return new XYZ(100+i,144,222);}
    public static void Check(bool ok,string s){if(!ok)throw new Exception(s);}
    static ForestGrowth Host(){
        ForestGrowth.Switch(server);
        User.LocalUser=hostUser;
        NetworkServer.active=true;
        return ForestGrowth.ForMap();
    }
    static void Handle(byte[] body,NetworkConnection source){
        UNetManager.instance.LocalNetworkClient.handlers[24874](new NetworkMessage{
            conn=source,reader=new NetworkReader(body)});
    }
    static void Receive(User peer,TreeRegistry client){
        NetworkServer.active=false;
        User.LocalUser=peer;
        ForestGrowth.Switch(client);
        ClientScene.readyConnection=peer.connectionToClient;
        ForestNetwork.Listen();ForestNetwork.Listen();
        var frames=peer.connectionToClient.frames;
        while(frames.Count!=0)Handle(frames.Dequeue(),peer.connectionToClient);
    }
    static void CheckSite(TreeRegistry client,int index,int stage){
        var p=Tile(index);
        Check(ForestGrowth.IsYoung(p)==(stage<8),"protection "+index);
        var models=client.host.seedlings.visible;
        Check(models.ContainsKey(p)==(stage<4) && (stage>=4 || models[p]==stage),"visual "+index);
        Check(client.GetTree(p)==server.GetTree(p),"native trunk "+index);
    }
    static void Flush(int rounds=4){
        for(int i=0;i<rounds;i++)Host().sync.SendPending();
    }
    static GameObject Order(TreeRegistry scene,uint id,Faction faction,int index){
        var target=new GameObject();
        target.data=new HarvestData{netId=new NetworkInstanceId(id),gameObject=target};
        target.order=new HarvestProject{gameObject=target,faction=faction,
            Balise=new Beacon{position=Tile(index),radius=2}};
        scene.orders.Add(id,target);
        return target;
    }
    static HashSet<XYZ> History(GameObject obj,string field){
        Check(obj.zone!=null,"missing order preview");
        return (HashSet<XYZ>)typeof(ForestZone).GetField(field,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(obj.zone);
    }
    static void CheckHistory(TreeRegistry client,uint id,int sown,int uprooted){
        var obj=client.orders[id];
        var done=History(obj,"completed");
        var reclaimed=History(obj,"reclaimed");
        Check(done.Count==sown && done.SetEquals(History(server.orders[id],"completed")),"sown history "+id);
        Check(reclaimed.Count==uprooted && reclaimed.SetEquals(History(server.orders[id],"reclaimed")),"stump history "+id);
    }
    static void CheckFrames(User peer,int global,int privateFrames){
        int trees=0,orders=0;
        foreach(var body in peer.connectionToClient.frames){
            if(body[0]==4)orders++;
            else trees++;
        }
        Check(trees==global && orders==privateFrames,"unexpected frames: trees="+trees+" orders="+orders);
    }
    static void TestOrders(){
        // Two allies and a different faction all see the same terrain. Every
        // order exists on each peer so a leaked history cannot pass unnoticed.
        server=new TreeRegistry();
        Host();
        var team=new Faction();
        var a=new User{faction=team};
        var b=new User{faction=team};
        var rival=new User{faction=new Faction()};
        var one=new TreeRegistry();
        var two=new TreeRegistry();
        var other=new TreeRegistry();
        const uint main=70001, second=70002, foreign=70003;
        foreach(var world in new[]{server,one,two,other}){
            Order(world,main,team,410);
            Order(world,second,team,420);
            Order(world,foreign,rival.faction,430);
        }
        var plan=server.orders[main];
        var extra=server.orders[second];
        for(int i=0;i<401;i++)plan.data.Load(Tile(i));
        server.orders[foreign].data.Load(Tile(430));
        foreach(var target in server.orders.Values)ForestOrders.OnChanged(target.order);
        ForestNetwork.Ready(a);ForestNetwork.Ready(b);ForestNetwork.Ready(rival);
        // Five order frames (reset, 401 stumps and 401 plantings), and
        // another reset for a separate, empty order. Fail mid-snapshot.
        Flush(1);
        b.connectionToClient.backPressure=true;
        Flush(6);
        CheckFrames(a,1,6);CheckFrames(b,1,1);CheckFrames(rival,1,1);
        Receive(a,one);Receive(rival,other);
        CheckHistory(one,main,401,401);CheckHistory(one,second,0,0);
        CheckHistory(other,foreign,1,1);
        Check(!one.orders[foreign].zone && !other.orders[main].zone,"foreign snapshot");
        b.connectionToClient.backPressure=false;
        Flush(6);CheckFrames(b,1,6);Receive(b,two);
        CheckHistory(two,main,401,401);CheckHistory(two,second,0,0);

        // Reject the whole frame if a reset is followed by an invalid row.
        var invalid=new ForestNetwork.Packet{flags=4,order=main,count=2};
        invalid.stages[1]=ForestNetwork.Sown; // key 0 cannot be a root
        var writer=new NetworkWriter();
        invalid.Serialize(writer);
        Handle(writer.ToArray(),b.connectionToClient);
        CheckHistory(two,main,401,401);

        Host();
        XYZ site=plan.order.Balise.position;
        server.stumps.Add(site);
        plan.zone.Fill(plan.order.Balise,new HashSet<XYZ>());
        extra.zone.Fill(extra.order.Balise,new HashSet<XYZ>());
        plan.zone.Sow(site); // remove stump first
        Flush();CheckFrames(a,0,1);CheckFrames(b,0,1);CheckFrames(rival,0,0);
        Receive(a,one);Receive(b,two);
        CheckHistory(one,main,401,402);CheckHistory(two,main,401,402);

        // Block just one peer while planting, switching modes and planting
        // on a second order. The first sow must not survive the later reset.
        Host();
        b.connectionToClient.backPressure=true;
        plan.zone.Sow(site);
        plan.order.continuous=true;plan.zone.Bind(plan.order);
        extra.zone.Sow(extra.order.Balise.position);
        Flush();
        CheckFrames(a,1,2);CheckFrames(b,0,0);CheckFrames(rival,1,0);
        Receive(a,one);CheckHistory(one,main,0,402);CheckHistory(one,second,1,0);
        Receive(rival,other);CheckSite(other,410,0);CheckSite(other,420,0);
        Check(!other.orders[main].zone && !other.orders[second].zone,"foreign live update");
        b.connectionToClient.backPressure=false;
        Flush();CheckFrames(b,1,2);Receive(b,two);
        CheckHistory(two,main,0,402);CheckHistory(two,second,1,0);
        CheckSite(two,410,0);CheckSite(two,420,0);

        // A new snapshot replaces obsolete entries in both sets. A mode
        // change by itself clears only completed sites.
        History(two.orders[main],"reclaimed").Add(Tile(500));
        History(two.orders[main],"completed").Add(Tile(501));
        Host();
        b.connectionToClient=new NetworkConnection();
        ForestNetwork.Ready(b);
        Flush(6);CheckFrames(b,1,4);Receive(b,two);
        CheckHistory(two,main,0,402);CheckHistory(two,second,1,0);
        Flush(100);
        CheckFrames(a,0,0);CheckFrames(b,0,0);CheckFrames(rival,0,0);
        Console.WriteLine("PASS 2 allies + rival, 401 stumps and plantings, order isolation, retries, resets, reconnect, idle");
    }
    public static void Main(){
        User a=new User(), b=new User();
        TreeRegistry left=new TreeRegistry(), right=new TreeRegistry();
        bool stump;
        var host=Host();
        ForestNetwork.Ready(a);
        Flush();Receive(a,left);
        Check(left.host!=null && left.trees.Count==0,"empty map");
        Host();
        for(int i=0;i<401;i++)Check(ForestGrowth.TrySow(Tile(i),out stump),"sow");
        host.Tick(0);
        ForestNetwork.Ready(b);
        b.connectionToClient.backPressure=true;
        host.Tick(3.125);
        Check(b.connectionToClient.frames.Count==0,"failed send");
        b.connectionToClient.backPressure=false;
        Flush();
        Receive(a,left);CheckSite(left,0,1);CheckSite(left,400,1);
        Receive(b,right);CheckSite(right,0,1);CheckSite(right,400,1);
        Check(left.host.seedlings.visible.Count==401 && right.host.seedlings.visible.Count==401,"large snapshot");
        // A wrong connection or an incomplete message must not edit the map.
        var bad=new byte[]{3,0};
        Handle(bad,a.connectionToClient);
        Handle(new byte[]{3,1,1},b.connectionToClient);
        Handle(new byte[]{3,1,0,0,0,0,8},b.connectionToClient);
        CheckSite(right,0,1);
        right.host.Tick(200);CheckSite(right,0,1);
        for(int stage=2;stage<=8;stage++){
            Host().Tick(3);
            Flush();Receive(a,left);CheckSite(left,5,stage);
            Receive(b,right);CheckSite(right,399,stage);
        }
        Flush();Check(a.connectionToClient.frames.Count==0,"idle traffic");
        Host();
        b.connectionToClient.isReady=false;
        server.Remove(Tile(5));Flush();Receive(a,left);CheckSite(left,5,9);
        Check(right.trees.Count==401,"disconnected peer");
        Host();
        b.connectionToClient=new NetworkConnection();
        ForestNetwork.Ready(b);
        Flush();Receive(b,right);CheckSite(right,5,9);
        Check(right.trees.Count==400,"obsolete tree after snapshot");
        // Save with one native trunk, one seed and over 300 mature trees.
        Host();
        ForestGrowth.TrySow(Tile(5),out stump);
        host.Tick(0);host.Tick(16.375);
        ForestGrowth.TrySow(Tile(401),out stump);
        host.Tick(0);host.Tick(.0625);
        string payload=ForestGrowth.Capture();
        byte[] saved=Convert.FromBase64String(payload);
        Check(saved.Length==31 && saved[0]==1,"saved mature trees or changed save format");
        // Loading these same bytes in 1.4.3 should yield the same progress.
        for(int i=5;i<saved.Length;i+=13){
            int key=BitConverter.ToInt32(saved,i);
            double oldHours=BitConverter.ToDouble(saved,i+5);
            Check(key==Tile(5).ToScalaire() ? saved[i+4]==5 && oldHours==32.875 :
                key==Tile(401).ToScalaire() && saved[i+4]==0 && oldHours==.125,"1.4.3 progress");
        }
        server=new TreeRegistry{trees=new Dictionary<XYZ,int>(server.trees)};
        host=Host();
        foreach(string value in new[]{null,"","bad data",payload.Substring(4)})
            ForestGrowth.Restore(Journee.instance,value);
        Check(!ForestGrowth.IsYoung(Tile(5)),"invalid data accepted");
        ForestGrowth.Restore(Journee.instance,payload);
        host.Tick(90);
        Check(host.Age(Tile(5))==16.4375 && host.Age(Tile(401))==.0625,"age roundtrip");
        ForestNetwork.Ready(a);
        GameSignals.ready();
        var fresh=new TreeRegistry{trees=new Dictionary<XYZ,int>(server.trees)};
        Flush();Receive(a,fresh);
        CheckSite(fresh,5,5);CheckSite(fresh,401,0);
        Host().Tick(7.5625);
        Flush();Receive(a,fresh);
        CheckSite(fresh,5,8);CheckSite(fresh,401,2);
        Console.WriteLine("PASS 2 peers, 401 sites, snapshot, changes, blocked send, removal, reconnect, saved game");
        TestOrders();
    }
}
