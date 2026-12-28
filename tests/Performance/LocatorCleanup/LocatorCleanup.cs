using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Brix.Game.Network;
using Brix.Transactions;
using UnityEngine.Networking;
using Signal=Brix.Game.Network.NetworkSignal<Brix.Game.AI.TaskResult>;
using Locator=Brix.Game.Network.NetworkLocator<Brix.Game.Network.NetworkSignal<Brix.Game.AI.TaskResult>>;

public static class LocatorCleanup
{
    static readonly MethodInfo Destroy=typeof(Transactor).GetMethod("OnDestroy",BindingFlags.Instance|BindingFlags.NonPublic);
    static readonly Dictionary<Transactor,Locator> Owners=(Dictionary<Transactor,Locator>)
        typeof(Locator).GetField("transactor2locator",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
    static Transactor receiver;

    static Transactor NewOwner()
    {
        return (Transactor)FormatterServices.GetUninitializedObject(typeof(Transactor));
    }

    static void Check(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }

    // Test replacement for the native GetComponent call during deserialization.
    public static Transactor Receiver(UnityEngine.GameObject go) { return receiver; }

    static void Receive(Transactor owner,int id,Signal expected)
    {
        var handle=new NetworkHandle<Signal>(null,id);
        receiver=owner;
        try {
            typeof(NetworkHandle<Signal>).GetMethod("OnAfterDeserialized",
                BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)
                .Invoke(handle,new object[]{new StreamingContext()});
            Check(ReferenceEquals(handle.Value,expected),"Signal lookup changed");
        } finally { receiver=null; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference Cycle()
    {
        var owner=NewOwner();
        var first=new Signal(owner);
        var second=new Signal(owner);
        var registry=Locator.RetrieveLocator(owner).Registry;
        Check(Owners.Count==2,"Signals on one owner must share a locator");
        Receive(owner,1,first);
        Receive(owner,2,second);
        Destroy.Invoke(owner,null);
        Destroy.Invoke(owner,null);
        Check(!Owners.ContainsKey(owner) && Owners.Count==1,"Destroyed owner still rooted");
        Check(ReferenceEquals(registry.GetObjectById(2),second),"Outstanding registry modified");
        return new WeakReference(owner);
    }

    static void LobbyEvents()
    {
        var type=typeof(UnityEngine.Networking.NetworkLobbyPlayer);
        var enable=type.GetMethod("OnEnable",BindingFlags.NonPublic|BindingFlags.Instance);
        var disable=type.GetMethod("OnDisable",BindingFlags.NonPublic|BindingFlags.Instance);
        Check(disable.IsFamily && !disable.IsVirtual,"Lobby cleanup must be protected and nonvirtual");
        var field=typeof(UnityEngine.SceneManagement.SceneManager).GetField("sceneLoaded",BindingFlags.NonPublic|BindingFlags.Static);
        var live=(Brix.Network.LobbyPlayer)FormatterServices.GetUninitializedObject(typeof(Brix.Network.LobbyPlayer));
        var other=(Brix.Network.LobbyPlayer)FormatterServices.GetUninitializedObject(typeof(Brix.Network.LobbyPlayer));
        enable.Invoke(live,null);
        var keep=(Delegate)field.GetValue(null);
        Check(keep!=null && ReferenceEquals(keep.Target,live),"Lobby subscription missing");
        for(int i=0;i<100;i++){
            enable.Invoke(other,null);
            Check(((Delegate)field.GetValue(null)).GetInvocationList().Length==2,"Second subscription missing");
            other.OnDisable();
            Check(keep.Equals(field.GetValue(null)),"Disabled player still subscribed or live player lost");
        }
        live.OnDisable();
        Check(field.GetValue(null)==null,"Scene delegates still present");
        Console.WriteLine("Lobby cleanup OK: 100 cycles, live listener preserved.");
    }

    static int transportCalls;
    public static bool Transport(int host,int id,out byte error)
    {
        Check(host==23 && id==1,"Unexpected transport disconnect");
        ++transportCalls;
        error=0;
        return true;
    }

    static void LocalObservers()
    {
        var type=typeof(NetworkConnection).Assembly.GetType("UnityEngine.Networking.ULocalConnectionToClient",true);
        var local=(NetworkConnection)Activator.CreateInstance(type,new object[]{null});
        var other=new NetworkConnection();
        // These test objects have no native transport for Dispose to contact.
        GC.SuppressFinalize(local);
        GC.SuppressFinalize(other);
        local.connectionId=0;
        other.connectionId=1;
        other.isReady=true;
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var visible=typeof(NetworkConnection).GetField("m_VisList",flags);
        var mine=(HashSet<NetworkIdentity>)visible.GetValue(local);
        var theirs=(HashSet<NetworkIdentity>)visible.GetValue(other);
        var lists=typeof(NetworkIdentity).GetField("m_Observers",flags);
        var ids=typeof(NetworkIdentity).GetField("m_ObserverConnections",flags);
        for(int i=0;i<100;i++){
            var item=(NetworkIdentity)FormatterServices.GetUninitializedObject(typeof(NetworkIdentity));
            lists.SetValue(item,new List<NetworkConnection>{local,other});
            ids.SetValue(item,new HashSet<int>{0,1});
            mine.Add(item);
            theirs.Add(item);
        }
        Check(local.hostId==-1 && other.hostId==-1,"Unexpected transport host");
        local.Disconnect();
        local.Disconnect();
        Check(mine.Count==0 && theirs.Count==100 && other.isReady,"Wrong visibility list cleared");
        foreach(var item in theirs){
            var observers=(List<NetworkConnection>)lists.GetValue(item);
            var connections=(HashSet<int>)ids.GetValue(item);
            Check(observers.Count==1 && ReferenceEquals(observers[0],other) &&
                connections.Count==1 && connections.Contains(1),"Wrong observer detached");
        }
        other.Disconnect();
        Check(theirs.Count==100 && transportCalls==0,"Nonlocal hostless disconnect changed");
        other.hostId=23;
        other.Disconnect();
        Check(theirs.Count==0 && transportCalls==1,"Remote transport or cleanup changed");
        Console.WriteLine("Local observers OK: 100 identities, repeated disconnect, other and remote branches preserved.");
    }

    static int stops;
    public static bool RemoveHost(int host)
    {
        Check(NetworkServer.objects.Count==100,"Server cleared before Stop");
        ++stops;
        return true;
    }

    static void ServerStop()
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
        var instance=typeof(NetworkServer).GetField("s_Instance",flags);
        var client=ClientScene.objects;
        client.Add(new NetworkInstanceId(500),null);
        for(int pass=0;pass<3;pass++){
            instance.SetValue(null,Activator.CreateInstance(typeof(NetworkServer),true));
            var objects=NetworkServer.objects;
            for(uint i=1;i<=100;i++)objects.Add(new NetworkInstanceId(i),null);
            if(pass==1)typeof(NetworkServer).GetField("m_DontListen",flags).SetValue(null,true);
            if(pass==2)NetworkServer.Reset();else NetworkServer.Shutdown();
            Check(objects.Count==0 && instance.GetValue(null)==null,"Stopped server retained objects");
            Check(stops==1 && client.Count==1 && ReferenceEquals(client,ClientScene.objects),"Client or stop order changed");
        }
        NetworkServer.Shutdown();
        NetworkServer.Reset();
        Check(instance.GetValue(null)==null,"Teardown created server");
        Console.WriteLine("Server cleanup OK: shutdown, no listener, reset, repeated teardown, client preserved.");
    }

    static void Main()
    {
        ServerStop();
        LocalObservers();
        LobbyEvents();
        var live=NewOwner();
        var first=new Signal(live);
        var liveLocator=Locator.RetrieveLocator(live);
        Destroy.Invoke(NewOwner(),null);
        WeakReference retired=null;
        for(int i=0;i<1000;i++) retired=Cycle();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(!retired.IsAlive,"Destroyed owner not collectible");
        Check(ReferenceEquals(Locator.RetrieveLocator(live),liveLocator),"Other owner replaced");
        Receive(live,1,first);
        Receive(live,2,new Signal(live));
        var unrelated=NetworkLocator<int>.GetOrCreateLocator<CreationTimeRegistry<int>>(live);
        Destroy.Invoke(live,null);
        Check(Owners.Count==0,"Owner count did not return to zero");
        Check(ReferenceEquals(NetworkLocator<int>.RetrieveLocator(live),unrelated),"Unrelated locator type changed");
        Console.WriteLine("Locator cleanup OK: 1000 owners, shared signals, repeated destroy, collection and live deserialization.");
    }
}
