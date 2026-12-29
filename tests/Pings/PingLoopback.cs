using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;

// Only in the isolated test player. Both ends use the installed Plus codec.
internal sealed class PingLoopback
{
    const short Message=24875;
    const string Address="127.0.0.1";
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly Type Packet=typeof(PingNetwork).GetNestedType("Packet",BindingFlags.NonPublic);
    static readonly FieldInfo Sender=Packet.GetField("sender",Fields),Point=Packet.GetField("point",Fields);
    static readonly Vector3[] Sites={new Vector3(518.5f,144.25f,433),new Vector3(611,151,507.75f)};
    static readonly uint[] Ids={0x80010002u,0x00010002u};
    readonly List<NetworkConnection> peers=new List<NetworkConnection>();
    readonly int[] received=new int[2];
    int requests;
    Exception failure;

    static void Check(bool ok,string reason)
    {
        if(!ok)throw new Exception("Ping loopback: "+reason);
    }

    static MessageBase NewPacket(){return (MessageBase)Activator.CreateInstance(Packet,true);}
    static void Invalid(byte[] bytes)
    {
        try{NewPacket().Deserialize(new NetworkReader(bytes));}
        catch(FormatException){return;}
        throw new Exception("Ping loopback accepted malformed packet of "+bytes.Length+" bytes");
    }
    static void CheckInvalidPackets()
    {
        var writer=new NetworkWriter();
        writer.Write(Sites[0]);writer.Write(0u);
        foreach(int length in new[]{0,11,13,15,16,17}){
            var bytes=writer.ToArray();
            Array.Resize(ref bytes,length);
            Invalid(bytes);
        }
        foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity,1000000f}){
            for(int axis=0;axis<3;axis++){
                var point=Sites[0];point[axis]=bad;
                writer=new NetworkWriter();writer.Write(point);
                Invalid(writer.ToArray());
                writer.Write(Ids[0]);
                Invalid(writer.ToArray());
            }
        }
    }
    void Receive(NetworkMessage msg,int client)
    {
        if(failure!=null)return;
        try{
            bool request=client<0;
            var packet=NewPacket();
            int size=msg.reader.Length;
            if(msg.reader.Position==4){
                msg.reader.SeekZero();
                size=msg.reader.ReadUInt16();
                Check(msg.reader.ReadInt16()==Message,"fragment header");
            }
            Check(msg.channelId==0 && size==(request?12:16),"channel or size");
            uint start=msg.reader.Position;
            packet.Deserialize(msg.reader);
            Check(msg.reader.Position-start==size,"trailing data");
            uint sender=(uint)Sender.GetValue(packet);
            int i=request ? peers.IndexOf(msg.conn) : Array.IndexOf(Ids,sender);
            Check(i>=0 && (!request || sender==0) && Sites[i].Equals((Vector3)Point.GetValue(packet)),
                "sender or point");
            int bit=1<<i;
            if(request){
                Check((requests&bit)==0,"duplicate request");
                requests|=bit;
                Sender.SetValue(packet,Ids[i]);
                foreach(var peer in peers)Check(peer.Send(Message,packet),"send reply");
            }else{
                Check((received[client]&bit)==0,"duplicate reply");
                received[client]|=bit;
            }
        }catch(Exception e){failure=e;}
    }
    public IEnumerator Run()
    {
        Check(!NetworkServer.active && !NetworkClient.active,"busy player");
        CheckInvalidPackets();
        var server=new NetworkServerSimple();
        var clients=new NetworkClient[2];
        int port=45000+(Environment.TickCount&2047);
        server.RegisterHandler(MsgType.Connect,delegate(NetworkMessage msg){peers.Add(msg.conn);});
        server.RegisterHandler(MsgType.Disconnect,delegate{});
        server.RegisterHandler(Message,delegate(NetworkMessage msg){Receive(msg,-1);});
        Check(server.Listen(Address,port),"listen");
        try{
            float until=Time.realtimeSinceStartup+30;
            // Connect in order so the server can assign IDs by connection alone.
            for(int i=0;i<clients.Length;i++){
                int peer=i;
                var client=clients[i]=new NetworkClient();
                client.RegisterHandler(MsgType.Connect,delegate{});
                client.RegisterHandler(MsgType.Disconnect,delegate{});
                client.RegisterHandler(Message,delegate(NetworkMessage msg){Receive(msg,peer);});
                client.Connect(Address,port);
                while(peers.Count<=i || !client.isConnected){
                    Check(Time.realtimeSinceStartup<until,"connect timeout");
                    server.Update();
                    yield return null;
                }
            }
            Check(peers.Count==2 && peers[0]!=peers[1],"distinct connections");
            for(int i=0;i<clients.Length;i++){
                var packet=NewPacket();
                Point.SetValue(packet,Sites[i]);
                Check(clients[i].Send(Message,packet),"send request");
            }
            while(received[0]!=3 || received[1]!=3){
                if(failure!=null)throw failure;
                Check(Time.realtimeSinceStartup<until,"delivery timeout "+requests+"/"+received[0]+"/"+received[1]);
                server.Update();
                yield return null;
            }
            if(failure!=null)throw failure;
            Check(requests==3,"missing request");
            Debug.Log("[Pings] UNet 2 clients, 2 requests, 4 replies, sender IDs, points and malformed packets OK");
        }finally{
            foreach(var client in clients)if(client!=null){client.Disconnect();client.Shutdown();}
            server.DisconnectAllConnections();
            server.Stop();
        }
    }
}
