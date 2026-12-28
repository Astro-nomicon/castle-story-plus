using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Engine;
using Brix.Game.AI;

public static class PathMemory
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly FieldInfo Pending=typeof(DestinationIterator).GetField("NodesEnumerator",Flags);
    static readonly FieldInfo Cached=typeof(DestinationIterator).GetField("Nodes",Flags);
    static int boxes;
    public static void Box(){boxes++;}
    static T Blank<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}

    sealed class DerivedList : List<WalkNode> {}
    sealed class OtherPath : Path,IPath
    {
        public OtherPath():base(new List<WalkNode>(),null){}
        public WalkNode First;
        public bool Disposed;
        IEnumerator<WalkNode> IPath.NodesEnumerator {get{return Generate();}}
        IEnumerator<WalkNode> Generate(){
            try {while(true)yield return First;}
            finally {Disposed=true;}
        }
    }

    public static void Main(string[] args)
    {
        bool patched=args[0]=="patched";
        var iter=new DestinationIterator();
        var path=Blank<Path>();
        var cache=(List<WalkNode>)Cached.GetValue(iter);
        var a=Blank<WalkNode>();
        var b=Blank<WalkNode>();
        foreach(int length in new[]{0,1,7,10000,10001,10002,11000}){
            var source=path.nodes=new List<WalkNode>();
            for(int i=0;i<length;i++)source.Add(i%3==0?a:i%3==1?b:null);
            boxes=0;
            iter.CurrentIndex=47;
            iter.Replace(path);
            Check(boxes==(!patched||length>10000?1:0),"getter");
            Check(iter.CurrentIndex==0 && iter.Path==path,"reset");
            Check(cache.Count==Math.Min(10001,length),"lookahead");
            Check((Pending.GetValue(iter)!=null)==(length>10000),"lazy boundary");
            if(length<=10000)source.Clear();
            for(int i=0;i<length;i++)Check(iter.GetNth(i)==(i%3==0?a:i%3==1?b:null),"order");
            Check(iter.GetNth(length)==null && Pending.GetValue(iter)==null,"end");
        }
        var custom=Blank<OtherPath>();
        custom.First=b;
        iter.Replace(custom);
        Check(!custom.Disposed && cache.Count==10001 && iter.GetNth(10002)==b,"custom IPath");
        path.nodes=new List<WalkNode>{a};
        iter.Replace(path);
        Check(custom.Disposed && Pending.GetValue(iter)==null && cache.Count==1 && cache[0]==a,"dispose");
        boxes=0;
        path.nodes=new DerivedList{b};
        iter.Replace(path);
        Check(boxes==1 && cache.Count==1 && cache[0]==b,"derived list");
        path.nodes=new List<WalkNode>{a,b,a,b};
        boxes=0;
        for(int i=0;i<10000;i++)iter.Replace(path);
        Check(boxes==(patched?0:10000),"boxing");
        Console.WriteLine("PASS {0}: 10000 ordinary replacements, {1} boxes. Order, lazy limits, disposal and derived types OK.",args[0],boxes);
    }
}
