using System;
using System.Collections.Generic;
using System.Reflection;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Semantique;
using UnityEngine;
using UnityEngine.Networking;

// All economic decisions are made on the simulation host. The extra fields
// belong to the same pooled components as their native save-game records.
public static class RtsMode {
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly FieldInfo rules=typeof(Faction).GetField("CSP_Rules",Fields);
    static readonly FieldInfo duty=typeof(Labor).GetField("CSP_Duty",Fields);
    static readonly FieldInfo post=typeof(Labor).GetField("CSP_Post",Fields);
    static readonly FieldInfo emptySince=typeof(Labor).GetField("CSP_EmptySince",Fields);
    static readonly FieldInfo error=typeof(Labor).GetField("CSP_Reason",Fields);
    static readonly FieldInfo logs=typeof(HarvestProject).GetField("CleanUpGoals",Fields);
    const int Free=0, Manual=1, Assigned=2;

    // Bits 0 and 1 control RTS and distance. Bits 4..7 are radius/10.
    // Ignore the old test build's stance in saves, never send it to peers.
    internal static bool Valid(int v) {
        return v>=0 && v<=255 && (v&12)==0 && (v>>4)<=12 && ((v&2)==0 || (v>>4)!=0);
    }
    public static int Range(int v) { return (v&2)==0 ? 0 : (v>>4)*10; }
    internal static Faction Local {
        get { var user=User.LocalUser;return user && user.faction && !user.faction.NetworkIsSpectator ? user.faction : null; }
    }
    internal static int Rules(Faction f) {
        if(!f || rules==null)return 0;
        int v=(int)rules.GetValue(f) & ~12;
        return Valid(v)?v:0;
    }
    static Faction Team(Labor w) {return w && w.affiliation ? w.affiliation.faction : null;}
    public static bool Enabled(Labor w) {return (Rules(Team(w))&1)!=0;}
    public static int Radius(Labor w) {return Range(Rules(Team(w)));}
    public static bool LocalEnabled(){return (Rules(Local)&1)!=0;}
    static int Role(Labor w){return (int)duty.GetValue(w);}
    static bool Worker(Labor w){return w && w.Profession!=null && w.Profession.IsWorker();}
    public static bool General(Labor w){return !Enabled(w) || (Worker(w) && Role(w)==Free);}
    static bool Real(Project p){return p && !(p is IdleProject) && p.IsStillAlive;}
    static void Set(Labor w,int role,Component where){
        duty.SetValue(w,role);
        post.SetValue(w,where ? where.gameObject : null);
        emptySince.SetValue(w,0f);
        error.SetValue(w,0);
    }

    internal static void Apply(Faction f,int v){
        if(!f || !Valid(v))return;
        int old=Rules(f);
        rules.SetValue(f,v);
        if(!NetworkServer.active || ((v^old)&1)==0)return;
        // Switching the policy leaves existing explicit assignments in place.
        foreach(var w in UnityEngine.Object.FindObjectsOfType<Labor>()){
            if(Team(w)!=f)continue;
            if((v&1)==0){
                RtsControls.Cancel(w);
                Set(w,Free,null);
                continue;
            }
            if(!Worker(w))continue;
            var op=w.Operable as Component;
            if(w.Autonomy==AutonomyStatus.LockedToOperable && (op || Real(w.Project)))
                Set(w,Assigned,op?op:w.Project);
            else if((int)w.Autonomy.Id<10)
                Set(w,Manual,null);
            else Set(w,Free,null);
        }
    }

