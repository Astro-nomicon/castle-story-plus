using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading;
using Brix.Game.AI;
using Brix.Game.AI.Pathfinding;
using Brix.Pathfinding;
using Brix.Pathfinding.Test;
using Requests=Brix.Utils.ObjectPool<Brix.Game.AI.SearchPathRequest>;
using Repaths=Brix.Utils.ObjectPool<Brix.Game.AI.DestinationRepathSearch>;
using Melee=Brix.Game.AI.Nodes.AttackInfo.SearchMeleeTarget;
using Melees=Brix.Utils.ObjectPool<Brix.Game.AI.Nodes.AttackInfo.SearchMeleeTarget>;
using Formation=Brix.Input.ContextualOrders.Formation;
using Formations=Brix.Utils.ObjectPool<Brix.Input.ContextualOrders.Formation>;

public static class PathCleanup
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Static;
    static readonly MethodInfo Destroy=typeof(TestPathfinding).GetMethod("OnDestroy",BindingFlags.Instance|BindingFlags.NonPublic);
    static readonly FieldInfo Test=typeof(PathUnroll).GetField("TestPathfinding",Flags);
    static readonly FieldInfo Path=typeof(PathUnroll).GetField("Pathfinding",Flags);
    static readonly FieldInfo First=typeof(PathNodeRegistry).GetField("Iterator",Flags);
    static readonly FieldInfo Second=typeof(PathNodeRegistry).GetField("Iterator2",Flags);
    static readonly FieldInfo RandomIterator=typeof(Location).GetField("_branchIterator",Flags);
    static readonly FieldInfo RepathBuilder=typeof(DestinationRepathSearch).GetField("_pathBuilder",
        BindingFlags.NonPublic|BindingFlags.Instance);
    static readonly FieldInfo BuilderLod=typeof(PathDirectBuilder).GetField("PathLod",
        BindingFlags.NonPublic|BindingFlags.Instance);
    static object RepathLod(DestinationRepathSearch search) { return BuilderLod.GetValue(RepathBuilder.GetValue(search)); }
    static object FormationLod(Formation formation)
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var search=typeof(Formation).GetField("_search",flags).GetValue(formation);
        var path=(PathSearch)search.GetType().GetField("_pathSearch",flags).GetValue(search);
        return BuilderLod.GetValue(path.Builder);
    }

    static Melee MakeMelee(TestPathfinding owner)
    {
        // Simulate the cached builder without needing a live voxel presence.
        var item=Melees.Reserve();
        item.PathBuilder=new PathDirectBuilder(owner.terrainLod,null);
        return item;
    }
    static readonly List<WalkNode> Walk=(List<WalkNode>)typeof(DestinationResolver).GetField("LocationPool",Flags).GetValue(null);
    static readonly List<PathBranch> Branches=(List<PathBranch>)typeof(TerrainPathNode).GetField("_branches",Flags).GetValue(null);
    static TestPathfinding replacement;
    static int signals;

    static T Blank<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static void Check(bool ok,string message) { if(!ok)throw new Exception(message); }
    public static void Disconnected(object signal)
    {
        signals++;
        if(!ReferenceEquals(replacement,null))TestPathfinding.Instance=replacement;
    }

    static TestPathfinding Match()
    {
        var owner=Blank<TestPathfinding>();
        TestPathfinding.Instance=owner;
        owner.pathfinding=Blank<Pathfinding>();
        owner.terrainLod=new TestTerrainLod();
        owner.terrainLod.pathNodes=owner.TerrainNodes=new Dictionary<Brix.Engine.XYZ,TerrainPathNode>();
        RandomIterator.SetValue(null,owner.terrainLod.GetIterator());
        Test.SetValue(null,owner);
        Path.SetValue(null,owner.pathfinding);
        PathNodeRegistry.TerrainLod=owner.terrainLod;
        First.SetValue(null,owner.terrainLod.GetIterator());
        Second.SetValue(null,owner.terrainLod.GetIterator());
        Walk.Clear();
        Branches.Clear();
        Walk.Add(null);
        Branches.Add(default(PathBranch));
        return owner;
    }

    static void StillOwned(TestPathfinding owner)
    {
        Check(ReferenceEquals(Test.GetValue(null),owner) && ReferenceEquals(Path.GetValue(null),owner.pathfinding),
            "Unrelated unroll state changed");
        Check(ReferenceEquals(PathNodeRegistry.TerrainLod,owner.terrainLod) &&
            !ReferenceEquals(First.GetValue(null),PathBranchIterator.Empty) &&
            !ReferenceEquals(Second.GetValue(null),PathBranchIterator.Empty),"Unrelated LOD or iterators changed");
        Check(Walk.Count==1 && Branches.Count==1,"Scratch lists cleared outside the owner");
        var cached=(TestTerrainLod.BranchIterator)RandomIterator.GetValue(null);
        Check(cached!=null && ReferenceEquals(cached.PathLod,owner.terrainLod),"Unrelated location iterator changed");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference DetachedIndex()
    {
        var owner=Match();
        var current=(TestTerrainLod.BranchIterator)RandomIterator.GetValue(null);
        var index=owner.TerrainNodes;
        index.Add(default(Brix.Engine.XYZ),null);
        var weak=new WeakReference(index);
        var free=SearchPathRequest.Make();
        free.ResultPath=Blank<PathUnroll>();
        free.ResultPath.terrainLod=owner.terrainLod;
        free.Dispose();
        Check(free.TerrainLod==null && ReferenceEquals(free.ResultPath.terrainLod,owner.terrainLod),
            "Expected nested map reference in idle request");
        var idle=Repaths.Reserve();
        Repaths.Release(idle);
        Check(ReferenceEquals(RepathLod(idle),owner.terrainLod),
            "Expected cached LOD in repath builder");
        var combat=MakeMelee(owner);
        combat.Dispose();
        var formation=Formations.Reserve();
        Formations.Release(formation);
        Check(ReferenceEquals(BuilderLod.GetValue(combat.PathBuilder),owner.terrainLod) &&
            ReferenceEquals(FormationLod(formation),owner.terrainLod),"Expected cached combat and formation LODs");
        Destroy.Invoke(owner,null);
        SearchPathRequest item;
        Check(!Requests.TryReserve(out item),"Idle request still pooled");
        DestinationRepathSearch repath;
        Check(!Repaths.TryReserve(out repath),"Idle repath search still pooled");
        Check(!Melees.TryReserve(out combat) && !Formations.TryReserve(out formation),
            "Idle melee or formation search still pooled");
        Check(RandomIterator.GetValue(null)==null,"Random location retained map");
        Check(ReferenceEquals(current.PathLod.pathNodes,index) && index.Count==1,"Modified in-flight iterator or index");
        return weak;
    }

    static void CheckPool()
    {
        var old=Match();
        var owner=Match();
        var active=SearchPathRequest.Make();
        var running=Repaths.Reserve();
        var combat=MakeMelee(owner);
        var formation=Formations.Reserve();
        var idleCombat=MakeMelee(owner);
        var idleFormation=Formations.Reserve();
        idleCombat.Dispose();
        Formations.Release(idleFormation);
        var idle=Repaths.Reserve();
        Repaths.Release(idle);
        var free=SearchPathRequest.Make();
        var another=SearchPathRequest.Make();
        free.Dispose();
        another.Dispose();
        Destroy.Invoke(old,null);
        DestinationRepathSearch repath;
        Check(Repaths.TryReserve(out repath) && ReferenceEquals(repath,idle),"Stale owner drained new repath pool");
        Repaths.Release(repath);
        Melee other;
        Formation group;
        Check(Melees.TryReserve(out other) && ReferenceEquals(other,idleCombat),"Stale owner drained melee pool");
        Check(Formations.TryReserve(out group) && ReferenceEquals(group,idleFormation),"Stale owner drained formation pool");
        other.Dispose();
        Formations.Release(group);
        SearchPathRequest item;
        Check(Requests.TryReserve(out item) && ReferenceEquals(item,free),"Stale owner drained new map");
        item.Dispose();
        Destroy.Invoke(owner,null);
        Check(!Requests.TryReserve(out item),"Owner left free requests behind");
        Check(!Repaths.TryReserve(out repath),"Owner left free repath searches behind");
        Check(!Melees.TryReserve(out other) && !Formations.TryReserve(out group),"Idle melee or formation search retained");
        Check(ReferenceEquals(BuilderLod.GetValue(combat.PathBuilder),owner.terrainLod) &&
            ReferenceEquals(FormationLod(formation),owner.terrainLod),"Active melee or formation search changed");
        Check(ReferenceEquals(RepathLod(running),owner.terrainLod),
            "Active repath search changed");
        Check(active.Initialized && ReferenceEquals(active.TestPathfinding,owner) &&
            ReferenceEquals(active.TerrainLod,owner.terrainLod),"Active request changed");
        active.Dispose();
        Check(Requests.TryReserve(out item) && ReferenceEquals(item,active),"Late disposal changed");
        var next=Match();
        var freshGroup=Formations.Reserve();
        Check(ReferenceEquals(FormationLod(freshGroup),next.terrainLod),"Formation reused stale LOD");
        Formations.Release(freshGroup);
        var freshRepath=Repaths.Reserve();
        Check(ReferenceEquals(RepathLod(freshRepath),next.terrainLod),
            "New repath search reused a stale LOD");
        Repaths.Release(freshRepath);
        var fresh=SearchPathRequest.Make();
        Check(fresh.Initialized && ReferenceEquals(fresh.TerrainLod,next.terrainLod),"New map could not issue request");
        fresh.Dispose();
        Destroy.Invoke(next,null);
    }

    static void Main()
    {
        Brix.Utils.Threading.MainThread=Thread.CurrentThread;
        var owner=Match();
        var next=Blank<TestPathfinding>();
        replacement=next;
        Destroy.Invoke(owner,null);
        Check(ReferenceEquals(TestPathfinding.Instance,next),"Overwrote replacement owner");
        StillOwned(owner);
        replacement=null;

        owner=Match();
        var worker=new Thread(new ThreadStart(delegate{Destroy.Invoke(owner,null);}));
        worker.Start();
        worker.Join();
        Check(ReferenceEquals(TestPathfinding.Instance,null),"Original singleton reset skipped");
        StillOwned(owner);

        owner=Match();
        Brix.Utils.Threading.MainThread=null;
        Destroy.Invoke(owner,null);
        Check(ReferenceEquals(TestPathfinding.Instance,null),"No recorded main thread");
        StillOwned(owner);
        Brix.Utils.Threading.MainThread=Thread.CurrentThread;

        var partial=Blank<TestPathfinding>();
        TestPathfinding.Instance=partial;
        Destroy.Invoke(partial,null);
        Check(ReferenceEquals(TestPathfinding.Instance,null),"Partial loading teardown skipped");
        StillOwned(owner);

        var old=owner;
        owner=Match();
        TestPathfinding.Instance=old;
        Destroy.Invoke(old,null);
        StillOwned(owner);

        TestPathfinding.Instance=owner;
        Destroy.Invoke(owner,null);
        Check(ReferenceEquals(TestPathfinding.Instance,null) && ReferenceEquals(Test.GetValue(null),null) &&
            ReferenceEquals(Path.GetValue(null),null),"Owner retained");
        Check(ReferenceEquals(PathNodeRegistry.TerrainLod,PathLod.Empty) &&
            ReferenceEquals(First.GetValue(null),PathLod.Empty.GetIterator()) &&
            ReferenceEquals(Second.GetValue(null),PathLod.Empty.GetIterator()),"Registry did not return to startup state");
        Check(Walk.Count==0 && Branches.Count==0,"Stale scratch data");
        Check(RandomIterator.GetValue(null)==null,"Location iterator not reset");
        var later=Match();
        Destroy.Invoke(owner,null);
        StillOwned(later);
        Check(ReferenceEquals(TestPathfinding.Instance,later) && signals==7,"Disconnect order changed");
        var foreign=new TestTerrainLod().GetIterator();
        RandomIterator.SetValue(null,foreign);
        Destroy.Invoke(later,null);
        Check(ReferenceEquals(RandomIterator.GetValue(null),foreign),"Cleared another map's location iterator");

        owner=Match();
        RandomIterator.SetValue(null,null);
        Destroy.Invoke(owner,null);
        Check(RandomIterator.GetValue(null)==null,"Unexpected lazy initialization");

        owner=Match();
        var unrelated=new TestTerrainLod();
        PathNodeRegistry.TerrainLod=unrelated;
        Destroy.Invoke(owner,null);
        Check(RandomIterator.GetValue(null)==null && ReferenceEquals(PathNodeRegistry.TerrainLod,unrelated),
            "Location iterator cleanup must use its own LOD");

        CheckPool();
        var weak=DetachedIndex();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(!weak.IsAlive,"Isolated terrain index still reachable");
        Console.WriteLine("PASS PathCleanup owner, threads, LOD isolation, search, repath, melee, formation pools and index collection");
    }
}
