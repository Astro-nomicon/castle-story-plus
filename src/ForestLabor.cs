using System;
using Brix.Engine;
using Brix.Game.AI;
using Brix.Game.AI.KnowledgeSpace;
using Brix.Game.AI.Nodes;
using Brix.Game.AI.Pathfinding;
using Brix.Game.Components.Volumes;
using Brix.Game.Locomotion;
using Brix.Pathfinding;
using Motus.Behavior;
using UnityEngine;
using UnityEngine.Networking;

// Host-side work on one site. No Update or coroutine survives the job.
public sealed class ForestLabor : MonoBehaviour
{
    const float WorkSeconds=1.65f;
    Job current;
    public bool Active {get{return current!=null && current.WorkingNow;}}
    public XYZ Target {get{return current==null ? default(XYZ) : current.site;}}
    public bool Uprooting {get{return current!=null && current.uprooting;}}
    public float Elapsed {get{return Active ? Time.time-current.started : 0;}}
    public float Duration {get{return WorkSeconds;}}
    void OnDisable(){current=null;}

    // Keep the native goal's access mask and bounds. Exclude the trunk
    // itself even on bare ground, and prefer adjacent cells to the outer
    // ring of a felling goal. Never work from across a cliff.
    static int Distance(XYZ p,XYZ at)
    {
        int x=p.x-at.x,z=p.z-at.z,y=p.y-at.y;
        if(y < -1 || y>1 || (x==0 && z==0))return int.MaxValue;
        return x*x+z*z;
    }
    // A cut changes the region graph. The first job evaluation can happen
    // before the new goal is known, and a negative result sidelines the
    // assigned crew even after the regions reconnect. For nearby planting
    // sites let the actual pathfinder try a walkable approach. Retain the
    // native exclusions for routes already tried and found impassable.
    public static bool CanApproach(bool known,TreeGoal goal,Labor worker)
    {
        if(known)return true;
        if(!ForestOrders.Zone(goal) || !worker)return false;
        XYZ site=goal.voxel.position;
        if((worker.transform.position-site.ToVector3()).sqrMagnitude>12*12 ||
            Knowledge.Instance.knowledgeExcluder.AreExclusive(worker.gameObject,goal.gameObject,-1))return false;
        foreach(XYZ cell in goal.volume.GetCases(VProperty.access))
            if(Distance(site,cell)<=4 && PathNodeRegistry.At(cell)!=null)return true;
        return false;
    }
    sealed class PlantingLocation : ObjectLocation
    {
        readonly XYZ site;
        readonly int reach=4;
        public PlantingLocation(TreeGoal goal):base(goal.gameObject)
        {
            site=goal.voxel.position;
            foreach(XYZ cell in goal.volume.GetCases(VProperty.access)){
                if(Distance(site,cell)<=2 && PathNodeRegistry.At(cell)!=null){
                    reach=2;
                    break;
                }
            }
        }
        public override bool TargetReached(GameObject source,Vector3 position)
        {
            return Distance(site,XYZ.FromVector3(position))<=reach && base.TargetReached(source,position);
        }
    }
    internal static Location Approach(TreeGoal goal){return new PlantingLocation(goal);}

    // The normal "can walk in forest" threshold also permits breaking and
    // climbing. Admit just the forest fringe and retain the presence test.
    // The request and its evaluator are pooled together, so check the live
    // location instead of remembering the first use of the request.
    internal sealed class Branches : SearchPathRequest.BranchEvaluator
    {
        readonly SearchPathRequest request;
        public Branches(Func<XYZ,bool> presence,bool climb,bool forest,bool breaking,SearchPathRequest request)
            :base(presence,climb,forest,breaking){this.request=request;}
        public override bool CanCross(PathBranch branch)
        {
            if(branch.Type==PathBranch.BranchType.Forest && request.Location is PlantingLocation)
                branch=new PathBranch(branch.Node,PathBranch.BranchType.Full,branch.Weight);
            return base.CanCross(branch);
        }
    }

