using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// The server derives the faction from the authenticated game connection.
// Requests contain no faction or unit IDs. Never broadcast opponents' jobs.
public static class RtsNetwork {
    const short Message=24873;
    const int Limit=500;
    static float next;
    static readonly Dictionary<uint,ushort> remote=new Dictionary<uint,ushort>();
    static readonly Dictionary<int,Packet> last=new Dictionary<int,Packet>();
    static readonly Packet scratch=new Packet();

    internal sealed class Packet:MessageBase {
        internal byte value;
        internal byte option;
        internal bool edit {get{return option!=0;}}
        internal int team;
        internal int count;
        internal readonly uint[] ids=new uint[Limit];
        internal readonly ushort[] states=new ushort[Limit];
        internal float stamp;
        public override void Serialize(NetworkWriter writer) {
            writer.Write(value);
            if(edit){writer.Write(option);return;}
            writer.Write(team);
            writer.Write((ushort)count);
            for(int i=0;i<count;i++){writer.Write(ids[i]);writer.Write(states[i]);}
        }
        public override void Deserialize(NetworkReader reader){
            int size=reader.Length;
            if(reader.Position==4){
                reader.SeekZero();size=reader.ReadUInt16();
                if(reader.ReadInt16()!=Message || size>reader.Length-4)throw new FormatException();
            }else if(reader.Position!=0)throw new FormatException();
            if(size!=2 && size<7)throw new FormatException();
            value=reader.ReadByte();
            option=size==2 ? reader.ReadByte() : (byte)0;
            if(size==2 && (value>1 || (option!=1 && option!=2 && option!=16)))throw new FormatException();
            if(edit)return;
            if(!RtsMode.Valid(value))throw new FormatException();
            team=reader.ReadInt32();
            count=reader.ReadUInt16();
            if(count>Limit || size!=7+6*count || (count!=0 && (value&1)==0))throw new FormatException();
            var seen=new HashSet<uint>();
            for(int i=0;i<count;i++){
                ids[i]=reader.ReadUInt32();states[i]=reader.ReadUInt16();
                int job=states[i]&255, reason=states[i]>>8;
                if(ids[i]==0 || !seen.Add(ids[i]) || job<1 || job>RtsMode.HaulLogs ||
                   reason>(job==RtsMode.Planting ? RtsMode.NeedLogs : RtsMode.Deliver))
                    throw new FormatException();
            }
        }
        internal bool Same(Packet p){
            if(p.count!=count || p.value!=value || p.team!=team)return false;
            for(int i=0;i<count;i++)if(ids[i]!=p.ids[i] || states[i]!=p.states[i])return false;
            return true;
        }
    }

    // Two co-owners may be editing different options from the same snapshot.
    // Send only the control they changed. Resolve radius steps on the host.
    internal static int Edited(int bits,byte option,byte value){
        if(option==16){
            if((bits&2)==0)return bits;
            int range=Math.Max(1,Math.Min(12,(bits>>4)+(value==1?1:-1)));
            return (range<<4)|(bits&3);
        }
        if(option==2 && value==1 && (bits>>4)==0)bits|=4<<4;
        return value==1 ? bits|option : bits&~option;
    }
    static void Edit(Faction team,Packet packet){
        RtsMode.Apply(team,Edited(RtsMode.Rules(team),packet.option,packet.value));
        next=0;
    }
    internal static void Change(int key) {
        var f=RtsMode.Local;
        if(!f || (key!=1 && key!=2 && key!=16 && key!=-16))return;
        byte option=(byte)Math.Abs(key);
        bool on=option==16 ? key>0 : (RtsMode.Rules(f)&key)==0;
        var packet=new Packet{option=option,value=(byte)(on?1:0)};
        if(NetworkServer.active)Edit(f,packet);
        else if(ClientScene.readyConnection!=null && ClientScene.readyConnection.isReady)
            ClientScene.readyConnection.Send(Message,packet);
    }

