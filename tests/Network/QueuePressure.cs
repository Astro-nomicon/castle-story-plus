using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine.Networking;

// Keep the actual UNet queue, packet, connection and topology. Only replace
// the transport endpoint, native Unity clock and logging in a test copy.
public static class QueueProbe {
    const BindingFlags Any=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Type Buffer=typeof(NetworkConnection).Assembly.GetType("UnityEngine.Networking.ChannelBuffer",true);
    static readonly MethodInfo Send=Buffer.GetMethod("SendBytes",Any);
    static readonly MethodInfo Flush=Buffer.GetMethod("SendInternalBuffer",Any);
    static readonly FieldInfo Pending=Buffer.GetField("pendingPacketCount",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
    static int errors,disconnects,stats;
    static float clock;
    public static float Now(){return clock;}
    public static int Depth(int host,out byte error){error=0;return 71;}
    public static void Log(object value){
        if(value.ToString().Contains("Send Error: NoResources channel:1"))errors++;
        if(value.ToString().Contains("Send Error: WrongConnection channel:0"))disconnects++;
        if(value.ToString().Contains("outgoing=71 incoming=71"))stats++;
    }

    sealed class Peer:NetworkConnection {
        public int budget,attempts;
        public byte fault=(byte)NetworkError.NoResources;
        public List<int> accepted=new List<int>();
        public override bool TransportSend(byte[] bytes,int count,int channel,out byte error){
            attempts++;
            if(budget==0){error=fault;return false;}
            Check(count==40 && bytes.Take(count).All(b=>b==bytes[0]),"damaged payload");
            budget--;accepted.Add(bytes[0]);error=0;return true;
        }
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static object Open(Peer c,bool reliable){
        GC.SuppressFinalize(c);
        object item=Activator.CreateInstance(Buffer,Any,null,new object[]{c,150,(byte)(reliable?0:1),reliable,reliable},null);
        GC.SuppressFinalize(item);
        return item;
    }
    static bool Write(object item,int id){
        return (bool)Send.Invoke(item,new object[]{Enumerable.Repeat((byte)id,40).ToArray(),40});
    }
    static void Run(bool patched){
        // Stock UNetManager prefab (level3) plus ManuallyInitTransport.
        var lobby=new ConnectionConfig{MaxSentMessageQueueSize=2048};
        lobby.AddChannel(QosType.ReliableSequenced);
        lobby.AddChannel(QosType.Unreliable);
        lobby.AddChannel(QosType.ReliableFragmented);
        var server=new NetworkServerSimple();
        Check(server.Configure(lobby,4) && server.hostTopology.SentMessagePoolSize==(patched?2048:1024) &&
            server.hostTopology.ReceivedMessagePoolSize==1024 && server.hostTopology.MaxDefaultConnections==4 &&
            server.hostTopology.DefaultConfig.MaxSentMessageQueueSize==2048 &&
            server.hostTopology.DefaultConfig.GetChannel(1)==QosType.Unreliable,"server configuration");
        var c=new Peer();
        var reliable=Open(c,true);
        for(int i=1;i<=17;i++)Check(Write(reliable,i),"early refusal");
        Check(!Write(reliable,18) && (int)Pending.GetValue(null)==16,"pending limit");
        for(int i=0;i<509;i++){
            int before=c.attempts;
            Flush.Invoke(reliable,null);
            Check(c.attempts==before+1 && (int)Pending.GetValue(null)==16,"spin or lost head");
        }
        c.budget=3;
        Flush.Invoke(reliable,null);
        Check((int)Pending.GetValue(null)==13,"partial flush");
        c.budget=99;
        Flush.Invoke(reliable,null);
        Flush.Invoke(reliable,null);
        Check((int)Pending.GetValue(null)==0 && c.accepted.OrderBy(i=>i).SequenceEqual(Enumerable.Range(1,17)),
            "dropped or duplicated reliable message");
        Check(c.accepted.SequenceEqual(Enumerable.Range(1,17))==patched,"unexpected FIFO result");
        Console.WriteLine("Reliable IDs: "+string.Join(",",c.accepted));

        clock=12;
        var u=new Peer();
        var unreliable=Open(u,false);
        Check(Write(unreliable,23) && !(bool)Flush.Invoke(unreliable,null),"unreliable failure");
        u.budget=1;
        Check(Write(unreliable,24) && (bool)Flush.Invoke(unreliable,null),"unreliable recovery");
        Check(u.accepted.SequenceEqual(new[]{24}) && u.attempts==2 && errors==1,"channel 1 changed");

        var closing=new Peer();
        var channel=Open(closing,true);
        Check(Write(channel,31) && Write(channel,32),"before disconnect");
        closing.fault=(byte)NetworkError.WrongConnection;
        Flush.Invoke(channel,null);
        Check(disconnects==1 && closing.attempts==2 && closing.accepted.Count==0,"permanent error handling");
        if(!patched)return;

        var helper=Assembly.Load("CastleStoryPlus").GetType("QueuePressure",true);
        Check(stats==(helper.GetMethod("Refused")==null?0:2),"queue report rate");
        foreach(ushort limit in new ushort[]{512,2048,8192})
        foreach(ushort pool in new ushort[]{512,1024,4096}){
            var cfg=new ConnectionConfig{MaxSentMessageQueueSize=limit};
            cfg.AddChannel(QosType.ReliableSequenced);
            cfg.AddChannel(QosType.Unreliable);
            var host=new HostTopology(cfg,16){SentMessagePoolSize=pool};
            helper.GetMethod("Configure").Invoke(null,new object[]{host});
            Check(host.SentMessagePoolSize==(limit==2048 && pool==1024?2048:pool) &&
                host.ReceivedMessagePoolSize==1024 && host.DefaultConfig.MaxSentMessageQueueSize==limit &&
                host.DefaultConfig.ChannelCount==2 && host.MaxDefaultConnections==16,"topology");
        }
    }
    public static int Main(string[] args){
        try{Run(args[0]=="patched");return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
