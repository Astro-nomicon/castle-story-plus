using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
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
    public static void Main()
    {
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
