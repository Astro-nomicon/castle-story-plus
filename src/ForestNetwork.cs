using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Game;
using Brix.Legacy;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// One-way, reliable channel 0. Only the host advances the clock. The
// game already replicates orders, woodcutters, falling trees and stumps.
public sealed class ForestNetwork
{
    const short Message=24874;
    const int Limit=192;
    const byte Start=1, End=2, Order=4, Mature=8, Removed=9;
    internal const byte Reset=0, Sown=1, Uprooted=2, ResetSown=3;
    internal sealed class Packet:MessageBase
    {
        internal int count;
        internal byte flags;
        internal uint order;
        internal readonly int[] keys=new int[Limit];
        internal readonly byte[] stages=new byte[Limit];
        public override void Serialize(NetworkWriter writer)
        {
            writer.Write(flags);
            writer.Write((byte)count);
            if(flags==Order)writer.Write(order);
            for(int i=0;i<count;i++){writer.Write(keys[i]);writer.Write(stages[i]);}
        }
        public override void Deserialize(NetworkReader reader)
        {
            int size=reader.Length;
            if(reader.Position==4){
                reader.SeekZero();
                size=reader.ReadUInt16();
                if(reader.ReadInt16()!=Message || size>reader.Length-4)throw new FormatException();
            }else if(reader.Position!=0)throw new FormatException();
            if(size<2)throw new FormatException();
            flags=reader.ReadByte();
            count=reader.ReadByte();
            bool plan=flags==Order;
            if(flags>Order || (count==0 && flags!=3) || count>Limit || size!=(plan?6:2)+5*count)
                throw new FormatException();
            order=plan?reader.ReadUInt32():0;
            if(plan && order==0)throw new FormatException();
            for(int i=0;i<count;i++){
                keys[i]=reader.ReadInt32();
                stages[i]=reader.ReadByte();
                if(plan && (stages[i]==Reset || stages[i]==ResetSown) && keys[i]==0)continue;
                if(!ForestGrowth.ValidKey(keys[i]) || (plan ? stages[i]<Sown || stages[i]>Uprooted : stages[i]>Removed))
                    throw new FormatException();
            }
        }
    }

    // Keep only the latest transition for each root, even if a large initial
    // snapshot is still draining. Never dequeue an unsent reliable frame.
    internal sealed class Peer
    {
        struct Site {internal uint order; internal int key; internal byte action;}
        internal User user;
        internal NetworkConnection connection;
        readonly Queue<int> queue=new Queue<int>();
        readonly HashSet<int> pending=new HashSet<int>();
        readonly Queue<Site> sites=new Queue<Site>();
        bool first=true,snapshot=true;
        internal void Schedule(int key){if(pending.Add(key))queue.Enqueue(key);}
        // Per-order history is private to the faction. Unlike tree sizes,
        // reclaim, sow and reset are events and must retain their order.
        internal void ScheduleSite(uint order,int key,byte action)
        {
            sites.Enqueue(new Site{order=order,key=key,action=action});
        }
        internal void FlushSites(Packet packet)
        {
            if(first || sites.Count==0)return;
            packet.flags=Order;
            packet.order=sites.Peek().order;
            packet.count=0;
            foreach(var site in sites){
                if(packet.order!=site.order || packet.count==Limit)break;
                packet.keys[packet.count]=site.key;
                packet.stages[packet.count++]=site.action;
            }
            if(!connection.Send(Message,packet))return;
            for(int i=0;i<packet.count;i++)sites.Dequeue();
        }
        internal void Flush(Packet packet,Dictionary<int,byte> states)
        {
            if(!first && queue.Count==0)return;
            packet.count=0;
            foreach(int key in queue){
                byte stage;
                packet.keys[packet.count]=key;
                packet.stages[packet.count++]=states.TryGetValue(key,out stage)?stage:Removed;
                if(packet.count==Limit)break;
            }
            bool last=snapshot && packet.count==queue.Count;
            packet.flags=(byte)((first?Start:0)|(last?End:0));
            if(!connection.Send(Message,packet))return;
            first=false;
            if(last)snapshot=false;
            for(int n=0;n<packet.count;n++)pending.Remove(queue.Dequeue());
        }
    }
    readonly Dictionary<int,byte> states=new Dictionary<int,byte>();
    readonly List<Peer> peers=new List<Peer>();
    readonly Packet frame=new Packet();
    HashSet<int> unseen;
    bool receiving;

