using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;

// In the disposable Unity player only. Check transport separately from
// GroupSession's scene and permissions test. No Steam account or public host.
sealed class Loopback {
    const short Group=24872, Order=24871;
    const string Address="127.0.0.1";
    static readonly Type Groups=typeof(GroupSave).GetNestedType("Packet",BindingFlags.NonPublic);
    static readonly Type Orders=typeof(BallistaNetwork).GetNestedType("OrderPacket",BindingFlags.NonPublic);
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly int[] Sizes={1,100,500,2,100,1,100,1,100,1};
    readonly NetworkClient[] clients=new NetworkClient[2];
    readonly NetworkConnection[] peers=new NetworkConnection[2];
    readonly int[] sent=new int[2], received=new int[2], orders=new int[2];
    readonly NetworkServerSimple server=new NetworkServerSimple();
#if RTS
    // Both connections control faction 17. Exercise the installed codec and
    // the same host rule merge as in a match, including fragmented snapshots.
    const short Rts=24873;
    static readonly Type Rules=typeof(RtsNetwork).GetNestedType("Packet",BindingFlags.NonPublic);
    static readonly MethodInfo Edited=typeof(RtsNetwork).GetMethod("Edited",BindingFlags.NonPublic|BindingFlags.Static);
    readonly int[] acknowledged=new int[2];
    int factionRules,edits;
    static MessageBase RulePacket(byte option,byte value,int count){
        var packet=(MessageBase)Activator.CreateInstance(Rules,true);
        Rules.GetField("value",Fields).SetValue(packet,value);
        Rules.GetField("option",Fields).SetValue(packet,option);
        Rules.GetField("team",Fields).SetValue(packet,17);
        Rules.GetField("count",Fields).SetValue(packet,count);
        var ids=(uint[])Rules.GetField("ids",Fields).GetValue(packet);
        var states=(ushort[])Rules.GetField("states",Fields).GetValue(packet);
        for(int i=0;i<count;i++){ids[i]=(uint)(i+42);states[i]=(ushort)(i%2==0?1:259);}
        return packet;
    }
    void ReceiveRule(NetworkMessage msg){
        var p=Read(msg,Rules);
        int peer=Array.IndexOf(peers,msg.conn);
        byte option=(byte)Rules.GetField("option",Fields).GetValue(p);
        byte value=(byte)Rules.GetField("value",Fields).GetValue(p);
        Check(peer>=0 && option==peer+1 && value==1,"RTS edit sender");
        factionRules=(int)Edited.Invoke(null,new object[]{factionRules,option,value});
        if(++edits!=2)return;
        Check(factionRules==67,"RTS simultaneous settings");
        foreach(int n in new[]{1,100,500,0})
            foreach(var owner in peers)Check(owner.Send(Rts,RulePacket(0,(byte)(n==0?66:67),n)),"RTS snapshot");
    }
    void ReceiveRuleState(NetworkMessage msg,int peer){
        var p=Read(msg,Rules);
        int n=(new[]{1,100,500,0})[acknowledged[peer]];
        Check((byte)Rules.GetField("option",Fields).GetValue(p)==0 &&
              (byte)Rules.GetField("value",Fields).GetValue(p)==(n==0?66:67) &&
              (int)Rules.GetField("team",Fields).GetValue(p)==17 &&
              (int)Rules.GetField("count",Fields).GetValue(p)==n,"shared rules or count");
        var ids=(uint[])Rules.GetField("ids",Fields).GetValue(p);
        var states=(ushort[])Rules.GetField("states",Fields).GetValue(p);
        for(int i=0;i<n;i++)Check(ids[i]==i+42 && states[i]==(i%2==0?1:259),"shared worker status");
        acknowledged[peer]++;
    }
#endif

