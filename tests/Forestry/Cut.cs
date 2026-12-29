using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Engine;
using Brix.Game.AI;
using Brix.Legacy;

public static class CutProbe
{
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static HarvestProject noStump;
    static bool server;
    static int blows;
    static T Blank<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Hp(DamagedTree tree,int value){typeof(DamagedTree).GetField("_hp",Instance).SetValue(tree,value);}
    public static bool LeaveStumps(HarvestProject order){return !ReferenceEquals(order,noStump);}
    public static bool Server(DamagedTree tree){return server;}
    public static void Strike(DamagedTree tree,int origin,int damage)
    {
        Check(origin==127,"Changed strike position");
        Hp(tree,tree.Hp-damage);
        blows++;
    }

    static bool MakesStump(DamagedTree tree,bool explosion=false,bool host=true)
    {
        server=host;
        var type=typeof(DamagedTree).GetNestedType("<Burst>c__Iterator0",BindingFlags.NonPublic);
        var burst=(IEnumerator)FormatterServices.GetUninitializedObject(type);
        type.GetField("$this",Instance).SetValue(burst,tree);
        type.GetField("explosion",Instance).SetValue(burst,explosion);
        return burst.MoveNext();
    }
    static void Hit(DamagedTree tree,int damage,HarvestProject order)
    {
        int before=blows,hp=tree.Hp;
        typeof(DamagedTree).GetMethod("CspStrike",Instance).Invoke(tree,new object[]{127,damage,order});
        Check(blows==before+1 && tree.Hp==hp-damage,"Strike forwarding");
    }
    static int uploads;
    static bool stump;
    public static bool IsStump(XYZ p){return stump && p.x==2;}
    public static bool Present(UnityEngine.Object obj){return true;}
    public static void Upload(ForestPreview preview)
    {
        var type=typeof(ForestPreview);
        var vertices=(IList)type.GetField("vertices",Instance).GetValue(preview);
        var indices=(IList)type.GetField("indices",Instance).GetValue(preview);
        var colors=(IList)type.GetField("colors",Instance).GetValue(preview);
        Check(vertices.Count>0 && vertices.Count<=65535 && vertices.Count==colors.Count &&
            vertices.Count%73==0 && indices.Count==vertices.Count/73*312,"Invalid preview batch");
        vertices.Clear(); colors.Clear(); indices.Clear();
        type.GetField("count",Instance).SetValue(preview,++uploads);
    }
    static void CheckPreview()
    {
        var preview=new ForestPreview();
        var sites=new List<XYZ>();
        for(int i=0;i<1000;i++)sites.Add(new XYZ(i%40,12,i/40));
        preview.Rebuild(sites);
        Check(uploads==2,"16-bit preview batches");
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<100;i++)preview.Rebuild(sites);
        Check(GC.GetAllocatedBytesForCurrentThread()==before && uploads==2,"Repeated preview work");
        stump=true;
        preview.Rebuild(sites);
        Check(uploads==4,"Stump change at the same site");
        sites[999]=new XYZ(39,13,24);
        preview.Rebuild(sites);
        Check(uploads==6,"Changed elevation in the final batch");
        sites.RemoveRange(2,998);
        preview.Rebuild(sites);
        Check(uploads==7,"Smaller layout");
        preview.Rebuild(null);
        preview.Rebuild(sites);
        Check(uploads==8,"Layout restored after an empty preview");
        Console.WriteLine("PASS 1000 sites, 100 steady previews without allocations or uploads, stump, height, resize, reset");
    }
    public static void Main()
    {
        CheckPreview();
        var tree=Blank<DamagedTree>();
        var first=Blank<HarvestProject>();
        var second=Blank<HarvestProject>();
        noStump=first;
        Hp(tree,5);
        Hit(tree,4,first);
        Hit(tree,1,second);
        Check(MakesStump(tree),"Earlier non-fatal hit overrode final order");
        Check(!MakesStump(tree,true) && !MakesStump(tree,false,false),"Explosion/client guards");
        Hp(tree,4);
        Hit(tree,5,first);
        noStump=second;
        Check(!MakesStump(tree),"Late toggle affected pending local RPC");
        tree.ResetComponent();
        Check(MakesStump(tree),"Pool carried skip flag");
        Hp(tree,1);
        Hit(tree,1,null);
        Check(MakesStump(tree),"Missing order suppressed stump");
        Hp(tree,2);
        Hit(tree,2,second);
        Check(!MakesStump(tree),"Exact felling blow");
        Console.WriteLine("PASS final blow, independent orders, pool reset, late toggle, manual cut, explosion and client");
    }
}