    public static void Listen()
    {
        if(!Neo.IsMultiplayer || NetworkServer.active)return;
        var client=UNetManager.instance.LocalNetworkClient;
        if(client==null)return;
        NetworkMessageDelegate existing;
        if(!client.handlers.TryGetValue(Message,out existing))client.RegisterHandler(Message,Receive);
        else if(existing!=Receive)Debug.LogWarning("[Plus] Forest message conflict");
    }
    public static void Ready(User user)
    {
        if(!NetworkServer.active || !Neo.IsMultiplayer || !user || user==User.LocalUser ||
           user.connectionToClient==null)return;
        var map=ForestGrowth.ForMap();
        if(!map)return;
        var sync=map.sync;
        var peer=new Peer{user=user,connection=user.connectionToClient};
        for(int i=sync.peers.Count-1;i>=0;i--)
            if(sync.peers[i].connection==peer.connection || sync.peers[i].user==user)sync.peers.RemoveAt(i);
        foreach(int key in sync.states.Keys)peer.Schedule(key);
        ForestZone.Snapshot(peer);
        sync.peers.Add(peer);
    }
    internal static void SiteChanged(ForestZone zone,XYZ p,byte action)
    {
        if(!NetworkServer.active || !Neo.IsMultiplayer)return;
        var map=ForestGrowth.ForMap();
        if(!map)return;
        foreach(var peer in map.sync.peers)
            if(peer.user && zone.SharedWith(peer.user))peer.ScheduleSite(zone.Id,action==ResetSown ? 0 : p.ToScalaire(),action);
    }
    internal void SendPending()
    {
        for(int i=peers.Count-1;i>=0;i--){
            var peer=peers[i];
            if(!peer.user || peer.user.connectionToClient!=peer.connection ||
               !peer.connection.isReady || !peer.user.LevelReady){peers.RemoveAt(i);continue;}
            peer.Flush(frame,states);
            peer.FlushSites(frame);
        }
    }
    internal void Change(XYZ p,int stage)
    {
        if(!Neo.IsMultiplayer || !NetworkServer.active)return;
        int key=p.ToScalaire();
        states[key]=(byte)stage;
        foreach(var peer in peers)peer.Schedule(key);
    }
    internal void Forget(XYZ p)
    {
        if(states.Count==0)return;
        int key=p.ToScalaire();
        if(states.Remove(key) && NetworkServer.active)
            foreach(var peer in peers)peer.Schedule(key);
    }
    internal bool Young(XYZ p)
    {
        byte stage;
        return receiving && states.TryGetValue(p.ToScalaire(),out stage) && stage<Mature;
    }
    internal void Clear()
    {
        peers.Clear();
        states.Clear();
        unseen=null;
        receiving=false;
    }

    static void Receive(NetworkMessage message)
    {
        if(NetworkServer.active || !Neo.IsMultiplayer || message.channelId!=0 ||
           message.conn==null || !message.conn.isReady || message.conn!=ClientScene.readyConnection ||
           !TreeRegistry.Instance)return;
        var map=ForestGrowth.ForMap();
        var sync=map.sync;
        try{sync.frame.Deserialize(message.reader);}
        catch(FormatException){return;}
        sync.Apply(map);
    }
    void Apply(ForestGrowth map)
    {
        if(frame.flags==Order){
            if(receiving)ForestZone.Receive(frame);
            return;
        }
        if((frame.flags&Start)!=0){
            unseen=new HashSet<int>(states.Keys);
            receiving=true;
        }
        if(!receiving)return;
        for(int i=0;i<frame.count;i++){
            int key=frame.keys[i];
            if(unseen!=null)unseen.Remove(key);
            Display(map,key,frame.stages[i]);
        }
        if((frame.flags&End)!=0 && unseen!=null){
            foreach(int key in unseen)Display(map,key,Removed);
            unseen=null;
        }
    }
    static int Info(int key,byte stage)
    {
        return (ForestGrowth.NativeSize(stage)<<4)|TreeRegistry.GetPseudoRandomArbreInfo(key);
    }
    void Display(ForestGrowth map,int key,byte stage)
    {
        var p=XYZ.FromScalaire(key);
        var trees=TreeRegistry.Instance;
        int actual=trees.GetTree(p);
        byte before;
        bool known=states.TryGetValue(key,out before);
        if(stage==Removed || stage<4){
            // A vanilla cut may already have removed the trunk. Never
            // delete an unrelated tree because it is absent from a snapshot.
            if(known && before>=4 && actual==Info(key,before))trees.Remove(p);
            if(stage==Removed){
                states.Remove(key);
                map.seedlings.Remove(p);
                return;
            }
            map.seedlings.Set(p,stage);
        }else{
            map.seedlings.Remove(p);
            int data=Info(key,stage);
            if(actual==0)trees.Add(p,data);
            else if(actual!=data)trees.ModifyTree(p,data);
        }
        states[key]=stage;
    }
}
