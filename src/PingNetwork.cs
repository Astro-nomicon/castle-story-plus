using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Game;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// A point is a transient event. No target, unit ID, history or save data.
public static class PingNetwork
{
    const short Message=24875;
    const float Interval=.8f;
    static readonly Dictionary<uint,float> allowed=new Dictionary<uint,float>();
    static float nextRequest;

    internal static bool Valid(Vector3 p)
    {
        const int limit=Brix.Engine.Abstract.Voxel.PG;
        return p.x>=0 && p.x<limit && p.y>=0 && p.y<limit && p.z>=0 && p.z<limit;
    }

    internal sealed class Packet:MessageBase
    {
        internal Vector3 point;
        internal uint sender;
        public override void Serialize(NetworkWriter writer)
        {
            writer.Write(point);
            if(sender!=0)writer.Write(sender);
        }
        public override void Deserialize(NetworkReader reader)
        {
            int size=reader.Length;
            if(reader.Position==4){
                reader.SeekZero();
                size=reader.ReadUInt16();
                if(reader.ReadInt16()!=Message || size>reader.Length-4)throw new FormatException();
            }else if(reader.Position!=0)throw new FormatException();
            if(size!=12 && size!=16)throw new FormatException();
            point=reader.ReadVector3();
            sender=size==16 ? reader.ReadUInt32() : 0;
            if(!Valid(point) || (size==16 && sender==0))throw new FormatException();
        }
    }

    public static void Listen()
    {
        if(!Neo.IsMultiplayer)return;
        if(NetworkServer.active){
            if(!NetworkServer.handlers.ContainsKey(Message))NetworkServer.RegisterHandler(Message,Receive);
        }else{
            var client=UNetManager.instance.LocalNetworkClient;
            if(client!=null && !client.handlers.ContainsKey(Message))client.RegisterHandler(Message,Receive);
        }
    }
    internal static void Reset(){allowed.Clear();nextRequest=0;}

    internal static bool Allies(Faction from,Faction to)
    {
        return from && to && !from.NetworkIsSpectator && !to.NetworkIsSpectator &&
            (from==to || Affiliation.IsAllied(from,to));
    }

    // LevelReady and membership are authoritative on the server only.
    static bool Ready(User user)
    {
        if(!user || !user.LevelReady || user.netId.Value==0)return false;
        var faction=user.faction;
        return faction && !faction.NetworkIsSpectator && faction.OwnerSyncList!=null &&
            faction.IsMemberOfFaction(user);
    }
    static void Relay(User source,Packet packet)
    {
        if(!Ready(source) || packet.sender!=0)return;
        uint id=source.netId.Value;
        float now=Time.realtimeSinceStartup, next;
        if(allowed.TryGetValue(id,out next) && now<next)return;
        allowed[id]=now+Interval;
        packet.sender=id;
        var local=User.LocalUser;
        if(Ready(local) && Allies(source.faction,local.faction))MapPings.Show(source,packet.point);
        foreach(var user in UNetManager.instance.UserList){
            if(user==local || !Ready(user) || !Allies(source.faction,user.faction))continue;
            var connection=user.connectionToClient;
            if(connection!=null && connection.isReady)connection.Send(Message,packet);
        }
    }

    static void Receive(NetworkMessage msg)
    {
        bool server=NetworkServer.active;
        if(!Neo.IsMultiplayer || !UNetManager.instance || msg.conn==null || !msg.conn.isReady ||
           (!server && msg.conn!=ClientScene.readyConnection))return;
        var packet=new Packet();
        try{packet.Deserialize(msg.reader);}catch(FormatException){return;}
        if(server!=(packet.sender==0))return;
        foreach(var user in UNetManager.instance.UserList){
            if(!user)continue;
            if(server){
                if(user.connectionToClient!=msg.conn)continue;
                Relay(user,packet);
            }else{
                if(user.netId.Value!=packet.sender)continue;
                var local=User.LocalUser;
                if(local && Allies(user.faction,local.faction))MapPings.Show(user,packet.point);
            }
            return;
        }
    }

    internal static void Send(Vector3 point)
    {
        var user=User.LocalUser;
        float now=Time.realtimeSinceStartup;
        if(!user || !user.faction || user.faction.NetworkIsSpectator || !Valid(point) || now<nextRequest)return;
        nextRequest=now+Interval;
        if(!Neo.IsMultiplayer){MapPings.Show(user,point);return;}
        var packet=new Packet{point=point};
        if(NetworkServer.active)Relay(user,packet);
        else if(ClientScene.readyConnection!=null && ClientScene.readyConnection.isReady)
            ClientScene.readyConnection.Send(Message,packet);
    }
}
