using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Game;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// Only scene, clock, transport and display are simulated. Compile the actual
// PingNetwork.cs and pass each frame to the handler registered by Listen.
namespace UnityEngine {
    class Object {public static implicit operator bool(Object o){return o!=null;}}
    static class Time {public static float realtimeSinceStartup;}
}
namespace Brix.Engine { static class Neo {public static bool IsMultiplayer=true;} }
namespace Brix.Game {
    class User:UnityEngine.Object {
        public static User LocalUser;
        public NetworkInstanceId netId;
        public Faction faction;
        public bool LevelReady=true;
        public NetworkConnection connectionToClient=new NetworkConnection();
        public NetworkConnection uplink=new NetworkConnection();
        public NetworkClient client=new NetworkClient();
        public readonly List<User> seen=new List<User>();
    }
    class Faction:UnityEngine.Object {
        public bool NetworkIsSpectator;
        public Faction ally;
        public HashSet<User> OwnerSyncList=new HashSet<User>();
        public bool IsMemberOfFaction(User user){return OwnerSyncList.Contains(user);}
    }
    static class Affiliation {public static bool IsAllied(Faction a,Faction b){return a.ally==b;}}
}
namespace Brix.Network {
    class UNetManager:UnityEngine.Object {
        public static UNetManager instance=new UNetManager();
        public NetworkClient LocalNetworkClient;
        public List<User> UserList=new List<User>();
    }
}
// TRANSPORT
static class MapPings {
    public static void Show(User source,Vector3 point){
        Session.Check(point.Equals(Session.Point),"world position");
        User.LocalUser.seen.Add(source);
    }
}
static class Session {
    public const short Type=24875;
    public static readonly Vector3 Point=new Vector3(515.25f,140.5f,505);
    static readonly List<User> users=UNetManager.instance.UserList;
    static readonly Faction blue=new Faction(),gold=new Faction();
    static readonly User host=Add(blue),a=Add(blue),b=Add(blue),ally=Add(gold),
        rival=Add(new Faction()),spectator=Add(new Faction{NetworkIsSpectator=true});
    public static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static User Add(Faction team){
        var u=new User{netId=new NetworkInstanceId((uint)users.Count+1),faction=team};
        users.Add(u);team.OwnerSyncList.Add(u);
        return u;
    }
    static void Current(User local){
        NetworkServer.active=local==host;
        User.LocalUser=local;
        ClientScene.readyConnection=local==host?null:local.uplink;
        UNetManager.instance.LocalNetworkClient=local.client;
        PingNetwork.Listen();PingNetwork.Listen();
    }
    static void Deliver(User local,NetworkConnection source,byte[] body){
        Current(local);
        var handlers=local==host?NetworkServer.handlers:local.client.handlers;
        handlers[Type](new NetworkMessage{conn=source,reader=new NetworkReader(body)});
    }
    static byte[] Request(User from){
        Current(from);
        PingNetwork.Send(Point);PingNetwork.Send(Point);
        Check(from.seen.Count==0 && from.uplink.outgoing.Count==1,"client echo or throttle");
        return from.uplink.outgoing.Dequeue();
    }
    static void Expect(User sender,params User[] targets){
        foreach(var u in users){
            int n=Array.IndexOf(targets,u)<0?0:1;
            var frames=u.connectionToClient.outgoing;
            Check(frames.Count==(u==host?0:n),"unexpected routing to "+u.netId.Value);
            if(frames.Count!=0)Deliver(u,u.uplink,frames.Dequeue());
            Check(u.seen.Count==n && (n==0 || u.seen[0]==sender),"display at "+u.netId.Value);
            u.seen.Clear();
        }
    }
    static void Main(){
        blue.ally=gold;gold.ally=blue;
        Current(host);PingNetwork.Send(Point);
        var reply=a.connectionToClient.outgoing.Peek();
        Expect(host,host,a,b,ally);
        // All endpoints share a test clock. Space separate local Send calls.
        Time.realtimeSinceStartup++;
        var request=Request(a);
        Deliver(host,a.connectionToClient,request);
        Deliver(host,a.connectionToClient,request);
        Expect(a,host,a,b,ally);
        Time.realtimeSinceStartup++;
        Deliver(host,b.connectionToClient,Request(b));
        Expect(b,host,a,b,ally);
        Time.realtimeSinceStartup++;
        Deliver(host,ally.connectionToClient,Request(ally));
        Expect(ally,host,a,b,ally);
        Console.WriteLine("PASS host, shared faction, allied sender, private routing and single echo");

        Time.realtimeSinceStartup++;
        Deliver(host,a.connectionToClient,reply);
        Deliver(host,new NetworkConnection(),request);
        Deliver(b,b.uplink,request);
        Deliver(b,a.uplink,reply);
        Deliver(rival,rival.uplink,reply);
        Deliver(spectator,spectator.uplink,reply);
        a.LevelReady=false;Deliver(host,a.connectionToClient,request);a.LevelReady=true;
        b.uplink.isReady=false;Deliver(b,b.uplink,reply);b.uplink.isReady=true;
        Expect(null);

        b.LevelReady=false;
        Deliver(host,a.connectionToClient,Request(a));
        Expect(a,host,a,ally);
        // LevelReady is server-only. Clients don't have this flag even when
        // the connection has started receiving events.
        host.LevelReady=false;
        Deliver(b,b.uplink,reply);
        Check(b.seen.Count==1 && b.seen[0]==host,"client requires server-only flag");
        b.seen.Clear();
        host.LevelReady=true;
        b.LevelReady=true;
        var stale=b.uplink;
        b.client=new NetworkClient();b.uplink=new NetworkConnection();
        Deliver(b,stale,reply);
        Expect(null);
        // Delay a frame across an alliance change. The client must re-check.
        blue.ally=gold.ally=null;
        Deliver(ally,ally.uplink,reply);
        Expect(null);
        // Same user ID and same instant as the previous Send and Relay.
        // Both client and server cooldowns must have been cleared.
        PingNetwork.Reset();
        Deliver(host,a.connectionToClient,Request(a));
        Expect(a,host,a,b);
        Console.WriteLine("PASS directions, stale connection, readiness, revoked alliance, reconnect and reset");
    }
}