    internal static Node Perform(TreeGoal goal,Labor worker)
    {
        var zone=ForestOrders.Zone(goal);
        if(!NetworkServer.active || !zone || !RtsMode.CanPlant(worker,zone.Order))return Node.Empty;
        var owner=worker.GetComponent<ForestLabor>();
        if(!owner)owner=worker.gameObject.AddComponent<ForestLabor>();
        var job=new Job(owner,worker,goal,zone);
        owner.current=job;
        return Node.Sequence
            .Do((Func<Node>)job.Uproot)
            .Do((Func<Node>)job.Plant)
            .Finally(job.End).ToNode;
    }

    sealed class Job
    {
        readonly ForestLabor owner;
        readonly Labor worker;
        readonly TreeGoal goal;
        readonly ForestZone zone;
        public readonly XYZ site;
        public bool uprooting;
        public float started=-1;
        bool hit,finished,aborted;
        float deadline;

        public Job(ForestLabor owner,Labor worker,TreeGoal goal,ForestZone zone)
        {
            this.owner=owner;
            this.worker=worker;
            this.goal=goal;
            this.zone=zone;
            site=goal.voxel.position;
        }
        bool Assigned()
        {
            return !aborted && owner && owner.current==this && NetworkServer.active &&
                worker && worker.isActiveAndEnabled && goal && goal.isActiveAndEnabled &&
                worker.Goal==goal && goal.voxel.position==site && zone && zone.isActiveAndEnabled &&
                RtsMode.CanPlant(worker,zone.Order) && zone.Order.Balise && zone.Order.ReadyToAssignGoals() &&
                Distance(site,XYZ.FromVector3(worker.transform.position))<=4;
        }
        public bool WorkingNow {get{return started>=0 && !finished && Assigned();}}
        public void End(){if(owner && owner.current==this)owner.current=null;}

        public Node Uproot()
        {
            if(!Assigned() || !ForestTree.IsStump(site))return Node.Empty;
            return Node.Sequence
                .Do(Phase(true))
                .Do(Node.WaitForCondition(Removed)).ToNode;
        }
        bool Removed()
        {
            if(!Assigned())return true;
            // The axe can still be in Work for a few frames after DeBlock.
            // Don't count its closing motion as the start of the next swing.
            if(!ForestTree.IsStump(site) && worker.navigation.Locomotion.state!=Locomotion4.State.Work)return true;
            if(Time.time<deadline)return false;
            aborted=true;
            return true;
        }
        public Node Plant()
        {
            return Assigned() && !ForestTree.IsStump(site) ? Phase(false) : Node.Empty;
        }
        StaticNode Phase(bool stump)
        {
            if(!zone.Pending(site) || !worker.CanInteract(goal)){
                aborted=true;
                return Node.Empty;
            }
            uprooting=stump;
            hit=finished=false;
            started=-1;
            // A missing transition to Work must not reserve this site forever.
            deadline=Time.time+5f;
            // AnimationNodes handles tools, waits for idle, starts the
            // native motion, and stops it in its own finalizer. Repeated
            // hit events acknowledge the motion but never edit the map.
            var motion=AnimationNodes.Loop(Node.Do((Action)Hit),
                stump ? Working.WorkStates.Axe : Working.WorkStates.Harvest,goal.transform,worker);
            return Node.Sequence
                .Do(Node.Parallel.EndingCriteria(EndCriteria.WhenAnyDone)
                    .Do(motion).Do(Node.WaitForCondition(Complete)).ToNode)
                .Do((Action)Commit).ToNode;
        }
        void Hit(){hit=true;}
        bool Complete()
        {
            if(!Assigned() || Time.time>=deadline || ForestTree.IsStump(site)!=uprooting){
                aborted=true;
                return true;
            }
            if(worker.navigation.Locomotion.state!=Locomotion4.State.Work){
                if(started<0)return false;
                aborted=true;
                return true;
            }
            if(started<0)started=Time.time;
            finished=hit && Time.time-started>=WorkSeconds;
            return finished;
        }
        void Commit()
        {
            if(!finished || !Assigned() || !worker.CanInteract(goal) ||
               ForestOrders.Zone(goal)!=zone || ForestTree.IsStump(site)!=uprooting){
                aborted=true;
                return;
            }
            started=-1;
            finished=false;
            deadline=Time.time+2f;
            zone.Sow(site);
        }
    }
}
