using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Brix.Game.AI;
using Brix.NewUI.Compass;
using UnityEngine;
using Obj=UnityEngine.Object;

public static class CompassProbe
{
    sealed class KeyComparer : IEqualityComparer<GameObject> {
        public bool Equals(GameObject a,GameObject b){return ReferenceEquals(a,b);}
        public int GetHashCode(GameObject key){return RuntimeHelpers.GetHashCode(key);}
    }
    static readonly Dictionary<GameObject,SoloCompass> map=new Dictionary<GameObject,SoloCompass>(new KeyComparer());
    static readonly CompassDriverBricktron driver=New<CompassDriverBricktron>();
    static readonly CompassDispenser registry=New<CompassDispenser>();
    static readonly Labor labor=New<Labor>();
    static readonly GameObject owner=New<GameObject>();
    static readonly SoloCompass marker=New<SoloCompass>();
    static readonly Sprite icon=New<Sprite>();
    static Obj destroyed;
    static string calls;
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static T New<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Check(bool ok){if(!ok)throw new Exception("Unexpected compass operation: "+calls);}
    public static bool Equal(Obj a,Obj b){return ReferenceEquals(a,b) || ReferenceEquals(a,destroyed) && ReferenceEquals(b,null);}
    public static GameObject Owner(Component w){Check(ReferenceEquals(w,labor));return owner;}
    public static void Toggle(SoloCompass m,bool show){Check(ReferenceEquals(m,marker) && !show);calls+="hide ";}
    public static void Detach(CompassDriverBricktron d,SoloCompass m,Sprite previous){
        Check(ReferenceEquals(d,driver) && ReferenceEquals(m,marker) && ReferenceEquals(icon,previous));
        calls+="detach ";
    }
    public static void Discard(CompassDispenser d,GameObject key,bool kill){
        Check(ReferenceEquals(d,registry) && ReferenceEquals(key,owner) && kill && map.Remove(owner));
        calls+="discard";
    }
    static void Run(string method,string expected){
        calls="";
        typeof(CompassDriverBricktron).GetMethod(method,Flags).Invoke(driver,new object[]{labor});
        Check(calls==expected);
    }
    public static void Main(){
        typeof(CompassDriver).GetField("dispenser",Flags).SetValue(driver,registry);
        typeof(CompassDispenser).GetField("m_GoSoloCompassMap",Flags).SetValue(registry,map);
        typeof(Brix.NewUI.Compass.Compass).GetField("m_Icon",Flags).SetValue(marker,icon);
        foreach(string method in new[]{"KillCompass","DisableCompass"}){
            Run(method,"");
            map.Add(owner,marker);
            destroyed=registry;
            Run(method,"");
            destroyed=marker;
            Run(method,"");
            destroyed=null;
            Run(method,method=="KillCompass"?"detach discard":"hide detach discard");
            Run(method,"");
        }
        Console.WriteLine("PASS compass missing, destroyed, live and repeated removal, culling and icon group");
    }
}
