using System;
using System.Diagnostics;
using System.Reflection;
using Brix.Engine;
using Brix.Legacy;

public static class ObstacleProbe
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Static;
    static readonly FieldInfo instance=typeof(TreeRegistry).GetField("_instance",Flags);
    static readonly Func<XYZ,bool> Query=(Func<XYZ,bool>)Delegate.CreateDelegate(typeof(Func<XYZ,bool>),
        typeof(TreeRegistry).Assembly.GetType("Brix.Game.AI.SearchPathRequest").GetMethod("HasNatureAt",Flags));
    static int scans,signals,blockers;
    static bool blocked;

    public static bool Empty(int x,int z){return false;}
    public static bool Blocked(XYZ p){blockers++;return blocked;}
    public static void Scan(){scans++;}
    public static void Notify(TreeRegistry registry,XYZ point){
        signals++;
        int before=scans;
        if(!Object.ReferenceEquals(registry,TreeRegistry.Instance) ||
           Query(point)!=registry.IsNearATree(point))throw new Exception("Stale result during TreeChanged");
        scans=before; // Keep signal validation outside the workload counters.
    }
    static void Check(bool condition){if(!condition)throw new Exception("Incorrect obstacle query");}

    public static void Main(string[] args)
    {
        bool patched=args[0]=="patched";
        var first=new TreeRegistry();
        var second=new TreeRegistry();
        instance.SetValue(null,first);
        var point=new XYZ(-6,11,14);
        Check(!Query(point) && !Query(point));
        blocked=true;
        Check(Query(point) && blockers==3);
        blocked=false;
        Check(first.Add(point,1) && Query(point));
        Check(!first.Add(point,1) && Query(point));
        Check(!Query(new XYZ(point.x+1024,point.y,point.z)) && Query(point));
        Check(!Query(new XYZ(point.x,point.y+1024,point.z)) && Query(point));
        Check(!Query(new XYZ(point.x,point.y,point.z+1024)) && Query(point));
        instance.SetValue(null,second);
        Check(!Query(point));
        instance.SetValue(null,first);
        Check(Query(point) && first.Remove(point) && !Query(point) && !first.Remove(point));
        first.ModifyTree(point,1);
        Check(Query(point) && signals==3);
        blockers=0;
        Check(Query(point) && Query(point) && blockers==0);
        Check(first.Remove(point));

        var random=new Random(1046);
        for(int i=0;i<5000;i++){
            var p=new XYZ(random.Next(-10,11),random.Next(-2,3),random.Next(-10,11));
            if(i%11==0)first.Add(p,1);
            if(i%13==0)first.Remove(p);
            if(i%17==0)first.ModifyTree(p,2);
            var q=p+TreeRegistry.TreeNeighborhood[i%TreeRegistry.TreeNeighborhood.Length];
            Check(Query(q)==first.IsNearATree(q));
        }

        instance.SetValue(null,second);
        Check(second.Add(point,1));
        var cells=new XYZ[100];
        for(int i=0;i<cells.Length;i++)cells[i]=new XYZ(i,0,0);
        scans=blockers=0;
        var timer=Stopwatch.StartNew();
        for(int round=0;round<1000;round++)
            for(int i=0;i<cells.Length;i++)Check(!Query(cells[i]));
        timer.Stop();
        Check(scans==(patched?100:100000) && blockers==100000);
        Console.WriteLine("{0}: 5000 mixed checks OK, 100000 stationary queries, {1} tree scans, {2} dynamic checks, {3:F2} ms",
            args[0],scans,blockers,timer.Elapsed.TotalMilliseconds);

        scans=blockers=0;
        timer.Restart();
        for(int round=0;round<1000;round++){
            if(round%100==0)second.ModifyTree(point,round+1);
            for(int i=0;i<cells.Length;i++){
                if((i+round)%5==0)cells[i]=new XYZ(i,0,1+round/5);
                Check(!Query(cells[i]));
            }
        }
        timer.Stop();
        Check((patched?scans>=20000 && scans<100000:scans==100000) && blockers==100000);
        Console.WriteLine("{0}: 100000 moving queries, {1} tree scans, {2} dynamic checks, {3:F2} ms",
            args[0],scans,blockers,timer.Elapsed.TotalMilliseconds);
    }
}