    // Called only on the User branch in Labor.SendOrder. A single order is
    // different from a project assignment, even after its native timer expires.
    public static void Direct(Labor w){
        if(NetworkServer.active && Enabled(w) && Worker(w))Set(w,Manual,null);
    }
    // Unassigning through the idle crew used to set Autonomy only on the UI
    // peer. Go through the same faction-checked network command as assignments.
    public static bool ReturnCrew(){
        if(!LocalEnabled())return false;
        var idle=IdleProject.GetAlliedProject();
        if(idle)Brix.UI.UIGameActor.AssignSelectionToProject(idle);
        return true;
    }
    public static bool AlreadyIn(bool inside,Labor w){return inside && !Enabled(w);}
    // Explicit release uses IdleProject. Losing the destination in transit
    // must not free a worker another co-owner has assigned in the meantime.
    public static bool MissingProject(Labor w,Project project){return !project && Enabled(w);}
    public static bool NeedsSlot(Project project,Labor w){
        // The second owner may have issued the same order before the first
        // was acknowledged. Native Hire already accepts an existing member.
        return (!Enabled(w) || w.Project!=project) && project.IsFull();
    }
    // Native Hire forcibly evicts the existing operator. When co-owners
    // assign two workers to one bench, respect the first explicit assignment.
    public static bool AssignStation(CraftingStation station,Labor w){
        if(!station || !w || station.faction!=Team(w))return false;
        if(Enabled(w)){
            var other=station.Operator;
            if(other && other!=w && Role(other)==Assigned)return false;
            if(other==w)return true;
        }
        return station.Hire(w);
    }
    public static void Ordered(Labor w,AutonomyStatus state){
        w.Autonomy=state;
        if(!NetworkServer.active || !Enabled(w) || !Worker(w))return;
        if(state==AutonomyStatus.LockedToOperable){
            var obj=w.Operable as Component;
            if(obj || Real(w.Project)){
                RtsControls.Cancel(w);
                Set(w,Assigned,obj?obj:w.Project);
            }
        } else if(state==AutonomyStatus.FreeAgent){
            RtsControls.Cancel(w);
            w.LeaveOperation();
            w.AssignToIdle();
            w.Autonomy=AutonomyStatus.FreeAgent;
            Set(w,Free,null);
        }
    }
    public static void ProfessionChanged(Labor w){
        if(!NetworkServer.active || !Enabled(w))return;
        if(!Worker(w))Set(w,Free,null);
    }
    public static void Unstaff(Labor w){
        if(NetworkServer.active && Enabled(w))Set(w,Free,null);
    }
    public static bool Staff(CatapultOperations gun,Labor w){
        if(!Enabled(w) || BallistaRack.Present(gun))return false;
        if(!NetworkServer.active || !gun || Team(w)!=gun.affiliation.faction ||
           !Worker(w) || (gun.Operator && gun.Operator!=w))return true;
        if(gun.Operator!=w && !gun.Hire(w))return true;
        PinGun(gun,w);
        if(gun.CanBeWorkedBy(w))gun.CrankAndAimInstruction.Send(w,Labor.DecisionSource.Project);
        return true;
    }
    internal static void PinGun(CatapultOperations gun,Labor w){
        if(!Enabled(w))return;
        Set(w,Assigned,gun);
        w.Autonomy=AutonomyStatus.LockedToOperable;
    }
    static void Release(Labor w) {
        Set(w,Free,null);
        w.LeaveOperation();
        w.AssignToIdle();
        w.Autonomy=AutonomyStatus.FreeAgent;
    }

