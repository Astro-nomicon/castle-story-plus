using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Brix.Game.AI;
using Smooth.Slinq;
using Smooth.Slinq.Context;
using UnityEngine;

// The two versions of LaborInstinct run the actual combat loop. Stub the
// scene at the boundary between the visibility filter and distance ordering.
public static class EnemyProbe
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly List<GameObject> list=new List<GameObject>();
    static readonly List<int> visited=new List<int>();
    static readonly List<int> expected=new List<int>();
    static readonly ConditionalWeakTable<GameObject,Info> data=new ConditionalWeakTable<GameObject,Info>();
    static readonly System.Random random=new System.Random(125);
    static readonly LaborInstinct actor=Make<LaborInstinct>();
    static readonly GameObject last=Make<GameObject>();
    static MethodInfo fight;
    static int comparisons;
    static bool interrupt;
    static readonly Func<EnemySearch> rent=(Func<EnemySearch>)Delegate.CreateDelegate(typeof(Func<EnemySearch>),
        typeof(EnemySearch).GetMethod("Rent",BindingFlags.Static|BindingFlags.NonPublic));
    static readonly Action<EnemySearch,GameObject,float> add=(Action<EnemySearch,GameObject,float>)
        Delegate.CreateDelegate(typeof(Action<EnemySearch,GameObject,float>),typeof(EnemySearch).GetMethod("Add",Hidden));

    class Info {public float distance; public int priority,index;}
    static T Make<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static Info Get(GameObject o){Info v; if(!data.TryGetValue(o,out v))throw new Exception("unknown unit");return v;}
    public static bool Equal(object a,object b){return ReferenceEquals(a,b);}
    public static bool Different(object a,object b){return !ReferenceEquals(a,b);}
    public static int Range(object worker,bool check){return check?24:0;}
    public static float Now(){return 10;}
    static int Compare(float a,float b){comparisons++;return a.CompareTo(b);}
    public static int CompareRef(ref float a,float b){return Compare(a,b);}
    public static Slinq<GameObject,LinkedContext<float,GameObject>> Original(object worker,int range){
        if(range!=24)throw new Exception("range");
        return list.Slinq().OrderBy((GameObject o)=>Get(o).distance,Compare);
    }
    public static EnemySearch After(object worker,int range){
        if(range!=24)throw new Exception("range");
        var q=rent();
        foreach(var o in list)add(q,o,Get(o).distance);
        return q;
    }
    public static void CheckOne(object self,GameObject unit,ref GameObject chosen,ref int proximity,ref CombatPriorityType priority){
        var info=Get(unit);
        visited.Add(info.index);
        if(interrupt)throw new OperationCanceledException();
        if(info.priority<2)return;
        chosen=unit;
        proximity=1;
        priority=(CombatPriorityType)info.priority;
    }
    static void Check(int n,bool all,bool immediate,int focus){
        list.Clear();expected.Clear();visited.Clear();
        for(int i=0;i<n;++i){
            var o=Make<GameObject>();
            list.Add(o);
            float d=immediate?(float)random.NextDouble():random.Next(10);
            if(!immediate && random.Next(100)==0)d=float.NaN;
            data.Add(o,new Info{index=i,distance=d,priority=immediate?4:all?0:random.Next(5)});
            expected.Add(i);
        }
        expected.Sort(delegate(int a,int b){
            int cmp=Get(list[a]).distance.CompareTo(Get(list[b]).distance);
            return cmp==0?a-b:cmp;
        });
        GameObject chosen=null;
        int priority=0,proximity=2;
        for(int j=0;j<expected.Count;++j){
            var unit=list[expected[j]];
            int p=Get(unit).priority;
            if(p>=2){chosen=unit;priority=p;proximity=1;}
            if(p==4){expected.RemoveRange(j+1,n-j-1);break;}
        }
        typeof(LaborInstinct).GetField("_lastRangedEnemyWhoAttackedMe",Hidden).SetValue(actor,focus==0?null:last);
        typeof(LaborInstinct).GetField("_lastRangeEnemyFocusTime",Hidden).SetValue(actor,focus==1?11f:9f);
        if(ReferenceEquals(chosen,null) && focus==1){
            chosen=last;priority=3;proximity=3;expected.Add(-1);
        }
        var args=new object[3];
        fight.Invoke(actor,args);
        if(!Equal(args[0],chosen) || Convert.ToInt32(args[1])!=proximity || Convert.ToInt32(args[2])!=priority ||
           visited.Count!=expected.Count)throw new Exception("selection "+n);
        for(int j=0;j<expected.Count;++j)if(visited[j]!=expected[j])throw new Exception("order");
    }
    public static void Main(string[] args){
        foreach(var m in typeof(LaborInstinct).GetMethods(Hidden))
            if(m.Name=="FightableEnemy" && m.GetParameters().Length==3)fight=m;
        data.Add(last,new Info{index=-1,priority=3});
        for(int i=0;i<5000;i++)Check(random.Next(129),i%3==0,false,i%4);
        interrupt=true;
        try {Check(16,true,false,0);throw new Exception("exception suppressed");}
        catch(TargetInvocationException ex){if(!(ex.InnerException is OperationCanceledException))throw;}
        interrupt=false;
        Check(0,true,false,1);
        Check(0,true,false,2);
        Check(513,true,false,0);
        Check(1,true,false,0);
        var outer=rent();add(outer,last,5);
        Check(90,true,false,0);
        if(!outer.MoveNext() || !Equal(outer.Current,last) || outer.MoveNext())throw new Exception("nested query");
        outer.Dispose();
        comparisons=0;
        for(int i=0;i<100;i++)Check(100,false,true,0);
        Console.WriteLine("PASS "+args[0]+": order, focus, interruption, nesting. 100 x 100 first-target comparisons "+comparisons);
        if(args[0]=="patched" && comparisons!=9900)throw new Exception("partial ordering");
        comparisons=0;
        for(int i=0;i<100;i++)Check(100,true,false,0);
        Console.WriteLine(args[0]+": 100 x 100 full-scan comparisons "+comparisons);
    }
}
