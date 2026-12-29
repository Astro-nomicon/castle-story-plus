using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Semantique;
using UnityEngine;
using Jobs = System.Collections.Generic.List<Brix.Game.AI.IOperable<Brix.Game.AI.Labor>>;

// Use the compiled rules, injected save fields and native AutonomyStatus.
// Only the scene, available goals, worker inventory and timing are synthetic.
public static class Roles
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static readonly Faction team = Empty<Faction>();
    static readonly Labor w = Empty<Labor>();
    static readonly Labor partner = Empty<Labor>();
    static readonly IdleProject idle = Empty<IdleProject>();
    static readonly BuildProject build = Empty<BuildProject>();
    static readonly RepairProject repair = Empty<RepairProject>();
    static readonly HarvestProject harvest = Empty<HarvestProject>();
    static readonly ForestZone zone = Empty<ForestZone>();
    static readonly CleanupProject clean = Empty<CleanupProject>();
    static readonly CatapultOperations gun = Empty<CatapultOperations>();
    static readonly GameObject marker = Empty<GameObject>();
    static readonly CraftingStation bench = (CraftingStation)FormatterServices.GetUninitializedObject(
        typeof(Labor).Assembly.GetType("Brix.Game.Components.Workbench",true));
    static readonly MethodInfo apply = typeof(RtsMode).GetMethod("Apply", BindingFlags.Static|BindingFlags.NonPublic);
    static readonly MethodInfo refresh = typeof(Labor).GetMethod("RefreshAvailableProjects",Flags);
    static readonly FieldInfo post = typeof(Labor).GetField("CSP_Post",Flags);
    static readonly FieldInfo duty = typeof(Labor).GetField("CSP_Duty",Flags);
    static readonly FieldInfo orders = typeof(BaseLabor).GetField("InstructionQueue",Flags);
    static Project project = idle;
    static Project otherProject;
    static bool denyOnce;
    static IOperable<Labor> station;
    static Component assigned;
    static AutonomyStatus autonomy = AutonomyStatus.FreeAgent;
    static int checks, goals=1, queue=1;
    static int teamReads, positionReads, materialReads;
    static readonly Transform workerPosition=Empty<Transform>();
    static readonly HashSet<CleanUpGoal> logGoals=new HashSet<CleanUpGoal>(new ByReference());
    sealed class ByReference : IEqualityComparer<CleanUpGoal> {
        public bool Equals(CleanUpGoal a,CleanUpGoal b) { return ReferenceEquals(a,b); }
        public int GetHashCode(CleanUpGoal g) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(g); }
    }
    static int logs {
        get { return logGoals.Count; }
        set {
            logGoals.Clear();
            for(int i=0;i<value;i++)logGoals.Add(Empty<CleanUpGoal>());
        }
    }
    static bool host=true, alive=true, holding, bolt, pending, editing, uncommitted, isWorker=true;
    static float clock=10;
    static bool waitingOutput;
    static bool planting;
    static GameObject place = Empty<GameObject>();
    static GameObject repairPlace = Empty<GameObject>();
    static GameObject harvestPlace = Empty<GameObject>();

    public static bool Active() { return host; }
    public static Transform TransformOf(Component obj) { return Same(obj,w) ? workerPosition : null; }
    public static Vector3 Position(Transform tr) {
        if(!Same(tr,workerPosition))return new Vector3(41,0,0);
        positionReads++;
        return Vector3.zero;
    }
    public static Brix.Legacy.Beacon Beacon(Project p) { return null; }
    public static ProjectDatabase Database(Faction faction) { return null; }
    public static void Available(ProjectDatabase db,Jobs list,Labor subject) {
        list.AddRange(new Jobs{build,repair,harvest,clean,bench,gun});
    }
    public static void Sort(Jobs list,Func<IOperable<Labor>,Labor,float> score,Labor subject) { }
    public static bool Worker(Labor subject) { return isWorker; }
    public static Faction Team(object obj) { teamReads++;return team; }
    public static Labor[] Units() { return new []{w}; }
    public static bool Present(object obj) { return obj!=null; }
    public static bool Same(object a, object b) { return ReferenceEquals(a,b); }
    public static bool Different(object a, object b) { return !Same(a,b); }
    public static AutonomyStatus Autonomy(Labor subject) { return autonomy; }
    public static void SetAutonomy(Labor subject,AutonomyStatus value) { autonomy=value; }
    public static float Clock() { return clock; }
    public static Project Current(Labor subject) { return Same(subject,w) ? project : otherProject; }
    public static IOperable<Labor> Operable(Labor subject) { return station; }
    public static IdleProject Idle(Faction faction) { return idle; }
    public static void Leave(Labor subject) { station=null; }
    public static void Reserve(Labor subject) {
        if (Same(subject,w)) project=idle;
        else otherProject=idle;
    }
    public static void Cancel(Labor subject) { }
    public static bool Accepts(Project site,Labor subject) { return true; }
    public static bool Hire(object obj,Labor subject) {
        if (denyOnce && Same(subject,partner)) { denyOnce=false; return false; }
        if (!(obj is Project)) station=(IOperable<Labor>)obj;
        else if (Same(subject,w)) project=(Project)obj;
        else otherProject=(Project)obj;
        return true;
    }
    public static Labor Operator(object obj) { return null; }
    public static bool Alive(object obj) { return alive; }
    public static bool Ready(Project p) { return !editing; }
    public static int Count(Project p) { return goals; }
    public static bool HasGoals(Project p) { return goals>0; }
    public static bool Uncommitted(Project p) { return uncommitted; }
    public static bool IsForest(HarvestProject p) { return planting && Same(p,harvest); }
    public static ForestZone Zone(Component p) { return Same(p,harvest) ? zone : null; }
    public static bool Blocked(ForestZone z) { return logs>0; }
    public static bool HasSites(ForestZone z) { return goals>0; }
    public static bool Editing(Project p) { return editing; }
    public static Thought ThoughtOf(Labor subject) { return null; }
    public static Ressource Material(GameObject obj) { materialReads++;return new WoodBlock(); }
    public static Recepteur Bag(object obj) { return null; }
    public static bool IsEmpty(Recepteur obj) { return !holding; }
    public static bool HasBolt(Labor subject) { return bolt; }
    static ProjectPriority.Bias priority;
    static bool hasSupply, nativeJob;
    public static bool HandsFree(Labor subject) { return isWorker && station==null && !holding && !bolt; }
    public static ProjectPriority.Bias Bias(IOperable<Labor> job) { return priority; }
    public static OrderPackage<Labor> Resupply(Labor subject,bool lowOnly) {
        if(!lowOnly)throw new Exception("ordinary errand promoted");
        return hasSupply ? OrderPackage<Labor>.Empty : null;
    }
    public static Motus.Behavior.Node NativeJob(IOperable<Labor> job,Labor subject,Var<OrderPackage<Labor>> output) {
        nativeJob=true;
        return null;
    }
    public static int Queue(CraftingStation s) { return queue; }
    public static bool WorkLeft(CraftingStation s,Labor subject) { return pending; }
    public static bool AutoStore(CraftingStation s) { return true; }
    public static bool Pickup(CraftingStation s,out GameObject item) {
        item=waitingOutput?marker:null;
        return waitingOutput;
    }
    public static GameObject Location(Component obj) {
        if (obj is Goal) return marker;
        if (Same(obj,repair)) return repairPlace;
        if (Same(obj,harvest)) return harvestPlace;
        assigned=obj;
        return place;
    }
    public static Project ProjectAt(GameObject pos) {
        if(Same(pos,harvestPlace))return harvest;
        return Same(pos,repairPlace) ? repair : assigned as Project;
    }
    public static CatapultOperations GunAt(GameObject pos) { return assigned as CatapultOperations; }
    public static CraftingStation BenchAt(GameObject pos) { return assigned as CraftingStation; }

    static void Check(bool success, string reason) {
        if (!success) throw new Exception(reason+" at check "+(checks+1));
        checks++;
    }
    static void SetRules(int value) { apply.Invoke(null,new object[]{team,value}); }
    static void Role(int expected,string reason) {
        Check((int)duty.GetValue(w)==expected,reason);
        Check(RtsMode.General(w)==(expected==0 && isWorker),reason+" / general");
        Check((post.GetValue(w)!=null)==(expected==2),reason+" / post");
    }
    static Jobs Filter() {
        var jobs=new Jobs{idle,build,repair,harvest,clean,bench,gun};
        RtsMode.Filter(w,jobs);
        return jobs;
    }
    static Jobs NativeFilter() {
        var jobs=new Jobs();
        refresh.Invoke(w,new object[]{jobs});
        return jobs;
    }
    static bool Only(object target) {
        var jobs=Filter();
        return jobs.Count==1 && Same(jobs[0],target);
    }
    static void Assign(Project p) {
        station=null;
        project=p;
        RtsMode.Ordered(w,AutonomyStatus.LockedToOperable);
    }
    static void WaitForWork() {
        Filter();
        clock+=3;
        Filter();
    }
    static void CheckPlanting() {
        var status=typeof(RtsMode).GetMethod("Status",BindingFlags.NonPublic|BindingFlags.Static);
        Func<int> display=delegate{return (ushort)status.Invoke(null,new object[]{w});};
        var tree=Empty<TreeGoal>();
        var log=Empty<CleanUpGoal>();
        planting=true;
        logs=0;goals=1;
        Check(!NativeFilter().Contains(harvest),"a general worker cannot start a forest");
        logs=1;
        Check(NativeFilter().Contains(harvest),"a general worker can clear a blocked trunk");
        project=harvest;
        Check(RtsMode.Evaluate(harvest,log,w) && !RtsMode.Evaluate(harvest,tree,w) &&
            !RtsMode.CanPlant(w,harvest),"a temporary log carrier cannot sow");
        w.Activity=Activity.Working;
        Check((display()&255)==16,"carrier label");
        Assign(harvest);
        w.Activity=Activity.Idle;
        Check((display()&255)==15,"planter label");
        Check(RtsMode.Evaluate(harvest,tree,w) && !RtsMode.Evaluate(harvest,log,w) &&
            RtsMode.CanPlant(w,harvest),"an assigned planter does not haul logs");
        Check(display()==15+(17<<8),"waiting for logs");
        WaitForWork(); Role(2,"keep planter until logs are moved");
        goals=2;
        w.Activity=Activity.Working;
        Check(display()==15+(14<<8),"another site is available");
        w.Activity=Activity.Idle;
        goals=logs=0;
        Check(display()==15+(16<<8),"waiting for space");
        editing=true;
        Check(display()==15+(12<<8),"area editing takes priority");
        editing=false;
        clock+=600;
        WaitForWork(); Role(2,"empty continuous forest");
        goals=1;
        Check(Only(harvest) && RtsMode.CanPlant(w,harvest),"resume planting when space opens");
        RtsMode.Direct(w);
        Check(!RtsMode.CanPlant(w,harvest) && !RtsMode.Evaluate(harvest,tree,w),"late animation after direct order");
        Assign(build);
        Check(!RtsMode.CanPlant(w,harvest) && !RtsMode.Evaluate(harvest,tree,w),"switch to another project");
        Assign(harvest);
        RtsMode.DismissHarvest(w);
        Role(0,"crew released by forest completion or deletion");
        Check(autonomy==AutonomyStatus.FreeAgent && !RtsMode.CanPlant(w,harvest),"no lock after pooled project reuse");
        project=idle;
        planting=false;
    }
    // Invoke the patched callback itself, after its normal eligibility scan.
    // The local route fixture separately exercises both route implementations.
    static bool Supplies(IOperable<Labor> job) {
        nativeJob=false;
        var result=Empty<Var<OrderPackage<Labor>>>();
        typeof(Labor).GetField("_projectInstruction",Flags).SetValue(w,result);
        typeof(Labor).GetMethod("<SendProjectInstruction>m__18",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,new object[]{w,job});
        bool supply=Same(result.Get(),OrderPackage<Labor>.Empty);
        Check(nativeJob!=supply,"exactly one job selected");
        return supply;
    }
    static void CheckResupply() {
        var racks=(List<BallistaRack>)typeof(BallistaRack).GetField("All",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        var q=new Queue<IOrderPackage>();
        orders.SetValue(w,q);
        hasSupply=true;
        w.Activity=Activity.Idle;
        Check(!Supplies(bench),"no gun");
        racks.Add(Empty<BallistaRack>());
        Check(Supplies(bench) && Supplies(clean),"free worker can resupply before taking a new job");
        Check(!Supplies(gun) && !Supplies(idle),"operator and idle logistics retain their own paths");
        foreach(var bias in new[]{ProjectPriority.Bias.Medium,ProjectPriority.Bias.High,ProjectPriority.Bias.Locked}){
            priority=bias;
            Check(!Supplies(clean),"explicit project priority "+bias);
        }
        priority=ProjectPriority.Bias.Low;
        hasSupply=false;
        Check(!Supplies(bench),"native job if route unavailable");
        hasSupply=true;
        host=false;
        Check(!Supplies(bench),"client never decides");
        host=true;
        q.Enqueue(null); Check(!Supplies(bench),"preserve queued orders"); q.Clear();
        w.Activity=Activity.Working; Check(!Supplies(bench),"active work");
        w.Activity=Activity.Fighting; Check(!Supplies(bench),"combat");
        w.Activity=Activity.Idle;
        w.PendingTask=Empty<Task>(); Check(!Supplies(bench),"pending work"); w.PendingTask=null;
        station=bench; Check(!Supplies(clean),"working station"); station=null;
        project=build; Check(!Supplies(clean),"existing project"); project=idle;
        holding=true; Check(!Supplies(bench),"hands occupied"); holding=false;
        bolt=true; Check(!Supplies(bench),"already carrying a bolt"); bolt=false;
        autonomy=AutonomyStatus.LockedToOperable;
        Check(!Supplies(bench),"native manual lock");
        autonomy=AutonomyStatus.FreeAgent;
        SetRules(1);
        Check(Supplies(clean),"RTS general labor");
        RtsMode.Direct(w);
        Check(!Supplies(clean),"RTS manual wait");
        Assign(build);
        project=idle;
        autonomy=AutonomyStatus.FreeAgent;
        Check(!Supplies(clean),"temporary loss of assigned RTS project");
        RtsMode.Ordered(w,AutonomyStatus.FreeAgent);
        SetRules(0);
        racks.Clear();
    }
    static void CheckTransfers() {
        var q = new Queue<IOrderPackage>();
        orders.SetValue(w,q);
        orders.SetValue(partner,new Queue<IOrderPackage>());
        Assign(build);
        otherProject=repair;
        RtsMode.Ordered(partner,AutonomyStatus.LockedToOperable);
        Check(RtsMode.Transfer(w,partner),"compatible assignments");
        q.Enqueue(null);
        Check(!RtsMode.Transfer(w,partner),"do not exchange queued orders");
        q.Clear();
        bolt=true;
        Check(!RtsMode.Transfer(w,partner),"do not exchange a reserved bolt");
        bolt=false;
        Check(!RtsMode.Exchange(false,w,partner) && Same(project,build) && Same(otherProject,repair),
              "respect native transfer rejection");
        denyOnce=true;
        Check(!RtsMode.Exchange(true,w,partner) && Same(project,build) && Same(otherProject,repair),
              "failed handoff restores both crews");
        Check(Same(post.GetValue(w),place) && Same(post.GetValue(partner),repairPlace),"rollback preserves saved posts");
        Check(RtsMode.Exchange(true,w,partner) && Same(project,repair) && Same(otherProject,build),
              "exchange admitted workers");
        Check(Same(post.GetValue(w),repairPlace) && Same(post.GetValue(partner),place),"posts follow exchanged tasks");
        RtsMode.Direct(partner);
        Check(!RtsMode.Transfer(w,partner),"manual worker never selected");
    }
    public static int Main() {
        try { Run(); return 0; }
        catch (Exception ex) { Console.WriteLine("After {0} checks: {1}",checks,ex); return 1; }
    }
    static void CheckGoalFilter(){
        var landscape=Empty<LandscapeProject>();
        var goal=Empty<LandscapeGoal>();
        var pickup=Empty<CleanUpGoal>();
        var fix=Empty<RepairGoal>();
        teamReads=0;
        bool ok=true;
        for(int i=0;i<10000;i++)
            ok &= RtsMode.Evaluate(landscape,goal,w) && RtsMode.Evaluate(clean,pickup,w) && RtsMode.Evaluate(repair,fix,w);
        Check(ok && teamReads==0,"unaffected goals should bypass the faction lookup, reads "+teamReads);
    }
    // Measure the compiled hot path, including any boxing inside reflection.
    // Warm up outside the sample. No timing threshold on a shared test PC.
    static int Query(Labor[] workers,TreeGoal tree,int rounds) {
        int hits=0;
        for(int round=0;round<rounds;round++)foreach(var worker in workers){
            if(RtsMode.Evaluate(harvest,tree,worker))hits++;
            if(RtsMode.General(worker))hits++;
            hits+=RtsMode.Radius(worker);
        }
        return hits;
    }
    static void CheckPolling(){
        var workers=new Labor[100];
        var tree=Empty<TreeGoal>();
        for(int i=0;i<workers.Length;i++){
            workers[i]=Empty<Labor>();
            // Same fields as those restored by the game's deserializer.
            if(i%2==0){
                duty.SetValue(workers[i],2);
                post.SetValue(workers[i],harvestPlace);
            }
        }
        foreach(int flags in new[]{0,67}){
            SetRules(flags);
            Query(workers,tree,10);
            var time=System.Diagnostics.Stopwatch.StartNew();
            long before=GC.GetAllocatedBytesForCurrentThread();
            int calls=Query(workers,tree,1000);
            long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
            time.Stop();
            Console.WriteLine("100 workers x 1000 queries, flags={0} bytes={1} ms={2}",flags,bytes,time.ElapsedMilliseconds);
            Check(calls==(flags==0?2:41)*100000,"assignment and radius after rules change");
            Check(bytes==0,"per-worker allocations during RTS polling");
        }
        SetRules(0);
    }
    static void Run() {
        var provider=Empty<CleanUpGoalProvider>();
        typeof(HarvestProject).GetField("CleanUpGoals",Flags).SetValue(harvest,provider);
        typeof(CleanUpGoalProvider).GetField("goals",Flags).SetValue(provider,logGoals);
        CheckPolling();
        CheckGoalFilter();
        Check(RtsMode.Evaluate(repair,Empty<BuildGoal>(),w),"normal repair project can build");
        Check(!RtsMode.Enabled(w) && Filter().Count==7,"vanilla filter");
        Check(NativeFilter().Count==7,"native free agent baseline");
        bolt=true;
        Check(NativeFilter().Count==0,"manual bolt waits for a destination in normal play");
        bolt=false;
        CheckResupply();
        SetRules(2 | (4<<4));
        Check(!RtsMode.Enabled(w) && RtsMode.Radius(w)==40 && NativeFilter().Count==1,
              "radius works independently of RTS");
        teamReads=positionReads=0;
        Check(Filter().Count==1 && teamReads==1 && positionReads==1,"one radius and position per project list");
        SetRules(2 | (5<<4));
        Check(Filter().Count==7,"all projects within expanded radius");
        SetRules(1);
        CheckGoalFilter();
        Role(0,"new worker");
        bolt=true;
        Check(NativeFilter().Count==0,"manual bolt waits for a destination in RTS");
        bolt=false;
        var open=Filter();
        Check(open.Count==4 && open.Contains(idle) && open.Contains(clean) && open.Contains(bench)
            && open.Contains(repair),"general labor whitelist");
        Check(NativeFilter().Count==open.Count,"native general labor filter");
        Check(RtsMode.Idle(1,w)==0 && RtsMode.Idle(2,w)==2 && RtsMode.Idle(3,w)==3,
              "suppress wandering but keep sitting and unloading");
        Check(!RtsMode.Evaluate(repair,Empty<BuildGoal>(),w),"repair is not automatic construction");
        Check(RtsMode.Evaluate(repair,Empty<RepairGoal>(),w),"repair goal");
        logs=100;
        materialReads=0;
        Check(Filter().Contains(harvest) && materialReads==1,"first available log qualifies a harvest project");
        logs=1;
        Check(RtsMode.Evaluate(harvest,Empty<CleanUpGoal>(),w),"general labor collects logs");
        Check(!RtsMode.Evaluate(harvest,Empty<TreeGoal>(),w),"general labor does not fell trees");
        Assign(harvest);
        Check(!RtsMode.Evaluate(harvest,Empty<CleanUpGoal>(),w),"woodcutter skips logs");
        Check(RtsMode.Evaluate(harvest,Empty<TreeGoal>(),w),"woodcutter can fell trees");
        goals=2;
        materialReads=0;
        WaitForWork();
        Check(materialReads==0,"too few cleanup goals to finish the order");
        Role(2,"keep woodcutter while trees remain");
        goals=1;
        WaitForWork();
        Role(0,"logging complete with loose logs left");
        CheckPlanting();

        RtsMode.Direct(w);
        Role(1,"direct order");
        autonomy=AutonomyStatus.FreeAgent;
        clock+=60;
        Check(Filter().Count==0 && RtsMode.Idle(2,w)==0,"manual wait survives native timer");
        Check(NativeFilter().Count==0,"native manual wait");
        Check(!RtsMode.AlreadyIn(true,w),"explicit reassignment allowed");
        RtsMode.Ordered(w,AutonomyStatus.FreeAgent);
        Role(0,"return to general labor");
        host=false;
        RtsMode.Direct(w);
        Role(0,"client does not alter duty");
        host=true;

        Assign(build);
        Role(2,"construction");
        Check(Only(build),"builder rejects competing jobs");
        SetRules(3 | (4<<4));
        Check(NativeFilter().Count==1 && Same(NativeFilter()[0],build),"radius cannot drop an explicit order");
        SetRules(1);
        project=idle;
        Check(Only(build) && Same(project,build),"rebind transient crew loss");
        clock+=90;
        Check(Only(build),"unfinished blueprint still holds assignment");
        goals=0;
        editing=true;
        WaitForWork(); Role(2,"editing");
        editing=false;
        uncommitted=true;
        WaitForWork(); Role(2,"uncommitted work");
        uncommitted=false;
        holding=true;
        var unload=Filter();
        Check(unload.Count==2 && unload.Contains(build) && unload.Contains(idle),"put away current load");
        WaitForWork(); Role(2,"cargo still in hands");
        holding=false;
        bolt=true;
        WaitForWork(); Role(2,"bolt in hands");
        bolt=false;
        Check(Only(build),"empty project grace period");
        clock+=1;
        goals=1;
        Check(Only(build),"next layer appeared");
        goals=0;
        clock+=10;
        Check(Only(build),"grace timer restarted");
        clock+=2.1f;
        Check(Filter().Count==0,"completion does not accept a side job in this tick");
        Role(0,"finished project");
        Check(Same(project,idle) && autonomy==AutonomyStatus.FreeAgent,"released native lock");
        Assign(build);
        RtsMode.Direct(w);
        Check(Filter().Count==0,"player movement interrupts construction");
        Role(1,"manual movement after assignment");
        Assign(build);
        alive=false;
        Filter();
        Role(0,"project removed");
        alive=true;

        station=bench;
        RtsMode.Ordered(w,AutonomyStatus.LockedToOperable);
        Check(Only(bench),"assigned station");
        WaitForWork(); Role(2,"repeat recipe");
        queue=0; pending=true;
        WaitForWork(); Role(2,"station output awaiting pickup");
        pending=false;
        waitingOutput=true;
        WaitForWork(); Role(2,"station output without a local stockpile");
        waitingOutput=false;
        WaitForWork(); Role(0,"station complete");
        station=bench;
        var leaveIdle=typeof(RtsMode).GetMethod("LeaveIdleStation",BindingFlags.NonPublic|BindingFlags.Static);
        pending=true;
        leaveIdle.Invoke(null,new object[]{w});
        Check(station!=null,"keep temporary crafter with another action");
        pending=false;
        leaveIdle.Invoke(null,new object[]{w});
        Check(station==null,"temporary crafter can haul the finished bolt");
        station=gun;
        RtsMode.Ordered(w,AutonomyStatus.LockedToOperable);
        WaitForWork(); Role(2,"gun remains staffed while waiting");
        RtsMode.Unstaff(w);
        Role(0,"operator relieved");
        station=null;
        Assign(build);
        isWorker=false;
        RtsMode.ProfessionChanged(w);
        Role(0,"soldier is not a general laborer");
        isWorker=true;
        SetRules(0);
        Check(!RtsMode.Enabled(w) && Filter().Count==7,"RTS disabled");
        SetRules(1);
        Role(2,"preserve existing native lock when RTS is enabled");
        CheckTransfers();
        Console.WriteLine("PASS {0} RTS role checks",checks);
    }
}