    // Exclude the logs from the lumberjack's remaining workload, but leave
    // individual trees, ore, plants and all other harvest goals with the crew.
    static int LogCount(HarvestProject p) {
        var provider=logs.GetValue(p) as CleanUpGoalProvider;
        if(!provider)return 0;
        int count=0;
        foreach(var goal in provider.Goals())
            if(goal && Apparence.PrincipaleOf(goal.gameObject) is WoodBlock)count++;
        return count;
    }
    // Check the saved assignment as well as native crew membership. A general
    // worker temporarily joins the same project to clear fallen logs.
    static bool AssignedTo(Labor w,Project p){
        return Role(w)==Assigned && (post.GetValue(w) as GameObject)==p.gameObject;
    }
    public static bool CanPlant(Labor w,HarvestProject order){
        return w && order && w.Project==order && (!Enabled(w) || AssignedTo(w,order));
    }
    // Native dismissal also runs when a project goes back into the pool.
    // Forget the post before the object can be reused for a different order.
    public static void DismissHarvest(Labor w){
        if(!NetworkServer.active || !w || !Enabled(w))return;
        var p=w.Project as HarvestProject;
        if(!p || !AssignedTo(w,p))return;
        Set(w,Free,null);
        if(w.Autonomy==AutonomyStatus.LockedToOperable)w.Autonomy=AutonomyStatus.FreeAgent;
    }
    public static bool Evaluate(Project p,Goal g,Labor w){
        if(!g || !Enabled(w))return true;
        if(p is HarvestProject){
            bool log=g is CleanUpGoal && Apparence.PrincipaleOf(g.gameObject) is WoodBlock;
            return log ? Role(w)==Free : AssignedTo(w,p);
        }
        // A repair beacon can also list unrelated construction blueprints.
        // Only a player-assigned repairer may build those.
        if(p is RepairProject && Role(w)==Free && g is BuildGoal)return false;
        return true;
    }
    static bool Empty(Project p) {
        if(!p.ReadyToAssignGoals() || p.HasUncommitedGoals())return false;
        var harvest=p as HarvestProject;
        // The forest planner closes a completed single pass. An empty goal
        // list can also mean a blocked trunk, a pending stump removal or a
        // continuous order waiting for a tree to be cut.
        if(harvest && ForestOrders.IsForest(harvest))return false;
        return harvest ? p.GoalCounts()<=LogCount(harvest) : !p.HasGoals();
    }
    // HasWorkFor can be false while a finished item has no reachable storage.
    // Bolts have a separate output buffer serviced by general workers.
    static bool AwaitingStorage(CraftingStation station) {
        GameObject item;
        return station.AutoStore && station.ProductionToPickup(out item) && item;
    }
    static bool Finished(Labor w,Component target) {
        var p=target as Project;
        var station=target as CraftingStation;
        bool empty=p ? Empty(p) : station && station.QueueCount==0 && !station.HasWorkFor(w) && !AwaitingStorage(station);
        if(!empty || !w.recepteur.IsEmpty() || BoltSupply.Holding(w)) {
            emptySince.SetValue(w,0f);
            return false;
        }
        // Providers can briefly be empty while the next quarry layer or
        // tunnel section is generated. Never release a whole crew on one poll.
        float since=(float)emptySince.GetValue(w);
        if(since<=0){emptySince.SetValue(w,Time.time);return false;}
        return Time.time-since>=2f;
    }
    internal static bool AllowedGeneral(Project p) {
        if(p is CleanupProject || p is RepairProject)return true;
        var hp=p as HarvestProject;
        return hp && LogCount(hp)>0;
    }
    static Component Target(Labor w){
        GameObject go=post.GetValue(w) as GameObject;
        if(!go || !go.activeInHierarchy)return null;
        var p=go.GetComponent<Project>();
        if(Real(p))return p;
        var gun=go.GetComponent<CatapultOperations>();
        if(gun)return gun;
        return go.GetComponent<CraftingStation>();
    }
    static bool Rebind(Labor w,Component item) {
        var op=item as IOperable<Labor>;
        var obj=item as GameComponent;
        if(op==null || !op.IsStillAlive || !obj || obj.faction!=Team(w))return false;
        var p=item as Project;
        if(p){
            if(w.Project!=p && !p.Hire(w))return false;
        }else if(w.Operable!=op){
            if(op.Operator && op.Operator!=w)return false;
            if(!op.Hire(w))return false;
        }
        if(w.Autonomy!=AutonomyStatus.LockedToOperable)w.Autonomy=AutonomyStatus.LockedToOperable;
        return true;
    }

