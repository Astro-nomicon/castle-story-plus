using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Game;

public static class VisionCleanup
{
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly FieldInfo Enemy=typeof(Faction).GetField("_defaultEnemy",Static);
    static readonly FieldInfo Common=typeof(SharedFactionVision).GetField("_common",Fields);
    static SharedFactionVision replacement;
    static Faction next;
    static T Blank<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static void Check(bool ok,string message) { if(!ok)throw new Exception(message); }
    static void Destroy(object item) { item.GetType().GetMethod("OnDestroy",Fields).Invoke(item,null); }

    public static void BeforeSharedFactionVision(SharedFactionVision vision)
    {
        Check(ReferenceEquals(vision.Faction.SharedVision,vision),"Owner detached before callback");
        if(!ReferenceEquals(replacement,null))vision.Faction.SharedVision=replacement;
    }
    public static void BeforeFaction(Faction owner)
    {
        Check(ReferenceEquals(Enemy.GetValue(null),owner),"Default detached before callback");
        if(!ReferenceEquals(next,null))Enemy.SetValue(null,next);
    }
    public static void Main()
    {
        var common=Activator.CreateInstance(Common.FieldType,true);
        var visions=(List<SharedFactionVision>)Common.FieldType.GetField("SharedVisions",Fields).GetValue(common);
        var cursor=Common.FieldType.GetField("Enumerator",Fields);
        var i=cursor.FieldType.GetField("_iSharedVision",Fields);
        var scan=cursor.GetValue(common);
        i.SetValue(scan,1);
        cursor.SetValue(common,scan);
        var first=Blank<SharedFactionVision>();
        var second=Blank<SharedFactionVision>();
        var old=Blank<Faction>();
        var fresh=Blank<Faction>();
        foreach(var v in new[]{first,second}){
            Common.SetValue(v,common);
            visions.Add(v);
            v.Faction=old;
        }
        old.SharedVision=first;
        replacement=second;
        Destroy(first);
        Check(ReferenceEquals(old.SharedVision,second) && visions.Count==1 &&
              (int)i.GetValue(cursor.GetValue(common))==1,"New owner or active scan changed");
        replacement=null;
        Destroy(second);
        Check(ReferenceEquals(old.SharedVision,null) && visions.Count==0 &&
              (int)i.GetValue(cursor.GetValue(common))==0,"Last scan retained");
        typeof(Faction).GetField("factions",Static).SetValue(null,new List<Faction>{old,fresh});
        Enemy.SetValue(null,old);
        next=fresh;
        Destroy(old);
        Check(ReferenceEquals(Enemy.GetValue(null),fresh),"New default removed");
        next=null;
        Destroy(fresh);
        Check(ReferenceEquals(Enemy.GetValue(null),null),"Old default retained");
        Console.WriteLine("Vision cleanup passed: callbacks, owner replacement, active and last scan, defaults.");
    }
}
