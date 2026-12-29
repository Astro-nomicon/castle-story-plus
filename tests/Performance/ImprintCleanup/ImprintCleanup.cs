using System;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Components;
using Brix.External.Factories;
using Brix.External.Signals;
using UnityEngine;

public static class ImprintProbe
{
    static FactorylessImprint[] marks;
    static GameObject[] owners;
    static int scans;

    // The test runner substitutes these native Unity operations.
    public static string Name(UnityEngine.Object obj){return "probe";}
    public static bool Alive(UnityEngine.Object obj){return !ReferenceEquals(obj,null);}
    public static bool Different(UnityEngine.Object a,UnityEngine.Object b){return !ReferenceEquals(a,b);}
    public static GameObject Owner(FactorylessImprint mark){return owners[Array.FindIndex(marks,x=>ReferenceEquals(x,mark))];}
    public static FactorylessImprint[] FindAll(){scans++;return marks;}

    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Blank<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Set<T>(T instance,string name,object value){
        typeof(T).GetField(name,Private).SetValue(instance,value);
    }
    static void Activate(MainGameObjectRegistry registry){
        typeof(BrixSingleton<MainGameObjectRegistry>).GetField("_instance",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,registry);
    }
    static MainGameObjectRegistry Registry(){
        var registry=Blank<MainGameObjectRegistry>();
        Set(registry,"registry",new GameObjectRegistry());
        var poco=Blank<BrixComponentPoco>();
        Set(poco,"_onDestroySignal",new Signal());
        Set(poco,"_onReleaseOrDestroySignal",new Signal<GameObject>());
        Set<BrixComponent>(registry,"_bcPoco",poco);
        Activate(registry);
        return registry;
    }
    static FactorylessImprint Bind(MainGameObjectRegistry registry,string id){
        var mark=Blank<FactorylessImprint>();
        mark.Id=id;
        mark.Registered=true;
        var index=Array.FindIndex(marks,x=>ReferenceEquals(x,null));
        marks[index]=mark;
        owners[index]=Blank<GameObject>();
        registry.Register(id,owners[index]);
        return mark;
    }
    static void Destroy(object item){
        item.GetType().GetMethod("OnDestroy",Private).Invoke(item,null);
    }
    public static void Main(){
        marks=new FactorylessImprint[5];
        owners=new GameObject[marks.Length];
        // Reproduce the original crash without a cleanup listener.
        var first=Registry();
        var victim=Bind(first,"x");
        Destroy(first);
        try{Destroy(victim);throw new Exception("Baseline did not reproduce");}
        catch(TargetInvocationException ex){if(!(ex.InnerException is NullReferenceException))throw;}
        marks[0]=null;
        ImprintCleanup.Watch(); // No registry.
        var registry=Registry();
        ImprintCleanup.Watch();
        var active=Bind(registry,"active");
        var retired=Bind(registry,"retired");
        var unrelated=Bind(registry,"other");
        var replacement=Blank<GameObject>();
        registry.Register("other",replacement);
        var inactive=Bind(registry,"inactive");
        inactive.Registered=false;
        Destroy(retired); // Ordinary object destruction while registry still exists.
        if(registry.Contains("retired") || !active.Registered || scans!=0)throw new Exception("Early cleanup");
        marks[1]=null;
        Destroy(registry);
        if(Alive(MainGameObjectRegistry.Instance) || scans!=1 || active.Registered || registry.Contains("active"))
            throw new Exception("Late cleanup");
        if(!ReferenceEquals(registry.Find("other"),replacement) || !unrelated.Registered || !registry.Contains("inactive"))
            throw new Exception("Wrong owner");
        Destroy(active);
        // A late signal from the outgoing map cannot affect a new registry.
        var old=Registry();
        ImprintCleanup.Watch();
        var next=Registry();
        ImprintCleanup.Watch();
        var fresh=Bind(next,"active");
        ((Signal)old.OnDestroySignal).SafeInvoke();
        if(scans!=1 || !fresh.Registered || !ReferenceEquals(next.Find("active"),Owner(fresh)))throw new Exception("Replaced registry");
        Destroy(next);
        if(scans!=2 || fresh.Registered)throw new Exception("Duplicate or missing subscription");
        Destroy(fresh);
        Console.WriteLine("PASS original null registry reproduced, UI quit hook, early and late destroy, ownership and rollover");
    }
}
