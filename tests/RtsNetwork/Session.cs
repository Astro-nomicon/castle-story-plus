using System;
using System.Collections.Generic;
using System.Reflection;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Network;
using UnityEngine.Networking;

// RtsNetwork.cs, including packet validation and both registered handlers,
// is compiled unchanged. The game scene and socket transport are simulated.
namespace UnityEngine {
    public class Object {
        public static implicit operator bool(Object obj){return obj!=null;}
    }
    static class Time { public static float realtimeSinceStartup; }
}
namespace Brix.Engine { static class Neo {public static bool IsMultiplayer=true;} }
namespace Brix.Game {
    class Faction : UnityEngine.Object {
        private int CSP_Rules=0;
        public static int Read_CSP_Rules(Faction f){return f.CSP_Rules;}
        public static void Write_CSP_Rules(Faction f,int rules){f.CSP_Rules=rules;}
        public int ID;
        public bool NetworkIsSpectator;
        public List<User> OwnerSyncList=new List<User>();
        public static Faction[] teams;
        public static Faction[] GetAllFactions(){return teams;}
        public int Rules {get{return CSP_Rules;}}
    }
    class User : UnityEngine.Object {
        public static User LocalUser;
        public Faction faction;
        public bool LevelReady=true;
        public NetworkConnection connectionToClient;
        public User gameObject {get{return this;}}
        public T GetComponent<T>(){return (T)(object)this;}
    }
    class Affiliation : UnityEngine.Object {public Faction faction;}
}
namespace Brix.Game.AI {
    class Labor : UnityEngine.Object {
        public Affiliation affiliation;
        public NetworkIdentity identity;
        public ushort status;
        public T GetComponent<T>(){return (T)(object)identity;}
    }
}
namespace Brix.Game.AI.Damage {
    class BricktronDamageReceiver : UnityEngine.Object {
        public Labor labor;
        public NetworkInstanceId netId;
        public int CurrentHP=80;
        public bool isActiveAndEnabled=true;
        public T GetComponent<T>(){return (T)(object)labor;}
    }
}
namespace Brix.Network {
    static class SessionUsers {
        public static Dictionary<NetworkConnection,User> users=new Dictionary<NetworkConnection,User>();
    }
    class UNetManager {
        public static UNetManager instance=new UNetManager();
        public NetworkClient LocalNetworkClient=new NetworkClient();
        public User GetUserFromConnection(NetworkConnection conn){
            User u;SessionUsers.users.TryGetValue(conn,out u);return u;
        }
    }
}
namespace UnityEngine.Networking {
    class NetworkIdentity : UnityEngine.Object {public NetworkInstanceId netId;}
}
// TRANSPORT
static class UnitBars {public static List<object> Units=new List<object>();}
static class RtsMode {
    // RULES
    internal static ushort Status(Labor worker){return worker.status;}
}
static class Session {
    public const short Type=24873;
    static readonly Faction blue=new Faction{ID=17}, green=new Faction{ID=32};
    static readonly Faction copy=new Faction{ID=17};
    static readonly User host=new User{faction=green};
    static readonly User client=new User{faction=copy};
    static readonly NetworkConnection uplink=new NetworkConnection();
    static User Peer(Faction team){
        var u=new User{faction=team,connectionToClient=new NetworkConnection()};
        SessionUsers.users.Add(u.connectionToClient,u);team.OwnerSyncList.Add(u);return u;
    }
    static Labor Unit(Faction team,uint id,ushort status){
        var net=new NetworkInstanceId(id);
        var w=new Labor{affiliation=new Affiliation{faction=team},identity=new NetworkIdentity{netId=net},status=status};
        UnitBars.Units.Add(new BricktronDamageReceiver{netId=net,labor=w});return w;
    }
    public static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Current(bool server){
        NetworkServer.active=server;User.LocalUser=server?host:client;
        ClientScene.readyConnection=server?null:uplink;
        RtsNetwork.Listen();RtsNetwork.Listen();
    }
    static void Receive(bool server,NetworkConnection source,byte[] bytes){
        Current(server);
        var handlers=server?NetworkServer.handlers:UNetManager.instance.LocalNetworkClient.handlers;
        handlers[Type](new NetworkMessage{conn=source,reader=new NetworkReader(bytes)});
    }
    static void Tick(float time){
        Current(true);UnityEngine.Time.realtimeSinceStartup=time;RtsNetwork.Tick();
    }
    static void Reject(params byte[] bytes){
        try {new RtsNetwork.Packet().Deserialize(new NetworkReader(bytes));}
        catch(FormatException){return;}
        throw new Exception("accepted malformed packet of length "+bytes.Length);
    }
    static void Codec(){
        for(int i=0;i<256;i++){
            bool valid=i/16<=12 && i%16/4==0 && ((i/2)%2==0 || i>=16);
            byte[] data={(byte)i,17,0,0,0,0,0};
            if(!valid){Reject(data);continue;}
            var packet=new RtsNetwork.Packet();
            packet.Deserialize(new NetworkReader(data));
            Check(!packet.edit && packet.value==i,"rule flags");
        }
        foreach(int n in new[]{0,1,100,500}){
            var p=new RtsNetwork.Packet{value=195,team=17,count=n};
            for(int i=0;i<n;i++){
                p.ids[i]=(uint)(i+46);
                int job=1+i%RtsMode.HaulLogs;
                int reason=job==RtsMode.Planting ? ((i/RtsMode.HaulLogs)%2==0 ? RtsMode.NeedSite : RtsMode.NeedLogs) :
                    (i/RtsMode.HaulLogs+i)%(RtsMode.Deliver+1);
                p.states[i]=(ushort)(job+(reason<<8));
            }
            var writer=new NetworkWriter();writer.StartMessage(Type);
            p.Serialize(writer);writer.FinishMessage();
            var frame=writer.ToArray();
            Check(frame.Length==11+6*n,"snapshot length");
            int length=frame.Length;
            Array.Resize(ref frame,length+120);
            var q=new RtsNetwork.Packet();var reader=new NetworkReader(frame);reader.ReadUInt32();
            q.Deserialize(reader);
            Check(!q.edit && q.Same(p) && reader.Position==length,"fragments");
            frame[2]^=1;reader=new NetworkReader(frame);reader.ReadUInt32();
            try{q.Deserialize(reader);throw new Exception("accepted another message type");}
            catch(FormatException){}
        }
        Reject();Reject(1);Reject(1,0);Reject(1,4);Reject(2,1);Reject(1,0,0,0,0,245,1);Reject(1,0,0,0,0,1,0);
        Reject(1,0,0,0,0,1,0,0,0,0,0,1,0);
        Reject(1,0,0,0,0,1,0,7,0,0,0,0,0);
        Reject(1,0,0,0,0,1,0,7,0,0,0,17,0);
        Reject(1,0,0,0,0,1,0,7,0,0,0,15,18);
        Reject(1,0,0,0,0,1,0,7,0,0,0,16,16);
        Reject(1,0,0,0,0,1,0,7,0,0,0,1,16);
        Reject(0,0,0,0,0,1,0,7,0,0,0,1,0);
        Reject(1,0,0,0,0,2,0,7,0,0,0,1,0,7,0,0,0,2,0);
    }
    static void Main(){
        Codec();
        Faction.teams=new[]{blue,green};
        green.OwnerSyncList.Add(host);
        var a=Peer(blue);var b=Peer(green);var ally=Peer(blue);
        var A=a.connectionToClient;var B=b.connectionToClient;
        var builder=Unit(blue,10,259);var other=Unit(green,20,1035);
        Unit(blue,30,1);((BricktronDamageReceiver)UnitBars.Units[2]).CurrentHP=0;
        Unit(blue,40,1);((BricktronDamageReceiver)UnitBars.Units[3]).isActiveAndEnabled=false;
        Unit(blue,0,1);
        typeof(Faction).GetField("CSP_Rules",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(copy,71);
        Check(RtsMode.Rules(copy)==67,"load 1.3.1 without the obsolete stance");
        RtsMode.Apply(copy,0);
        Current(true);RtsNetwork.Change(1);
        Current(false);RtsNetwork.Change(1);RtsNetwork.Change(2);
        var edit=uplink.outgoing.Dequeue();
        var local=uplink.outgoing.Dequeue();
        Check(edit.Length==2 && blue.Rules==0 && copy.Rules==0,"premature client edit");
        Receive(true,new NetworkConnection(),edit);
        A.isReady=false;Receive(true,A,edit);A.isReady=true;
        a.LevelReady=false;Receive(true,A,edit);a.LevelReady=true;
        a.connectionToClient=B;Receive(true,A,edit);a.connectionToClient=A;
        blue.NetworkIsSpectator=true;Receive(true,A,edit);blue.NetworkIsSpectator=false;
        blue.OwnerSyncList.Remove(a);Receive(true,A,edit);blue.OwnerSyncList.Add(a);
        Receive(true,A,new byte[]{255});Receive(true,A,new byte[]{1,17,0,0,0,0,0});
        Check(blue.Rules==0 && green.Rules==1,"non-owner, spectator, not-ready, malformed or snapshot edit");
        Receive(true,A,edit);
        Receive(true,ally.connectionToClient,local);
        Receive(true,A,edit);
        Check(blue.Rules==67 && green.Rules==1 && RtsMode.Radius(builder)==40 &&
            RtsMode.Radius(other)==0,"simultaneous co-owner edits must merge");
        Current(false);RtsNetwork.Change(16);RtsNetwork.Change(16);
        Receive(true,A,uplink.outgoing.Dequeue());
        Receive(true,ally.connectionToClient,uplink.outgoing.Dequeue());
        Check(blue.Rules==99 && green.Rules==1 && RtsMode.Radius(builder)==60,"shared distance");
        Check(RtsNetwork.Edited(195,16,1)==195 && RtsNetwork.Edited(19,16,0)==19 &&
            RtsNetwork.Edited(97,16,1)==97,"radius bounds and stale edit after disabling");
        Tick(0);
        var x=A.outgoing.Dequeue();var y=B.outgoing.Dequeue();
        Check(x.Length==13 && y.Length==13 && BitConverter.ToString(x)==
            BitConverter.ToString(ally.connectionToClient.outgoing.Dequeue()),"owner list or unit filter");
        Receive(false,uplink,y);Receive(false,new NetworkConnection(),x);Receive(false,uplink,edit);
        Check(copy.Rules==0,"foreign team or wrong server");
        builder.affiliation.faction=copy;
        Receive(false,uplink,x);
        Check(copy.Rules==99 && RtsNetwork.Read(builder)==259 && RtsNetwork.Read(other)==0,"status transfer");
        Receive(false,uplink,new byte[]{1,17,0,0,0,4});Receive(false,uplink,y);
        Check(copy.Rules==99 && RtsNetwork.Read(builder)==259,"damaged snapshot replaced good state");
        builder.affiliation.faction=blue;
        Tick(.5f);Check(A.outgoing.Count+B.outgoing.Count==0,"sent unchanged state");
        builder.status=515;Tick(1);
        Check(A.outgoing.Count==1 && B.outgoing.Count==0,"wrong status recipients");
        Tick(5);Check(A.outgoing.Count==2 && B.outgoing.Count==1,"late join refresh");
        var joiner=Peer(blue);
        RtsNetwork.PeerReady();Tick(5.1f);
        Check(joiner.connectionToClient.outgoing.Count==1,"co-owner had to wait for periodic update");
        var stale=ally.connectionToClient;
        blue.OwnerSyncList.Remove(ally);
        stale.outgoing.Clear();Receive(true,stale,new byte[]{0,1});
        Check(blue.Rules==99,"departed owner can edit");
        A.outgoing.Clear();Current(false);RtsNetwork.Change(1);
        Receive(true,A,uplink.outgoing.Dequeue());Tick(6);
        var empty=A.outgoing.Dequeue();Check(empty.Length==7,"stale jobs after disable");
        Receive(false,uplink,empty);
        Check(copy.Rules==98 && RtsNetwork.Read(builder)==0 && stale.outgoing.Count==0,"stale remote state");
        Current(true);Receive(true,B,local);
        Check(green.Rules==67 && blue.Rules==98,"host and client sharing an army");
        RtsNetwork.Change(16);Check(green.Rules==83,"shared host edit");
        Receive(false,uplink,x);RtsNetwork.Reset();
        Check(RtsNetwork.Read(builder)==0,"map change");
        Console.WriteLine("PASS 256 flag combinations, UNet frames 0/1/100/500, host, shared team, rival, permissions, updates, reset");
    }
}
