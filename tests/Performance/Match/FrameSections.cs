using System;
using System.IO;
using System.Threading;
using Clock=System.Diagnostics.Stopwatch;

// Lab only. Inclusive timings, overlapping intervals must not be added.
public struct FrameSections {
    public static bool Active;
    static int phase,thread;
    static readonly long[,] calls=new long[2,2048], ticks=new long[2,2048], bytes=new long[2,2048], peak=new long[2,2048], gc=new long[2,2048];
    long began,used;
    int collections;
    public static void Begin(int mode){
        thread=Thread.CurrentThread.ManagedThreadId;
        phase=mode;
        Active=true;
    }
    public static FrameSections Enter(){
        FrameSections s=new FrameSections();
        if(Active && Thread.CurrentThread.ManagedThreadId==thread){
            s.collections=GC.CollectionCount(0);
            s.used=GC.GetTotalMemory(false);
            s.began=Clock.GetTimestamp();
        }
        return s;
    }
    public static void Exit(FrameSections s,int id){
        if(s.began==0 || !Active)return;
        long elapsed=Clock.GetTimestamp()-s.began;
        calls[phase,id]++;
        if(GC.CollectionCount(0)!=s.collections){gc[phase,id]++;return;}
        ticks[phase,id]+=elapsed;
        peak[phase,id]=Math.Max(peak[phase,id],elapsed);
        bytes[phase,id]+=Math.Max(0,GC.GetTotalMemory(false)-s.used);
    }
    public static void Save(){
        using(var file=new StreamWriter("sections.tsv")){
            file.WriteLine("phase\tid\tcalls\tus\tmaxUs\tpositiveHeapDelta\tgc");
            for(int p=0;p<2;p++)for(int i=0;i<2048;i++)if(calls[p,i]!=0)
                file.WriteLine(p+"\t"+i+"\t"+calls[p,i]+"\t"+ticks[p,i]*1000000/Clock.Frequency+"\t"+
                    peak[p,i]*1000000/Clock.Frequency+"\t"+bytes[p,i]+"\t"+gc[p,i]);
        }
    }
}
