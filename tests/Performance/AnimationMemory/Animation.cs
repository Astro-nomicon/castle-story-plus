using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Engine;
using Board=Brix.Game.AI.Behaviors.AnimationEventBoard;
using Event=Brix.Game.AI.Behaviors.AnimationEvent;
using Obj=UnityEngine.Object;

public static class AnimationProbe
{
    static int calls,warnings;
    static float now;
    static Event modify;
    static VoxelSurface surface;
    public static bool Equal(Obj a,Obj b){return ReferenceEquals(a,b);}
    public static float Clock(){return now;}
    public static VoxelSurface Surface(XYZ voxel){return surface;}
    public static void Warn(object logger,object text){warnings++;}
    public static void Notify(object signal,Event evt) {
        calls++;
        if(ReferenceEquals(evt,modify))evt.SleepDelay=3f;
    }
    static T Create<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Check(bool ok,string context){if(!ok)throw new Exception(context);}
    static UNetAnimator owner;
    static UnityEngine.Animator received;
    static int receivedHash,blocks;
    public static bool Server(){return false;}
    public static UNetAnimator NetworkOf(UnityEngine.Animator animator){return owner;}
    public static int Hash(string name){return name.GetHashCode();}
    public static void SetFlag(UnityEngine.Animator target,int hash,bool value){
        received=target;receivedHash=hash;
    }
    public static void Layer(UNetAnimator target,int layer,bool value,float weight,float speed){
        Check(layer==2 && value,"Shield layer");
        blocks++;
    }
    static void CheckParameters(bool patched){
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        var network=typeof(AnimatorParameter).GetField("unetAnimator",flags);
        var animator=typeof(AnimatorParameter).GetField("Animator",flags);
        var first=new BoolParameter(0,Create<UnityEngine.Animator>(),"Old",true);
        var entry=BoolParameter.boolParamForID[0];
        owner=Create<UNetAnimator>();
        var source=Create<UnityEngine.Animator>();
        for(int i=0;i<1000;i++){
            var live=new BoolParameter(0,source,"SoftShieldBlock",true);
            Check(ReferenceEquals(network.GetValue(live),owner) && ReferenceEquals(animator.GetValue(live),source),"Live parameter owner");
        }
        new BoolParameter(1,source,"Second",true);
        var cached=BoolParameter.boolParamForID[0];
        Check(BoolParameter.HightestId==1 && BoolParameter.boolParamForID.Count==2 &&
              cached.ParameterString=="SoftShieldBlock" && first.ParameterString=="Old","ID mapping");
        Check(ReferenceEquals(entry,cached)==patched && (network.GetValue(cached)==null)==patched &&
              (animator.GetValue(cached)==null)==patched,"Cached owner");
        var client=Create<UNetAnimator>();
        var dest=Create<UnityEngine.Animator>();
        typeof(UNetAnimator).GetField("animator",flags).SetValue(client,dest);
        var update=typeof(UNetAnimator).GetMethod("stateChanged",flags);
        update.Invoke(client,new object[]{1UL});
        Check(ReferenceEquals(received,dest) && receivedHash==Hash("SoftShieldBlock") && blocks==1,"Received shield state");
        update.Invoke(client,new object[]{3UL});
        Check(ReferenceEquals(received,dest) && receivedHash==Hash("Second") && blocks==1,"Received second state");
    }
    static void TestName(int n) {
        surface=(VoxelSurface)n;
        var expected=Enum.GetName(typeof(VoxelSurface),surface);
        Check(Voxel.GetSurfaceName(surface)==expected && Voxel.GetSurfaceName(default(XYZ))==expected,"Surface "+n);
    }
    static void Main(string[] args) {
        CheckParameters(args[0]=="patched");
        for(int i=-100;i<101;i++)TestName(i);
        TestName(int.MaxValue);
        TestName(int.MinValue);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var board=Create<Board>();
        var field=typeof(Board).GetField("ExhaustionList",flags);
        var list=(IList)Activator.CreateInstance(field.FieldType);
        field.SetValue(board,list);
        var send=(Action<Obj>)Delegate.CreateDelegate(typeof(Action<Obj>),board,typeof(Board).GetMethod("NewEvent",flags));
        var tick=(Action)Delegate.CreateDelegate(typeof(Action),board,typeof(Board).GetMethod("BrixUpdate",flags));
        var a=Create<Event>();
        var b=Create<Event>();
        send(null);
        send(board);
        Check(warnings==2 && calls==0,"Invalid objects");
        send(a);
        send(a);
        Check(calls==2 && list.Count==0,"No cooldown");
        a.SleepDelay=2f;
        modify=b;
        send(a);
        send(b);
        send(a);
        send(b);
        Check(calls==4 && list.Count==2,"Ignore duplicates in both slots");
        now=2;
        tick();
        send(b);
        Check(calls==4 && list.Count==1,"SleepDelay changed during notification");
        now=3;
        tick();
        Check(list.Count==0,"Cooldown boundary");
        send(a);
        Check(calls==5 && list.Count==1,"Event can fire again");

        // Suppressed events must not create even a temporary closure or predicate.
        for(int i=0;i<100;i++){send(a);Voxel.GetSurfaceName(VoxelSurface.Grass);}
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++){send(a);Voxel.GetSurfaceName(VoxelSurface.Grass);}
        long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
        Check(calls==5 && list.Count==1,"Repeated duplicate");
        Check(args[0]=="patched" ? bytes==0 : bytes>0,"Unexpected allocation count "+bytes);
        Console.WriteLine("PASS {0}: 1000 flag registrations, owner references, client state and shield layer, 203 surfaces, event order and cooldown. 10000 duplicates and names: {1} bytes",args[0],bytes);
    }
}