    static void Handle(NetworkMessage msg){
        if(msg.conn==null || !msg.conn.isReady || (!NetworkServer.active && msg.conn!=ClientScene.readyConnection))return;
        var packet=new Packet();
        try{packet.Deserialize(msg.reader);}catch(Exception){return;}
        if(NetworkServer.active){
            if(!packet.edit)return;
            var user=UNetManager.instance.GetUserFromConnection(msg.conn);
            if(!user || user.connectionToClient!=msg.conn || !user.LevelReady)return;
            var f=user.faction;
            if(!f || f.NetworkIsSpectator || f.OwnerSyncList==null || !f.OwnerSyncList.Contains(user.gameObject))return;
            Edit(f,packet);
        }else{
            var f=RtsMode.Local;
            if(packet.edit || !f || packet.team!=f.ID)return;
            RtsMode.Apply(f,packet.value);
            remote.Clear();
            for(int i=0;i<packet.count;i++)remote[packet.ids[i]]=packet.states[i];
        }
    }
    public static void Listen(){
        if(!Neo.IsMultiplayer)return;
        if(NetworkServer.active){
            if(!NetworkServer.handlers.ContainsKey(Message))NetworkServer.RegisterHandler(Message,Handle);
        }else{
            var client=UNetManager.instance.LocalNetworkClient;
            if(client!=null && !client.handlers.ContainsKey(Message))client.RegisterHandler(Message,Handle);
        }
    }
    // Send even unchanged settings when a co-owner joins or reconnects.
    public static void PeerReady(){last.Clear();next=0;}
    internal static void Reset(){remote.Clear();PeerReady();}
    internal static int Read(Labor w){
        if(NetworkServer.active)return RtsMode.Status(w);
        var net=w.GetComponent<NetworkIdentity>();
        ushort status;
        return net && remote.TryGetValue(net.netId.Value,out status) ? status : 0;
    }
    internal static void Tick(){
        float now=Time.realtimeSinceStartup;
        if(now<next || !NetworkServer.active || !Neo.IsMultiplayer)return;
        next=now+.5f;
        var factions=Faction.GetAllFactions();
        if(factions==null)return;
        foreach(var f in factions){
            if(!f || f.NetworkIsSpectator || f.OwnerSyncList==null || f.OwnerSyncList.Count==0)continue;
            Packet previous;
            if(!last.TryGetValue(f.ID,out previous))last[f.ID]=previous=new Packet{stamp=-100};
            scratch.value=(byte)RtsMode.Rules(f);
            scratch.team=f.ID;
            scratch.count=0;
            if((scratch.value&1)!=0){
                var all=UnitBars.Units;
                for(int i=0;i<all.Count && scratch.count<Limit;i++){
                    var hp=all[i] as BricktronDamageReceiver;
                    if(!hp || !hp.isActiveAndEnabled || hp.CurrentHP<=0 || hp.netId.Value==0)continue;
                    var w=hp.GetComponent<Labor>();
                    if(!w || !w.affiliation || w.affiliation.faction!=f)continue;
                    ushort status=RtsMode.Status(w);
                    if(status==0)continue;
                    scratch.ids[scratch.count]=hp.netId.Value;
                    scratch.states[scratch.count++]=status;
                }
            }
            // Refresh even unchanged teams for late joins and respawns.
            if(now-previous.stamp<4f && previous.Same(scratch))continue;
            previous.value=scratch.value;previous.team=scratch.team;previous.count=scratch.count;previous.stamp=now;
            Array.Copy(scratch.ids,previous.ids,scratch.count);Array.Copy(scratch.states,previous.states,scratch.count);
            foreach(var owner in f.OwnerSyncList){
                var u=owner ? owner.GetComponent<User>() : null;
                if(u && u!=User.LocalUser && u.faction==f && u.LevelReady && u.connectionToClient!=null && u.connectionToClient.isReady)
                    u.connectionToClient.Send(Message,previous);
            }
        }
    }
}
