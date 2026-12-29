using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Brix.Engine;
using UnityEngine;
using UnityEngine.Networking;

// Disposable player only. Transport uses the installed mod's packet codec.
internal sealed class ForestLoopback
{
    const short Message=24874;
    const string Address="127.0.0.1";
    const uint FirstOrder=0x80010002u,SecondOrder=0x00010002u;
    const byte OrderFlag=4,Reset=0,Sown=1,Uprooted=2,ResetSown=3;
    const int FirstStage=7,Parts=FirstStage+10;
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly Type Packet=typeof(ForestNetwork).GetNestedType("Packet",BindingFlags.NonPublic);
    static readonly FieldInfo Count=Packet.GetField("count",Fields), Flags=Packet.GetField("flags",Fields),
        Order=Packet.GetField("order",Fields), Keys=Packet.GetField("keys",Fields), Stages=Packet.GetField("stages",Fields);
    readonly int[] received=new int[2];
    readonly MessageBase[] incoming=new MessageBase[2];
    Exception failure;

    static void Check(bool ok,string reason)
    {
        if(!ok)throw new Exception("Forest loopback: "+reason);
    }

    // Alternate the three root packets with an order snapshot spanning
    // two frames, then switch orders and return for a mode change. The two
    // IDs differ only in their high bit. Finish with seed through removal.
    static uint OrderId(int part)
    {
        return part==5 ? SecondOrder : part==1 || part==3 || part==6 ? FirstOrder : 0u;
    }
    static int Length(int part){return part<3 ? 192 : part==4 ? 17 : part<FirstStage ? 2 : 1;}
    static byte Boundary(int part){return (byte)(OrderId(part)!=0 ? OrderFlag : part==0 ? 1 : part==4 ? 2 : 0);}
    static byte Stage(int part,int i)
    {
        if(part==1)return i==0 ? Reset : Uprooted;
        if(part==3)return Sown;
        if(part==5)return i==0 ? Reset : Sown;
        if(part==6)return i==0 ? ResetSown : Sown;
        return (byte)(part<FirstStage ? i%8 : part-FirstStage);
    }
    static int Key(int part,int i)
    {
        if(OrderId(part)!=0){
            if(i==0 && part!=3)return 0;
            return new XYZ(500+(part==1 ? i-1 : i),144,450).ToScalaire();
        }
        return new XYZ(part<FirstStage ? 500+192*(part/2)+i : 920,144,450).ToScalaire();
    }
    static MessageBase Make(int part)
    {
        var packet=(MessageBase)Activator.CreateInstance(Packet,true);
        Count.SetValue(packet,Length(part));
        Flags.SetValue(packet,Boundary(part));
        Order.SetValue(packet,OrderId(part));
        var keys=(int[])Keys.GetValue(packet);
        var stages=(byte[])Stages.GetValue(packet);
        for(int i=0;i<Length(part);i++){
            keys[i]=Key(part,i);
            stages[i]=Stage(part,i);
        }
        return packet;
    }
    void Receive(NetworkMessage msg,int client)
    {
        // The client callback runs outside this coroutine. Surface failures
        // in Run instead of letting the probe report a delivery timeout.
        if(failure!=null)return;
        try{
            int part=received[client];
            Check(msg.channelId==0 && part<Parts,"channel or unexpected packet");
            // Reuse the reader target as the game does. A normal root frame
            // after an order must clear the previous order ID.
            var packet=incoming[client];
            if(packet==null)incoming[client]=packet=(MessageBase)Activator.CreateInstance(Packet,true);
            int end=msg.reader.Length;
            if(msg.reader.Position==4){
                msg.reader.SeekZero();
                end=4+msg.reader.ReadUInt16();
                Check(msg.reader.ReadInt16()==Message,"fragment header");
            }
            Check(end-msg.reader.Position==(OrderId(part)!=0 ? 6 : 2)+5*Length(part),"packet size "+part);
            packet.Deserialize(msg.reader);
            Check(msg.reader.Position==end && (int)Count.GetValue(packet)==Length(part) &&
                (byte)Flags.GetValue(packet)==Boundary(part) &&
                (uint)Order.GetValue(packet)==OrderId(part),"snapshot framing or order ID "+part);
            var keys=(int[])Keys.GetValue(packet);
            var stages=(byte[])Stages.GetValue(packet);
            for(int i=0;i<Length(part);i++)
                Check(keys[i]==Key(part,i) && stages[i]==Stage(part,i),"root or action out of order "+part+"/"+i);
            received[client]++;
        }catch(Exception e){failure=e;}
    }
    public IEnumerator Run()
    {
        Check(!NetworkServer.active && !NetworkClient.active,"busy player");
        var server=new NetworkServerSimple();
        var clients=new NetworkClient[2];
        var peers=new List<NetworkConnection>();
        int port=42000+(Environment.TickCount&2047);
        server.RegisterHandler(MsgType.Connect,delegate(NetworkMessage msg){peers.Add(msg.conn);});
        server.RegisterHandler(MsgType.Disconnect,delegate{});
        Check(server.Listen(Address,port),"listen");
        try{
            float until=Time.realtimeSinceStartup+30;
            for(int i=0;i<clients.Length;i++){
                int peer=i;
                var client=clients[i]=new NetworkClient();
                client.RegisterHandler(MsgType.Connect,delegate{});
                client.RegisterHandler(MsgType.Disconnect,delegate{});
                client.RegisterHandler(Message,delegate(NetworkMessage msg){Receive(msg,peer);});
                client.Connect(Address,port);
            }
            while(peers.Count<2 || !clients[0].isConnected || !clients[1].isConnected){
                Check(Time.realtimeSinceStartup<until,"connect timeout");
                server.Update();
                yield return null;
            }
            Check(peers.Count==2 && peers[0]!=peers[1],"distinct connections");
            for(int part=0;part<Parts;part++){
                var packet=Make(part);
                foreach(var peer in peers)Check(peer.Send(Message,packet),"send "+part);
            }
            while(received[0]<Parts || received[1]<Parts){
                if(failure!=null)throw failure;
                Check(Time.realtimeSinceStartup<until,"delivery timeout "+received[0]+"/"+received[1]);
                server.Update();
                yield return null;
            }
            if(failure!=null)throw failure;
            Debug.Log("[Forestry] UNet 2 clients, 401 roots in 3 packets, stages 0..8 and removal OK, "+
                "2 orders, 192-entry frame, snapshot, uprooted, sown and ResetSown OK");
        }finally{
            foreach(var client in clients)if(client!=null){client.Disconnect();client.Shutdown();}
            server.DisconnectAllConnections();
            server.Stop();
        }
    }
}
