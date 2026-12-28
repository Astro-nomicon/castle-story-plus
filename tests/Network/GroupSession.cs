using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Network;
using Newtonsoft.Json;
using UnityEngine.Networking;

// Stand-ins for scene objects and transport only. GroupSave.cs is compiled
// unchanged. MessageBase, NetworkWriter, NetworkReader and IDs are real UNet.
namespace UnityEngine {
    public class Object {
        public static implicit operator bool(Object value){return value!=null;}
        public static T[] FindObjectsOfType<T>(){return (T[])(object)Session.scene;}
    }
    static class Debug {
        public static void LogWarning(string message){throw new Exception(message);}
    }
}
namespace Brix.Engine { static class Neo { public static bool IsMultiplayer=true; } }
namespace Brix.Game {
    public class User : UnityEngine.Object {
        public static User LocalUser;
        public object gameObject=new object();
        public string ScreenName;
        public int factionNumber=1;
        public bool LevelReady=true;
        public NetworkConnection connectionToClient;
    }
    class Faction : UnityEngine.Object { public List<object> OwnerSyncList=new List<object>(); }
    class Affiliation : UnityEngine.Object { public Faction faction; }
}
namespace Brix.Game.AI {
    [JsonObject(MemberSerialization.OptIn)]
    class Labor : UnityEngine.Object {
        public Affiliation affiliation;
        [JsonProperty] private string CSP_Groups=null;
        public string Saved {get{return CSP_Groups;}}
    }
}
namespace Brix.Game.AI.Damage {
    class BricktronDamageReceiver : UnityEngine.Object {
        public NetworkInstanceId netId;
        public float CurrentHP=100;
        public Labor labor;
        public T GetComponent<T>(){return (T)(object)labor;}
    }
}
static class UnitBars { public static readonly List<object> Units=new List<object>(); }
namespace Brix.Network {
    class LobbyPlayer : UnityEngine.Object {
        public NetworkConnection connectionToClient;
        public ulong Network_steamID;
        public byte slot;
    }
    class UNetManager {
        public static UNetManager instance;
        public NetworkClient LocalNetworkClient;
        public List<LobbyPlayer> LobbyPlayerList=new List<LobbyPlayer>();
        public Dictionary<NetworkConnection,User> users=new Dictionary<NetworkConnection,User>();
        public User GetUserFromConnection(NetworkConnection conn){
            User u; users.TryGetValue(conn,out u); return u;
        }
    }
}
namespace UnityEngine.Networking {
    public class NetworkConnection {
        public bool isReady=true;
        public int connectionId;
        public readonly Queue<byte[]> outgoing=new Queue<byte[]>();
        public bool Send(short type,MessageBase packet){
            if(type!=Session.Type)throw new Exception("Unexpected message number "+type);
            var writer=new NetworkWriter();
            writer.StartMessage(type);
            packet.Serialize(writer);
            writer.FinishMessage();
            // Same payload boundary as NetworkConnection.HandleReader. The
            // registered delegate sees only the body, even in a batched frame.
            var frame=new NetworkReader(writer.ToArray());
            int length=frame.ReadUInt16();
            Session.Check(frame.ReadInt16()==type && frame.Length==length+4,"frame header");
            outgoing.Enqueue(frame.ReadBytes(length));
            return true;
        }
    }
    delegate void NetworkMessageDelegate(NetworkMessage message);
    class NetworkMessage {
        public NetworkConnection conn;
        public NetworkReader reader;
    }
    static class ClientScene { public static NetworkConnection readyConnection; }
    class NetworkClient {
        public Dictionary<short,NetworkMessageDelegate> handlers=new Dictionary<short,NetworkMessageDelegate>();
        public void RegisterHandler(short type,NetworkMessageDelegate handler){handlers.Add(type,handler);}
    }
    static class NetworkServer {
        public static bool active;
        public static Dictionary<short,NetworkMessageDelegate> handlers=new Dictionary<short,NetworkMessageDelegate>();
        public static void RegisterHandler(short type,NetworkMessageDelegate handler){handlers.Add(type,handler);}
    }
}
class UIGameSelector : UnityEngine.Object {
    public static UIGameSelector instance;
    public UIGameSelector gameObject {get{return this;}}
    public BricktronGroups groups;
    public T GetComponent<T>(){return (T)(object)groups;}
    public T AddComponent<T>() where T:new(){T t=new T();groups=(BricktronGroups)(object)t;return t;}
}
class BricktronGroups : UnityEngine.Object {
    public readonly List<uint>[] slots=new List<uint>[10];
    public int lastSlot=3,restores;
    // RESTORE
    void UpdateLabels(){restores++;}
}

