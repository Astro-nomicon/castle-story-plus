using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;

public static class Tasks {
    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static AudioGameObjectTracker tracker;
    static AkCallbackManager.EventCallback callback;
    static int plays,tracked;

    public static AudioGameObjectTracker Tracker(GameObject obj){return tracker;}
    public static bool Different(UnityEngine.Object a,UnityEngine.Object b){return !ReferenceEquals(a,b);}
    public static uint Simple(string name,GameObject obj){
        if(name!="step" || !ReferenceEquals(tracker,null))throw new Exception("Unexpected simple sound");
        plays++;return 1;
    }
    public static uint Tracked(string name,GameObject obj,uint mask,AkCallbackManager.EventCallback action,object state){
        if(name!="step" || mask!=1 || state!=null || action==null)throw new Exception("Invalid callback");
        tracked++;callback=action;return 1;
    }
    static void Check(bool ok){if(!ok)throw new Exception("Unexpected state");}
    static int Main(string[] args){
        try {Test(args);return 0;}
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
    static void Test(string[] args){
        bool patched=args[0]=="after";
        var a=typeof(AudioGameObjectTracker).Assembly;
        var append=a.GetType("Motus.Behavior.Brancher+Builder").GetMethod("AppendNode",flags);
        var node=a.GetType("Motus.Behavior.Node");
        var child=a.GetType("Motus.Behavior.EmptyNode+Node");
        var empty=node.GetProperty("Empty",flags).GetValue(null,null);
        var seq=a.GetType("Motus.Behavior.Sequencer+SequenceNode");
        var children=seq.GetField("_nodes",flags);
        var label=node.GetField("Label",flags);
        var pool=seq.BaseType.GetField("pool",flags);
        object one=Activator.CreateInstance(child,true),two=Activator.CreateInstance(child,true);
        object last=null;
        for(int i=0;i<10000;i++){
            object[] pair={one,empty};
            append.Invoke(null,pair);
            Check(pair[1]==one);
            pair[0]=two;append.Invoke(null,pair);
            var n=pair[1];
            Check(n.GetType()==seq && (string)label.GetValue(n)==String.Empty);
            Check(!(bool)seq.GetMethod("IsDisposed",flags).Invoke(n,null));
            if(last!=null)Check(ReferenceEquals(last,n)==patched);
            pair[0]=one;append.Invoke(null,pair);
            var list=(IList)children.GetValue(n);
            Check(pair[1]==n && list.Count==3 && list[0]==one && list[1]==two && list[2]==one);
            label.SetValue(n,"task");
            ((IDisposable)n).Dispose();
            Check(list.Count==0);
            last=n;
        }
        int retained=((ICollection)pool.GetValue(null)).Count;
        Check(retained==(patched?1:10000));
        Console.WriteLine("PASS 10000 sequences, order, reuse and reset. In pool: "+retained);
        var play=a.GetType("Brix.Audio.SoundEngine").GetMethod("_Play",flags);
        var sent=new object[]{"step",null};
        for(int i=0;i<10000;i++)play.Invoke(null,sent);
        Check(plays==10000 && tracked==0);
        tracker=(AudioGameObjectTracker)FormatterServices.GetUninitializedObject(typeof(AudioGameObjectTracker));
        var count=typeof(AudioGameObjectTracker).GetField("nPlaying",flags);
        play.Invoke(null,sent);
        Check(tracked==1 && (int)count.GetValue(tracker)==1);
        callback(null,(AkCallbackType)1,null);
        Check((int)count.GetValue(tracker)==0);
        Console.WriteLine("PASS 10000 untracked sounds, tracked event and callback");
    }
}