    static void Check(bool test,string label) {
        if(!test)throw new Exception("UNet loopback: "+label);
    }
    static List<T> Values<T>(MessageBase packet,string name) {
        return (List<T>)Groups.GetField(name,Fields).GetValue(packet);
    }
    static uint Id(int peer,int digit,int i){return (uint)((peer+1)*100000+digit*1000+i);}
    static MessageBase MakeGroup(int peer,int digit,bool snapshot){
        var packet=(MessageBase)Activator.CreateInstance(Groups,true);
        Groups.GetField("digit",Fields).SetValue(packet,(byte)(snapshot?10:digit));
        var ids=Values<uint>(packet,"ids");
        var masks=Values<ushort>(packet,"masks");
        for(int i=0;i<Sizes[digit];i++){
            ids.Add(Id(peer,digit,i));
            if(snapshot)masks.Add((ushort)(1<<digit));
        }
        return packet;
    }
    static MessageBase MakeOrder(int peer,int digit) {
        var packet=(MessageBase)Activator.CreateInstance(Orders,true);
        var field=Orders.GetField("order");
        field.SetValue(packet,Enum.ToObject(field.FieldType,digit));
        Orders.GetField("user").SetValue(packet,new NetworkInstanceId((uint)peer+1));
        Orders.GetField("weapon").SetValue(packet,new NetworkInstanceId(70000));
        Orders.GetField("unit").SetValue(packet,new NetworkInstanceId(82));
        Orders.GetField("point").SetValue(packet,new Vector3(3,4,50));
        Orders.GetField("normal").SetValue(packet,Vector3.up);
        return packet;
    }
    static MessageBase Read(NetworkMessage msg,Type type){
        Check(msg.channelId==0,"channel");
        var packet=(MessageBase)Activator.CreateInstance(type,true);
        int end=msg.reader.Length;
        if(msg.reader.Position==4){
            msg.reader.SeekZero();
            end=4+msg.reader.ReadUInt16();
            Check(msg.reader.ReadInt16()==msg.msgType,"fragment header");
        }
        packet.Deserialize(msg.reader);
        Check(msg.reader.Position==end,"framing");
        return packet;
    }
    void ReceiveEdit(NetworkMessage msg){
        var packet=Read(msg,Groups);
        var ids=Values<uint>(packet,"ids");
        int peer=(int)(ids[0]/100000)-1;
        int digit=sent[peer];
        if(digit==0)peers[peer]=msg.conn;
        Check(peers[peer]==msg.conn && peers[1-peer]!=msg.conn,"distinct connections");
        Check((byte)Groups.GetField("digit",Fields).GetValue(packet)==digit,"group order");
        Check(ids.Count==Sizes[digit],"membership size");
        for(int i=0;i<ids.Count;i++)Check(ids[i]==Id(peer,digit,i),"membership");
        Check(msg.conn.Send(Group,MakeGroup(peer,digit,true)),"snapshot send");
        sent[peer]++;
    }
    void ReceiveOrder(NetworkMessage msg){
        var packet=Read(msg,Orders);
        int peer=Array.IndexOf(peers,msg.conn);
        Check(peer>=0 && sent[peer]==orders[peer]+1,"order sequence");
        var a=new NetworkWriter();var b=new NetworkWriter();
        packet.Serialize(a);MakeOrder(peer,orders[peer]).Serialize(b);
        Check(Convert.ToBase64String(a.ToArray())==Convert.ToBase64String(b.ToArray()),"order content");
        orders[peer]++;
    }
    void ReceiveSnapshot(NetworkMessage msg,int peer){
        var packet=Read(msg,Groups);
        var ids=Values<uint>(packet,"ids");
        var masks=Values<ushort>(packet,"masks");
        int digit=received[peer];
        Check(ids.Count==Sizes[digit] && masks.Count==ids.Count,"snapshot size");
        for(int i=0;i<ids.Count;i++)
            Check(ids[i]==Id(peer,digit,i) && masks[i]==1<<digit,"private snapshot");
        received[peer]++;
    }
    public IEnumerator Run(){
        Check(!NetworkServer.active && !NetworkClient.active,"busy player");
        int port=42000+(Environment.TickCount&2047);
        var fragment=typeof(NetworkConnection).GetMethod("OnFragment",BindingFlags.NonPublic|BindingFlags.Static);
        // The full NetworkServer registers its built-in fragment handler this way.
        var register=typeof(NetworkServerSimple).GetMethod("RegisterHandlerSafe",Fields);
        register.Invoke(server,new object[]{MsgType.Fragment,Delegate.CreateDelegate(typeof(NetworkMessageDelegate),fragment)});
        server.RegisterHandler(MsgType.Connect,delegate{});
        server.RegisterHandler(MsgType.Disconnect,delegate{});
        server.RegisterHandler(Group,ReceiveEdit);
        server.RegisterHandler(Order,ReceiveOrder);
#if RTS
        server.RegisterHandler(Rts,ReceiveRule);
#endif
        Check(server.Listen(Address,port),"listen");
        try {
            Check(server.hostTopology.DefaultConfig.DisconnectTimeout==12000,"server timeout");
            float until=Time.realtimeSinceStartup+30;
            for(int i=0;i<2;i++){
                int peer=i;
                var client=clients[i]=new NetworkClient();
                client.RegisterHandler(MsgType.Connect,delegate{});
                client.RegisterHandler(MsgType.Disconnect,delegate{});
                client.RegisterHandler(Group,delegate(NetworkMessage msg){ReceiveSnapshot(msg,peer);});
#if RTS
                client.RegisterHandler(Rts,delegate(NetworkMessage msg){ReceiveRuleState(msg,peer);});
#endif
                client.Connect(Address,port);
                Check(client.hostTopology.DefaultConfig.DisconnectTimeout==12000,"client timeout");
            }
            while(!clients[0].isConnected || !clients[1].isConnected){
                Check(Time.realtimeSinceStartup<until,"connect timeout");
                server.Update();
                yield return null;
            }
            for(int digit=0;digit<10;digit++){
                for(int peer=0;peer<2;peer++){
                    Check(clients[peer].Send(Group,MakeGroup(peer,digit,false)),"edit send");
                    Check(clients[peer].Send(Order,MakeOrder(peer,digit)),"order send");
                }
                while(received[0]<=digit || received[1]<=digit || orders[0]<=digit || orders[1]<=digit){
                    Check(Time.realtimeSinceStartup<until,"delivery timeout "+digit);
                    server.Update();
                    yield return null;
                }
            }
            Debug.Log("[Groups] 2 UNet clients, 20 edits, 20 private snapshots, 20 ballista orders, 1..500 members, timeout 12000 ms");
#if RTS
            for(int peer=0;peer<2;peer++)
                Check(clients[peer].Send(Rts,RulePacket((byte)(peer+1),1,0)),"send RTS edit");
            while(acknowledged[0]<4 || acknowledged[1]<4){
                Check(Time.realtimeSinceStartup<until,"RTS delivery timeout "+acknowledged[0]+"/"+acknowledged[1]);
                server.Update();
                yield return null;
            }
            Debug.Log("[Groups] RTS 2 clients shared rules, 8 snapshots, 1/100/500/0 workers OK");
#endif
        } finally {
            foreach(var client in clients)if(client!=null){client.Disconnect();client.Shutdown();}
            server.DisconnectAllConnections();
            server.Stop();
        }
    }
}
