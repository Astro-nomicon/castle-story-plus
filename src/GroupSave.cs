using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Network;
using UnityEngine;
using UnityEngine.Networking;

// Each worker has a compact list of player=mask entries. Bit 0 is key 0.
// The optional field is injected into the game's existing Labor JSON contract.
// Reading/writing it only on assignment and load keeps save threads out of Unity.
public static class GroupSave {
    const short Message=24872;
    const int MaxMembers=500;
    static readonly FieldInfo field=typeof(Labor).GetField("CSP_Groups",BindingFlags.NonPublic|BindingFlags.Instance);

    static string Owner(User user) {
        if(!Neo.IsMultiplayer) return "solo";
        // Use the host's lobby entry, never an identity from a group command.
        var lobby=UNetManager.instance.LobbyPlayerList;
        string identity=null;
        foreach(var player in lobby) {
            if(!player || player.connectionToClient!=user.connectionToClient) continue;
            // LAN allows duplicate (and truncated) names in a shared faction.
            identity=player.Network_steamID!=0 ? "steam:"+player.Network_steamID :
                "lan:"+player.slot+":"+user.factionNumber+":"+user.ScreenName;
            break;
        }
        if(identity==null) identity="direct:"+(user.connectionToClient==null ? -1 :
            user.connectionToClient.connectionId)+":"+user.factionNumber+":"+user.ScreenName;
        using(var sha=System.Security.Cryptography.SHA256.Create()) {
            var hash=sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity));
            return BitConverter.ToString(hash,0,12).Replace("-","");
        }
    }

    internal static int Read(string data,string owner) {
        if(String.IsNullOrEmpty(data) || data.Length>4096) return 0;
        int start=data.IndexOf("|"+owner+"=",StringComparison.Ordinal);
        if(start<0) return 0;
        start+=owner.Length+2;
        int end=data.IndexOf('|',start);
        if(end<0) end=data.Length;
        int mask;
        if(end-start!=3 || !Int32.TryParse(data.Substring(start,3),NumberStyles.AllowHexSpecifier,
           CultureInfo.InvariantCulture,out mask) || mask>1023) return 0;
        return mask;
    }

    internal static string Write(string data,string owner,int mask) {
        if(data==null || data.Length>4096) data="";
        int start=data.IndexOf("|"+owner+"=",StringComparison.Ordinal);
        if(start>=0) {
            int end=data.IndexOf('|',start+1);
            data=end<0 ? data.Substring(0,start) : data.Remove(start,end-start);
        }
        if(mask>0 && mask<=1023) data+="|"+owner+"="+mask.ToString("X3",CultureInfo.InvariantCulture);
        return data.Length==0 ? null : data;
    }

    static Labor Owned(BricktronDamageReceiver hp,User user) {
        if(!hp || hp.CurrentHP<=0 || hp.netId.Value==0) return null;
        var worker=hp.GetComponent<Labor>();
        return worker && worker.affiliation && worker.affiliation.faction &&
            worker.affiliation.faction.OwnerSyncList.Contains(user.gameObject) ? worker : null;
    }

    // Both directions use reliable channel 0. Clients send just one edited
    // group. Only the owner receives the complete snapshot on level ready.
    internal sealed class Packet : MessageBase {
        internal const byte Snapshot=10;
        internal byte digit;
        internal readonly List<uint> ids=new List<uint>();
        internal readonly List<ushort> masks=new List<ushort>();
        public override void Serialize(NetworkWriter writer) {
            writer.Write(digit);
            writer.Write((ushort)ids.Count);
            for(int i=0;i<ids.Count;i++) {
                writer.Write(ids[i]);
                if(digit==Snapshot) writer.Write(masks[i]);
            }
        }
        public override void Deserialize(NetworkReader reader) {
            int size=reader.Length;
            // HandleReader passes the exact body. HandleFragment passes the
            // whole reusable array after reading its length and message ID.
            if(reader.Position==4) {
                reader.SeekZero();
                size=reader.ReadUInt16();
                if(reader.ReadInt16()!=Message || size>reader.Length-4) throw new FormatException();
            } else if(reader.Position!=0) throw new FormatException();
            if(size<3) throw new FormatException();
            digit=reader.ReadByte();
            int count=reader.ReadUInt16();
            if(digit>Snapshot || count>MaxMembers || count==0 ||
               size!=3+count*(digit==Snapshot ? 6 : 4)) throw new FormatException();
            for(int i=0;i<count;i++) {
                uint id=reader.ReadUInt32();
                if(id==0 || ids.Contains(id)) throw new FormatException();
                ids.Add(id);
                if(digit!=Snapshot) continue;
                ushort mask=reader.ReadUInt16();
                if(mask==0 || mask>1023) throw new FormatException();
                masks.Add(mask);
            }
        }
    }

    public static void Listen() {
        if(!Neo.IsMultiplayer) return;
        NetworkMessageDelegate existing;
        if(NetworkServer.active) {
            if(!NetworkServer.handlers.TryGetValue(Message,out existing))
                NetworkServer.RegisterHandler(Message,ReceiveEdit);
            else if(existing!=ReceiveEdit) Debug.LogWarning("[Plus] Group server message conflict");
        } else {
            var client=UNetManager.instance.LocalNetworkClient;
            if(client==null) return;
            if(!client.handlers.TryGetValue(Message,out existing))
                client.RegisterHandler(Message,ReceiveSnapshot);
            else if(existing!=ReceiveSnapshot) Debug.LogWarning("[Plus] Group client message conflict");
        }
    }

    public static void Ready(User user) {
        if(!NetworkServer.active || !user) return;
        try {
            string key=Owner(user);
            var packet=new Packet{digit=Packet.Snapshot};
            // Start order can differ between a map load and a fresh game.
            foreach(var hp in UnityEngine.Object.FindObjectsOfType<BricktronDamageReceiver>()) {
                var worker=Owned(hp,user);
                if(!worker) continue;
                int mask=Read((string)field.GetValue(worker),key);
                if(mask==0) continue;
                packet.ids.Add(hp.netId.Value);
                packet.masks.Add((ushort)mask);
            }
            if(packet.ids.Count==0) return;
            if(user==User.LocalUser) BricktronGroups.Restore(packet);
            else if(user.connectionToClient!=null) user.connectionToClient.Send(Message,packet);
        } catch(Exception e) { Debug.LogWarning("[Plus] Group restore failed: "+e); }
    }

    static Packet Decode(NetworkMessage msg) {
        if(msg.conn==null || !msg.conn.isReady) return null;
        var packet=new Packet();
        try { packet.Deserialize(msg.reader); }
        catch(Exception) { return null; }
        return packet;
    }
    static void ReceiveSnapshot(NetworkMessage msg) {
        if(NetworkServer.active || msg.conn!=ClientScene.readyConnection) return;
        var packet=Decode(msg);
        if(packet!=null && packet.digit==Packet.Snapshot) BricktronGroups.Restore(packet);
    }
    static void ReceiveEdit(NetworkMessage msg) {
        if(!NetworkServer.active) return;
        var packet=Decode(msg);
        if(packet==null || packet.digit>=Packet.Snapshot) return;
        var user=UNetManager.instance.GetUserFromConnection(msg.conn);
        if(!user || user.connectionToClient!=msg.conn || !user.LevelReady) return;
        Commit(user,packet.digit,packet.ids);
    }

    internal static void Changed(int digit,List<uint> ids) {
        if(NetworkServer.active) Commit(User.LocalUser,digit,ids);
        else if(ClientScene.readyConnection!=null && ids.Count<=MaxMembers) {
            var packet=new Packet{digit=(byte)digit};
            packet.ids.AddRange(ids);
            ClientScene.readyConnection.Send(Message,packet);
        }
    }
    static void Commit(User user,int digit,List<uint> ids) {
        if(!user || digit<0 || digit>9 || ids.Count==0 || ids.Count>MaxMembers) return;
        var all=UnitBars.Units;
        // An assignment can arrive after the last selected unit died. Treat
        // a wholly stale or foreign selection just like an empty selection.
        int first=0;
        for(;first<all.Count;first++) {
            var hp=all[first] as BricktronDamageReceiver;
            if(hp && ids.Contains(hp.netId.Value) && Owned(hp,user)) break;
        }
        if(first==all.Count) return;
        int bit=1<<digit;
        string key=Owner(user);
        for(int i=0;i<all.Count;i++) {
            var hp=all[i] as BricktronDamageReceiver;
            var worker=Owned(hp,user);
            if(!worker) continue;
            string data=(string)field.GetValue(worker);
            int before=Read(data,key);
            int after=ids.Contains(hp.netId.Value) ? before|bit : before&~bit;
            if(before!=after) field.SetValue(worker,Write(data,key,after));
        }
    }
}