enum Login { Steam, LAN, Direct }
class Peer {
    public readonly User user=new User();
    public readonly NetworkConnection clientEnd=new NetworkConnection();
    public readonly NetworkClient client=new NetworkClient();
    public readonly UIGameSelector selector=new UIGameSelector();
    public NetworkConnection serverEnd {get{return user.connectionToClient;}}
    public Peer(byte index,Faction faction,Login login,bool reload){
        user.ScreenName=login==Login.Steam && reload?"changed"+index:"same";
        int connection=index+(reload && login!=Login.Direct?20:0);
        user.connectionToClient=new NetworkConnection{connectionId=connection};
        var manager=UNetManager.instance;
        manager.users.Add(serverEnd,user);
        if(login!=Login.Direct)manager.LobbyPlayerList.Add(new LobbyPlayer{
            connectionToClient=serverEnd,
            Network_steamID=login==Login.Steam?(ulong)(200+index):0,
            slot=login==Login.Steam && reload?(byte)(2-index):index
        });
        faction.OwnerSyncList.Add(user.gameObject);
    }
    public void Current(){
        NetworkServer.active=this==Session.host;
        User.LocalUser=user;
        UNetManager.instance.LocalNetworkClient=client;
        ClientScene.readyConnection=clientEnd;
        UIGameSelector.instance=selector;
    }
    public void Receive(NetworkConnection sender,byte[] payload){
        Current();
        var handlers=NetworkServer.active?NetworkServer.handlers:client.handlers;
        handlers[Session.Type](new NetworkMessage{conn=sender,reader=new NetworkReader(payload)});
    }
    public void Edit(int slot,params uint[] ids){
        Current();
        GroupSave.Changed(slot,new List<uint>(ids));
        if(this!=Session.host)Session.host.Receive(serverEnd,clientEnd.outgoing.Dequeue());
        Session.Check(clientEnd.outgoing.Count==0,"unexpected extra edit");
    }
    public void Expect(int slot,params uint[] expected){
        var g=selector.groups;
        Session.Check(g && g.restores==1 && g.lastSlot==-1,"missing or repeated restore");
        var actual=g.slots[slot]??new List<uint>();
        Session.Check(actual.Count==expected.Length && new HashSet<uint>(actual).SetEquals(expected),
            "wrong composition for "+user.ScreenName+" slot "+slot);
    }
}
static class Session {
    public const short Type=24872;
    public static BricktronDamageReceiver[] scene;
    public static Peer host;
    static Peer a,b;
    static void Boot(Login login,string json){
        bool reload=json!=null;
        UNetManager.instance=new UNetManager();
        NetworkServer.handlers.Clear();
        var shared=new Faction();
        // All players share a name and a faction at first. Reorder the lobby.
        // Keep only Steam IDs, LAN slots or direct connection numbers stable.
        host=new Peer(0,shared,login,reload);
        if(reload){
            b=new Peer(2,shared,login,reload);
            a=new Peer(1,shared,login,reload);
        }else{
            a=new Peer(1,shared,login,reload);
            b=new Peer(2,shared,login,reload);
        }
        foreach(var p in new[]{host,a,b}){
            p.Current();
            GroupSave.Listen();GroupSave.Listen();
        }
        Check(NetworkServer.handlers.Count==1 && a.client.handlers.Count==1 && b.client.handlers.Count==1,
            "listener registration");
        var oldIds=new uint[]{11,12,13,51,52,0};
        var newIds=new uint[]{13,24105,11,101,102,0};
        var workers=json==null?null:JsonConvert.DeserializeObject<Labor[]>(json);
        scene=new BricktronDamageReceiver[oldIds.Length];
        UnitBars.Units.Clear();
        for(int i=0;i<scene.Length;i++){
            var labor=workers==null?new Labor():workers[i];
            labor.affiliation=new Affiliation{faction=i==3?new Faction():shared};
            scene[i]=new BricktronDamageReceiver{netId=new NetworkInstanceId((reload?newIds:oldIds)[i]),
                labor=labor,CurrentHP=i==4?0:100};
            UnitBars.Units.Add(scene[i]);
        }
        host.Current();
    }
    public static void Check(bool valid,string test){if(!valid)throw new Exception(test);}
    static string Save(){return JsonConvert.SerializeObject(Array.ConvertAll(scene,h=>h.labor));}
    static void EditRejections(){
        string original=Save();
        var edit=new byte[]{1,1,0,13,0,0,0};
        foreach(byte[] bytes in new[]{
            new byte[0], new byte[]{1,0,0},new byte[]{11,1,0,11,0,0,0},new byte[]{1,245,1},
            new byte[]{1,1,0,0,0,0,0},new byte[]{1,1,0,11},new byte[]{1,2,0,11,0,0,0,11,0,0,0},
            new byte[]{1,1,0,13,0,0,0,123},new byte[]{10,1,0,11,0,0,0,2,0}}){
            host.Receive(a.serverEnd,bytes);
            Check(Save()==original,"malformed edit changed state");
        }
        host.Receive(null,edit);
        host.Receive(new NetworkConnection(),edit);
        a.serverEnd.isReady=false;host.Receive(a.serverEnd,edit);a.serverEnd.isReady=true;
        a.user.LevelReady=false;host.Receive(a.serverEnd,edit);a.user.LevelReady=true;
        UNetManager.instance.users[a.serverEnd]=b.user;
        host.Receive(a.serverEnd,edit);
        UNetManager.instance.users[a.serverEnd]=a.user;
        Check(Save()==original,"wrong owner, missing connection or not ready");
        a.Edit(1,51,52,9999);
        host.Edit(0,51,52,9999);
        host.Edit(0);
        Check(Save()==original,"wholly stale, foreign or empty edits erased an existing group");
    }
    static void SnapshotRejections(byte[] valid){
        a.Receive(new NetworkConnection(),valid);
        a.clientEnd.isReady=false;a.Receive(a.clientEnd,valid);a.clientEnd.isReady=true;
        foreach(byte[] bytes in new[]{
            new byte[]{1,1,0,11,0,0,0},new byte[]{10,1,0,13,0,0,0,0,0},
            new byte[]{10,1,0,13,0,0,0,0,4},new byte[]{10,1,0,13,0,0,0,1},
            new byte[]{10,1,0,13,0,0,0,1,0,123}})a.Receive(a.clientEnd,bytes);
        Check(!a.selector.groups,"untrusted snapshot applied");
    }
    static void Main(){
        foreach(Login login in new[]{Login.Steam,Login.LAN,Login.Direct})Run(login);
        Console.WriteLine("PASS direction, ownership, readiness, stale IDs, truncation, trailing bytes, invalid ID, count and mask");
    }
    static void Run(Login login){
        Boot(login,null);
        host.Edit(1,11,13); host.Edit(0,11);
        a.Edit(1,11,12); a.Edit(5,11,12); a.Edit(1,12,13);
        b.Edit(1,13); b.Edit(0,11,13,51,52,9999);
        Check(scene[3].labor.Saved==null && scene[4].labor.Saved==null && scene[5].labor.Saved==null,
            "foreign, dead or unspawned unit modified");
        EditRejections();
        string saved=Save();
        Boot(login,saved);
        GroupSave.Ready(host.user);
        Check(host.serverEnd.outgoing.Count==0 && !a.selector.groups && !b.selector.groups,"host restore leaked");
        host.Expect(1,13,11);host.Expect(0,13);host.Expect(5);
        GroupSave.Ready(a.user);
        Check(a.serverEnd.outgoing.Count==1 && b.serverEnd.outgoing.Count==0,"snapshot sent to wrong client");
        GroupSave.Ready(b.user);
        Check(a.serverEnd.outgoing.Count==1 && b.serverEnd.outgoing.Count==1,"unexpected snapshot count");
        byte[] first=a.serverEnd.outgoing.Dequeue();
        SnapshotRejections(first);
        b.Receive(b.clientEnd,b.serverEnd.outgoing.Dequeue());
        b.Expect(1,11);b.Expect(0,13,11);b.Expect(5);
        Check(!a.selector.groups,"another client's group changed");
        a.Receive(a.clientEnd,first);
        a.Expect(1,24105,11);a.Expect(5,13,24105);a.Expect(0);
        foreach(var p in new[]{host,a,b})for(int i=2;i<10;i++)if(i!=5)p.Expect(i);
        Check(Save()==saved,"snapshot mutated worker data");
        Console.WriteLine("PASS "+login+" host + two shared-faction clients, JSON reload, remapped IDs, private snapshots and restored slots");
    }
}
