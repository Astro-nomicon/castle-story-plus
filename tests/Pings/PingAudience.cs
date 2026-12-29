using System;
using System.Collections.Generic;
using System.Reflection;
using Brix.Engine;
using Brix.Game;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// Synchronous, isolated Sandbox only. The temporary root never becomes active:
// no Start, faction registration, on-map users or network spawns.
internal static class PingAudience
{
    const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Static;
    const BindingFlags Instance=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly Type Net=typeof(PingNetwork),Packet=Net.GetNestedType("Packet",BindingFlags.NonPublic);
    static readonly MethodInfo Ready=Net.GetMethod("Ready",Static);
    static readonly FieldInfo Sender=Packet.GetField("sender",Instance);

    sealed class Capture:NetworkConnection
    {
        public readonly List<uint> ids=new List<uint>();
        public override bool Send(short type,MessageBase packet)
        {
            Require(type==24875,"unexpected message");
            ids.Add((uint)Sender.GetValue(packet));
            return true;
        }
    }

    static void Require(bool ok,string reason)
    {
        if(!ok)throw new Exception("Ping audience: "+reason);
    }
    static GameObject Child(GameObject root)
    {
        var go=new GameObject("Ping test");
        go.transform.SetParent(root.transform,false);
        return go;
    }
    static Faction Team(GameObject root,Faction home,Affiliation.Relation relation)
    {
        var f=Child(root).AddComponent<Faction>();
        home.AffiliationMap[f]=f.AffiliationMap[home]=relation;
        return f;
    }
    static User Player(GameObject root,Faction team,uint id,bool member)
    {
        var go=Child(root);
        var net=go.AddComponent<NetworkIdentity>();
        var user=go.AddComponent<User>();
        typeof(NetworkIdentity).GetField("m_NetId",Instance).SetValue(net,new NetworkInstanceId(id));
        typeof(NetworkIdentity).GetField("m_ConnectionToClient",Instance).SetValue(net,new Capture{isReady=true});
        typeof(User).GetField("_screenName",Instance).SetValue(user,"Sender "+id);
        user.DefaultAlliedFactionGO=team.gameObject;
        user.LevelReady=true;
        if(member)typeof(SyncList<GameObject>).GetMethod("AddInternal",Instance)
            .Invoke(team.OwnerSyncList,new object[]{go});
        return user;
    }
    static bool IsReady(User user){return (bool)Ready.Invoke(null,new object[]{user});}
    static void Send(NetworkConnection connection,uint claimed,float x=518)
    {
        var writer=new NetworkWriter();
        writer.Write(new Vector3(x,144,433));
        if(claimed!=0)writer.Write(claimed);
        NetworkServer.handlers[24875](new NetworkMessage{conn=connection,reader=new NetworkReader(writer.ToArray())});
    }
    // Verify the visible host HUD, including immediate loss of access when
    // a player changes sides. No frame is yielded with synthetic users.
    static void CheckLabels(int count)
    {
        var view=UnityEngine.Object.FindObjectOfType<MapPings>();
        typeof(MapPings).GetMethod("LateUpdate",Instance).Invoke(view,null);
        var names=new HashSet<string>();
        foreach(var icon in UnityEngine.Object.FindObjectsOfType<PingIcon>()){
            var label=icon.GetComponentInChildren<UnityEngine.UI.Text>();
            if(label && label.text.StartsWith("Sender "))Require(names.Add(label.text),"duplicate marker");
        }
        Require(names.Count==count,"visible markers "+names.Count+" expected "+count);
        for(int i=1;i<=count;i++)Require(names.Contains("Sender "+i),"missing sender "+i);
    }
    public static void Check()
    {
        var manager=UNetManager.instance;
        Require(manager && !Neo.IsMultiplayer && NetworkServer.active && !NetworkServer.handlers.ContainsKey(24875),
            "requires isolated sandbox");
        var original=manager.UserList;
        var local=User.LocalUser;
        var limits=(Dictionary<uint,float>)Net.GetField("allowed",Static).GetValue(null);
        var saved=new Dictionary<uint,float>(limits);
        var next=Net.GetField("nextRequest",Static);
        var savedRequest=next.GetValue(null);
        var root=new GameObject("Ping audience test");
        root.SetActive(false);
        try{
            var home=Child(root).AddComponent<Faction>();
            var ally=Team(root,home,Affiliation.Relation.Allied);
            var neutral=Team(root,home,Affiliation.Relation.Neutral);
            var enemy=Team(root,home,Affiliation.Relation.Enemy);
            var spectator=Team(root,home,Affiliation.Relation.Allied);
            spectator.IsSpectator=true;
            var allies=(Func<Faction,Faction,bool>)Delegate.CreateDelegate(
                typeof(Func<Faction,Faction,bool>),Net.GetMethod("Allies",Static));
            Require(allies(home,home) && allies(home,ally) && allies(ally,home),"shared and allied");
            Require(!allies(home,enemy) && !allies(home,neutral) && !allies(null,home),"enemy and neutral");
            Require(!allies(home,spectator) && !allies(spectator,home) && !allies(spectator,spectator),"spectator");
            var users=new List<User>();
            foreach(var team in new[]{home,home,ally,neutral,enemy,spectator,home,home,home})
                users.Add(Player(root,team,(uint)users.Count+1,users.Count!=6));
            users[7].LevelReady=false;
            users[8].connectionToClient.isReady=false;
            users.Add(Player(root,home,0,true));
            Require(IsReady(users[0]) && !IsReady(users[5]) && !IsReady(users[6]) &&
                !IsReady(users[7]) && !IsReady(users[9]),"server readiness");
            manager.UserList=users;
            User.LocalUser=users[5]; // No local UI or sound during the relay test.
            limits.Clear();
            Neo.multiplayer=true;
            PingNetwork.Listen();
            PingNetwork.Listen();
            Send(users[5].connectionToClient,0);Send(users[6].connectionToClient,0);
            Send(users[0].connectionToClient,99);Send(new Capture{isReady=true},0);
            Require(limits.Count==0,"invalid source or forged sender");
            Send(users[0].connectionToClient,0);Send(users[0].connectionToClient,0);Send(users[1].connectionToClient,0);
            Require(limits.Count==2,"per-user limit");
            limits[1]=Time.realtimeSinceStartup-1;
            Send(users[0].connectionToClient,0);
            for(int i=0;i<users.Count;i++){
                var ids=((Capture)users[i].connectionToClient).ids;
                Require(i<3 ? ids.Count==3 && ids[0]==1 && ids[1]==2 && ids[2]==1 : ids.Count==0,
                    "recipient "+i+" count "+ids.Count);
            }
            User.LocalUser=users[0];
            limits.Clear();
            next.SetValue(null,0f);
            Net.GetMethod("Send",Static).Invoke(null,new object[]{new Vector3(608,144,435)});
            Require(((Capture)users[0].connectionToClient).ids.Count==3 &&
                ((Capture)users[1].connectionToClient).ids.Count==4,"host echo or missing teammate");
            Send(users[1].connectionToClient,0,604);
            Send(users[2].connectionToClient,0,612);
            Send(users[4].connectionToClient,0,610);
            CheckLabels(3);
            ally.AffiliationMap[home]=Affiliation.Relation.Enemy;
            CheckLabels(2);
            User.LocalUser=users[5];
            CheckLabels(0);
            Debug.Log("[Pings] Host HUD, two teammates, no enemy, alliance change and spectator cleanup OK");
        }finally{
            Neo.multiplayer=false;
            NetworkServer.UnregisterHandler(24875);
            User.LocalUser=local;
            manager.UserList=original;
            next.SetValue(null,savedRequest);
            limits.Clear();
            foreach(var pair in saved)limits.Add(pair.Key,pair.Value);
            UnityEngine.Object.DestroyImmediate(root);
        }
        Debug.Log("[Pings] Audience, ownership, 10 recipients, forged sender and per-user limit OK");
    }
}
