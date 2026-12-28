using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Semantique;
using Motus.Behavior;
using UnityEngine;
using Key = Brix.External.Factories.Factory.AssetKey;

public static class ClaimsProbe
{
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static readonly BuildGoal plan = Empty<BuildGoal>();
    static readonly Recepteur target = Empty<Recepteur>(), hands = Empty<Recepteur>();
    static readonly GameObject board = Empty<GameObject>(), metal = Empty<GameObject>();
    static readonly Apparence boardItem = Empty<Apparence>(), metalItem = Empty<Apparence>();
    static readonly FieldInfo state = typeof(BuildGoal).GetField("cspBuildClaims", flags);
    static readonly MethodInfo pickup = typeof(BuildGoal).GetMethod("<GetWorkNode>m__3", flags);
    static readonly MethodInfo store = typeof(BuildGoal).GetMethod("<GetWorkNode>m__4", flags);
    static int limit, tests;
    static GameComponent picked;
    static Labor released;
    static bool host = true;

    sealed class Board : IDescriptor {
        public Ressource Principale { get { return new PlankBlock(); } }
        public Description Description { get { return new Description(Principale); } }
        public GameObject GameObject { get { return board; } }
        public IGameComponent GameComponent { get { return boardItem; } }
        public Key AssetKey { get { return null; } }
    }

    // Replace only scene and movement bindings. Tasks, inventories, resource
    // classes and the patched build delegates come from the test assemblies.
    public static bool Active() { return host; }
    public static bool Released(object o) { return o == null || ReferenceEquals(o, released); }
    public static bool Present(object obj) { return obj != null; }
    public static GameComponent ComponentOf(GameObject o) { return ReferenceEquals(o, board) ? boardItem : metalItem; }
    public static Ressource Material(object o) {
        return ReferenceEquals(o, board) || ReferenceEquals(o, boardItem) ? (Ressource)new PlankBlock() : new Iron();
    }
    public static Goal GoalOf(object o) { return plan; }
    public static Recepteur Receiver(object o) { return ReferenceEquals(o, plan) ? target : hands; }
    public static Recepteur Parent(object o) { return null; }
    public static Apparence Appearance(GameComponent o) { return (Apparence)o; }
    public static bool Carries(object o, GameObject item) { return false; }
    public static bool Fits(Recepteur r, IDescriptor item) { return r.CurrentCapacity.Value(item.Principale) > 0; }
    public static GameObject Find(Labor w, object filter) {
        var desc = filter is Recepteur ? ((Recepteur)filter).CurrentCapacity : (Description)filter;
        if (desc.Value(typeof(PlankBlock)) > 0) return board;
        return desc.Value(typeof(Iron)) > 0 ? metal : null;
    }
    public static StaticNode Pickup(Labor w, GameComponent item, int count) { picked = item; limit = count; return null; }
    public static Node Vanilla(Labor w, Recepteur r, int n) { limit = -2; return null; }
    public static Node Store(Labor w, GameComponent t) { limit = -3; return null; }
    public static StaticNode Failure() { limit = -1; return null; }

    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); tests++; }
    static Labor NewWorker() {
        var w = Empty<Labor>();
        w.CurrentTask = Empty<Task>();
        w.CurrentTask.Worker = w;
        return w;
    }
    static void Capacity(Recepteur r, int boards, int iron) {
        var d = new Description();
        d.Add(new PlankBlock { valeur=boards });
        d.Add(new Iron { valeur=iron });
        typeof(Recepteur).GetField("_currentCapacity",flags).SetValue(r,d);
    }
    static void Start(int boards, int iron) {
        state.SetValue(plan,null);
        Capacity(target, boards, iron);
        Capacity(hands, 4, 2);
        typeof(Recepteur).GetField("_storedItems",flags).SetValue(hands, new HashSet<IDescriptor>());
    }
    static object State { get { return state.GetValue(plan); } }
    static void Fetch(Labor w, GameComponent item, int count) {
        limit = 0;
        picked = null;
        pickup.Invoke(null,new object[]{ plan, w });
        Check(ReferenceEquals(picked,item) && limit==count, "pickup count " + limit + ", expected " + count);
    }
    public static void Main() {
        var a = NewWorker();
        var b = NewWorker();
        var c = NewWorker();
        Start(1,0);
        Fetch(a,boardItem,1);
        Check(BuildClaims.AllInTransit(plan,State),"all reserved must report busy");
        for (int i=0; i<4; i++) Check(ReferenceEquals(BuildClaims.Find(NewWorker(), target, State),null),"last plank");
        Fetch(b,null,-1);
        Check(target.CurrentCapacity.Value(typeof(PlankBlock))==1,"changed real capacity");
        BuildClaims.End(State,a.CurrentTask);
        Fetch(b,boardItem,1);

        Start(1,2);
        Fetch(a,boardItem,1);
        Check(!BuildClaims.AllInTransit(plan,State),"unreserved metal");
        Fetch(b,metalItem,2);
        Fetch(c,null,-1);
        Check(ReferenceEquals(BuildClaims.Find(c, target, null), board),"another blueprint");

        Start(5,0);
        Fetch(a,boardItem,4);
        Fetch(b,boardItem,1);
        Fetch(c,null,-1);
        var abandoned = a.CurrentTask;
        a.CurrentTask = NewWorker().CurrentTask;
        a.CurrentTask.Worker = a;
        Fetch(a,boardItem,4);
        BuildClaims.End(State,abandoned);
        Fetch(c,null,-1);

        Start(4,0);
        Fetch(a,boardItem,4);
        Capacity(target,2,0);
        int take=4;
        Check(BuildClaims.BeforeTake(a,boardItem,ref take,State) && take==2,"shrink on arrival");
        Capacity(target,0,0);
        Check(!BuildClaims.BeforeTake(a,boardItem,ref take,State),"manual delivery");

        Start(5,0);
        Fetch(a,boardItem,4);
        hands.StoredItems.Add(new Board());
        hands.StoredItems.Add(new Board());
        store.Invoke(null,new object[]{ plan, a });
        Check(limit==-3,"direct storage node");
        Fetch(b,boardItem,3);
        Fetch(c,null,-1);
        b.CurrentTask=null;
        Fetch(c,boardItem,3);
        released=c;
        Fetch(NewWorker(),boardItem,3);
        Start(5,0);
        hands.CurrentCapacity.Add(new Encombrement { valeur=4 });
        boardItem.description=new Description(new Encombrement { valeur=2 });
        Fetch(a,boardItem,2);
        host=false;
        Fetch(a,null,-2);
        Console.WriteLine("PASS {0} material reservation checks",tests);
    }
}
