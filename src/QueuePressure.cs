using UnityEngine.Networking;
#if CSP_FRAME_DIAGNOSTICS
using UnityEngine;
#endif

public static class QueuePressure {
    // UNetManager.ManuallyInitTransport allows 2048 messages per connection.
    // Only align the stock shared send pool. Never multiply by player count.
    public static void Configure(HostTopology host) {
        ushort limit=host.DefaultConfig.MaxSentMessageQueueSize;
        if(limit==2048 && host.SentMessagePoolSize==1024)
            host.SentMessagePoolSize=limit;
#if CSP_FRAME_DIAGNOSTICS
        Debug.Log("[PlusQueue] configured perConnection="+limit+" sendPool="+host.SentMessagePoolSize+
            " receivePool="+host.ReceivedMessagePoolSize);
#endif
    }

#if CSP_FRAME_DIAGNOSTICS
    static int reliable,unreliable;
    static float next;
    // Count failed attempts across the process. Sample the affected host only
    // on the first failure and then at most once per 10s of continued pressure.
    public static void Refused(NetworkConnection connection,int channel,bool retry) {
        if(retry)reliable++;else unreliable++;
        float now=Time.realtimeSinceStartup;
        if(now<next)return;
        next=now+10f;
        byte outputError,inputError;
        int output=NetworkTransport.GetOutgoingMessageQueueSize(connection.hostId,out outputError);
        int input=NetworkTransport.GetIncomingMessageQueueSize(connection.hostId,out inputError);
        Debug.LogWarning("[PlusQueue] t="+(int)now+" NoResources reliable="+reliable+
            " unreliable="+unreliable+" channel="+channel+" outgoing="+(outputError==0?output:-1)+
            " incoming="+(inputError==0?input:-1));
        reliable=unreliable=0;
    }
#endif
}