    // Intersect the actual native candidate list, including its current job
    // and IdleProject entries. Explicit orders and combat have their own paths.
    public static void Filter(Labor w,List<IOperable<Labor>> work) {
        int settings=Rules(Team(w));
        bool rts=(settings&1)!=0;
        if((settings&3)==0 || !Worker(w))return;
        var state=w.Autonomy;
        bool auto=state.TakeOrdersFromAnyOperable;
        int role=rts ? Role(w) : Free;
        if(rts && role==Manual){
            work.Clear();
            if(Real(w.Project) && w.CurrentTask==null && w.PendingTask==null)w.AssignToIdle();
            return;
        }
        if(!auto && !state.TakeOrdersCurrentOperable)return;
        if(rts && role==Assigned){
            var target=Target(w);
            work.Clear();
            if(!target || !Rebind(w,target) || Finished(w,target)){
                Release(w);
                return;
            }
            work.Add((IOperable<Labor>)target);
            // No errands while blocked. Only put away an existing load.
            if(!(target is CatapultOperations) && !w.recepteur.IsEmpty()){
                var idle=IdleProject.GetMatchingProject(Team(w));
                if(idle)work.Add(idle);
            }
            return;
        }
        if(rts && Real(w.Project) && (!AllowedGeneral(w.Project) ||
            (w.Project.ReadyToAssignGoals() && !w.Project.HasGoals())))w.AssignToIdle();
        for(int i=work.Count-1;i>=0;i--){
            var job=work[i];
            if(job is IdleProject)continue;
            var obj=job as Component;
            var p=job as Project;
            if(!obj || (rts && !(job is CraftingStation) && !AllowedGeneral(job as Project)) ||
               (auto && (settings&2)!=0 && !RtsLogistics.Near(w,p && p.Balise ? p.Balise.transform.position : obj.transform.position)))
                work.RemoveAt(i);
        }
    }
    public static int Idle(int action,Labor w){
        if(!Enabled(w))return action;
        if(Role(w)==Manual)return 0;
        return action==1 ? 0 : action;
    }
    // With idle wandering disabled, a temporary crafter can keep the station
    // occupied indefinitely. Release it before looking for a hauling job.
    internal static void LeaveIdleStation(Labor w){
        var station=w.Operable as CraftingStation;
        if(station && General(w) && w.recepteur.IsEmpty() && !BoltSupply.Holding(w) && !station.HasWorkFor(w))
            w.LeaveOperation();
    }
    public static OrderPackage<Labor> Errand(Labor w){
        if(Enabled(w)){
            if(!General(w))return null;
            LeaveIdleStation(w);
            var order=RtsLogistics.Delivery(w);
            if(order!=null)return order;
        }
        return BoltSupply.Delivery(w);
    }
    // A transfer is valid only if both participants can also exchange their
    // assignments. Do not steal an operator, a manual order or a reserved bolt.
    static readonly FieldInfo queue=typeof(BaseLabor).GetField("InstructionQueue",Fields);
    public static bool Transfer(Labor a,Labor b){
        if(!a || !b || !Enabled(a))return true;
        if(a.Operable!=null || b.Operable!=null || Role(a)==Manual || Role(b)==Manual ||
           BoltSupply.Holding(a) || BoltSupply.Holding(b) ||
           ((Queue<IOrderPackage>)queue.GetValue(a)).Count!=0 || ((Queue<IOrderPackage>)queue.GetValue(b)).Count!=0)return false;
        if(a.Project==b.Project)return Role(a)==Role(b);
        return Real(a.Project) && Real(b.Project) && Role(a)==Assigned && Role(b)==Assigned &&
            Accepts(a.Project,b) && Accepts(b.Project,a);
    }
    static bool Accepts(Project p,Labor w){
        var provider=p.GetComponent<WorkForceProvider>();
        return provider && provider.Accepts(w);
    }
    public static bool Exchange(bool allowed,Labor a,Labor b){
        if(!allowed || !Enabled(a) || a.Project==b.Project)return allowed;
        Project first=a.Project,second=b.Project;
        // Transfer through the idle crew to free both slots even at capacity.
        a.AssignToIdle();b.AssignToIdle();
        if(!second.Hire(a) || !first.Hire(b)){
            a.AssignToIdle();b.AssignToIdle();
            first.Hire(a);second.Hire(b);
            return false;
        }
        Set(a,Assigned,second);Set(b,Assigned,first);
        a.Autonomy=b.Autonomy=AutonomyStatus.LockedToOperable;
        return true;
    }
    internal const int Wait=1,GeneralJob=2,Build=3,Repair=4,Cleanup=5,Harvest=6,Mine=7,
        Tunnel=8,Landscape=9,Workshop=10,Ballista=11,Catapult=12,ProjectJob=13,Command=14,
        Planting=15,HaulLogs=16;
    internal const int NeedStock=1,Path=2,NoSpace=3,Busy=4,NeedAmmo=5,NeedOrder=6,Processing=7,
        NoOrders=8,NeedHands=9,NeedTarget=10,Fighting=11,Editing=12,Trapped=13,Working=14,Deliver=15,
        NeedSite=16,NeedLogs=17;
    static int Reason(Thought t){
        if(t==null || t==Thought.None)return 0;
        if(t==Exceptions.CannotFindWhatINeedToPickUp.Thought || t==Exceptions.ToolUnfindable.Thought)return NeedStock;
        if(t==Exceptions.NoCorrespondingStorage.Thought || t==Exceptions.StorageBecameFull.Thought ||
           t==Exceptions.LookingForStorage.Thought || t==Exceptions.NullStorage.Thought)return NoSpace;
        if(t==Exceptions.PathException.CouldNotFindPath.thought || t==Exceptions.PathException.CantReachDestination ||
           t==Exceptions.CantReachTree.Thought)return Path;
        if(t==Exceptions.InventoryIsFull.Thought || t==Exceptions.BagTooFullToDig.Thought)return NeedHands;
        if(t==Exceptions.ObjectsIsBusy.Thought || t==Exceptions.ObjectIsInSomeoneElseBag.Thought)return Busy;
        if(t==Exceptions.GoalUnavailable.Thought || t==Exceptions.ProjectWithoutGoal.Thought)return NeedTarget;
        if(t==Exceptions.CantWorkNearEnemy.Thought)return Fighting;
        return 0;
    }
    public static void Detect(AIError problem,Labor w){
        if(problem==null || !Enabled(w) || Role(w)!=Assigned)return;
        int code=Reason(problem.thought);
        if(code!=0)error.SetValue(w,code);
    }
    public static void ClearError(Labor w){
        if(Enabled(w))error.SetValue(w,0);
    }
    static int TypeOf(Project p,Labor w){
        if(p is BuildProject)return Build;
        if(p is RepairProject)return Repair;
        if(p is CleanupProject)return Cleanup;
        if(p is HarvestProject){
            if(!ForestOrders.IsForest((HarvestProject)p))return Harvest;
            return Role(w)==Free ? HaulLogs : Planting;
        }
        if(p is MineProject)return Mine;
        if(p is TunnelProject)return Tunnel;
        if(p is LandscapeProject)return Landscape;
        return ProjectJob;
    }
    static int ForestWait(HarvestProject project){
        if(!project.ReadyToAssignGoals())return Editing;
        var zone=project.GetComponent<ForestZone>();
        if(!zone)return 0;
        if(zone.WaitingForLogs && project.GoalCounts()<=LogCount(project))return NeedLogs;
        return !zone.HasSites ? NeedSite : 0;
    }
    // A small code rather than a translated string crosses the network.
    internal static ushort Status(Labor w){
        if(!Worker(w))return 0;
        int job,reason=0;
        var p=w.Project;
        var gun=w.Operable as CatapultOperations;
        var station=w.Operable as CraftingStation;
        bool active=w.Activity==Activity.Working || w.PendingTask!=null;
        if(gun){
            var rack=gun.GetComponent<BallistaRack>();
            job=rack ? Ballista : Catapult;
            if(rack && !rack.AtControls(w))reason=Working;
            else if(rack ? rack.Count==0 && rack.Loaded==BoltKind.Empty : !gun.CatapultHasAmmo())reason=NeedAmmo;
        }else if(Role(w)==Manual)job=active?Command:Wait;
        else if(station)job=Workshop;
        else if(Real(p))job=TypeOf(p,w);
        else job=GeneralJob;
        if(job==Planting){
            // A rejected candidate can leave "busy" in the thought buffer
            // while the assigned worker is already sowing another site.
            if(w.Goal is TreeGoal)active=true;
            else if(!w.Goal && w.PendingTask==null && w.recepteur.IsEmpty())
                reason=ForestWait((HarvestProject)p);
        }
        if(w.Activity==Activity.Fighting)reason=Fighting;
        else if(reason==0 && active)reason=w.recepteur.IsEmpty() && !BoltSupply.Holding(w) ? Working : Deliver;
        else if(reason==0 && job!=Wait && job!=GeneralJob){
            reason=Reason(w.Thought);
            if(reason==0)reason=(int)error.GetValue(w);
            if(reason==0 && station)reason=AwaitingStorage(station) ? NoSpace : station.QueueCount==0 ? NoOrders :
                station.CurrentRecipe!=null && !station.CurrentRecipe.NeedsWork ? Processing : NeedStock;
            else if(reason==0 && gun)reason=NeedOrder;
            else if(reason==0 && Real(p))reason=p.Editing()?Editing:(!p.HasGoals()?NeedTarget:Busy);
        }
        return (ushort)(job+(reason<<8));
    }
}
