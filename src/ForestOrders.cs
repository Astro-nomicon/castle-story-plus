using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Engine.Nature;
using Brix.External.Factories;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Network;
using Brix.Input;
using Brix.Legacy;
using Motus.Behavior;
using UnityEngine;
using UnityEngine.Networking;

// The low five bits belong to the stock resource filters. The remaining
// flags travel on the same per-project HarvestData update as those filters.
public static class ForestOrders
{
    const int Plant=32, Repeat=64, NoStumps=128;
    const int ResourcesMask=(int)NatureType.everything;
    static readonly HarvestProjectPlacementOptions options=new HarvestProjectPlacementOptions((NatureType)Plant);

    public static void BeginPlacement(){InputModeController.PlaceBeacon(Groupes.Harvest,options);}
    public static bool Placing { get {return InputModeController.HarvestBeingPlaced()==(NatureType)Plant;} }
    static int Bits(HarvestProject order)
    {
        var data=order ? order.GetComponent<HarvestData>() : null;
        return data ? (int)data.AcceptedTypes : 0;
    }
    public static bool IsForest(HarvestProject order){return (Bits(order)&Plant)!=0;}
    public static bool ShowCutTargets(bool selected,ZoneDeCoupe zone)
    {
        if(!selected)return false;
        var order=zone.project as HarvestProject;
        if(!IsForest(order))return true;
        // Initial UNet deserialization need not fire a filter-change signal.
        var plan=order.GetComponent<ForestZone>();
        if(!plan || plan.Order!=order)OnChanged(order);
        return false;
    }
    public static bool Continuous(HarvestProject order){return (Bits(order)&(Plant|Repeat))==(Plant|Repeat);}
    public static bool LeaveStumps(HarvestProject order){return (Bits(order)&NoStumps)==0;}
    public static void Toggle(HarvestProject order)
    {
        if(!order || !User.LocalUser || order.faction!=User.LocalUser.faction)return;
        User.LocalUser.GetComponent<UNetProjectCmd>().CallCmdHarvestToggleResource(order.gameObject,
            IsForest(order)?Repeat:NoStumps);
    }

    public static NatureType Filter(NatureType value)
    {
        return ((int)value&Plant)!=0 ? (NatureType)Plant : value&NatureType.everything;
    }
    public static NatureType Meta(NatureType value)
    {
        return Filter(value)==(NatureType)Plant ? NatureType.tree : value&NatureType.everything;
    }
    public static bool TreeWork(NatureType value){return ((int)value&(Plant|(int)NatureType.tree))!=0;}
    public static bool CanToggle(HarvestProject order,NatureType flag)
    {
        if(IsForest(order))return (int)flag==Repeat;
        return (int)flag==NoStumps || ((int)flag&~ResourcesMask)==0;
    }
    public static NatureType SetFilter(HarvestProject order,NatureType flags)
    {
        return IsForest(order) ? (NatureType)Bits(order) : (flags&NatureType.everything)|(NatureType)(Bits(order)&NoStumps);
    }
    public static bool SkipAuxiliary(Component provider)
    {
        return IsForest(provider.GetComponentInParent<HarvestProject>());
    }
    public static bool Cleanup(bool allowed,CleanUpGoalProvider provider,GameObject item)
    {
        if(!allowed)return false;
        var zone=provider.GetComponentInParent<ForestZone>();
        return !zone || !IsForest(zone.Order) || zone.BlocksPlanting(item);
    }
    // The game searches a sphere. The upper log of a pile over a stump
    // can be outside that sphere, even at the centre of a small order.
    // Only the query grows. Cleanup still filters by planned trunk cells.
    public static float CleanupRadius(float radius,CleanUpGoalProvider provider)
    {
        var zone=provider.GetComponentInParent<ForestZone>();
        return zone && zone.WaitingForLogs && IsForest(zone.Order) ? zone.LogRadius(radius) : radius;
    }
    public static void OnChanged(HarvestProject order)
    {
        if(!IsForest(order))return;
        var zone=order.GetComponent<ForestZone>();
        if(!zone)zone=order.gameObject.AddComponent<ForestZone>();
        zone.Bind(order);
    }
    public static void Preview(Beacon beacon)
    {
        if(!beacon || !Placing)return;
        var zone=beacon.GetComponent<ForestZone>();
        if(!zone)zone=beacon.gameObject.AddComponent<ForestZone>();
        zone.Show(beacon);
    }

    // Null leaves the original tree search in charge. For planting, give
    // Refresh its usual pooled set without scanning trees to discard them.
    public static HashSet<XYZ> Plan(TreeGoalProvider provider)
    {
        var order=provider.GetComponentInParent<HarvestProject>();
        if(!IsForest(order))return null;
        var zone=order.GetComponent<ForestZone>();
        if(!zone || zone.Order!=order){OnChanged(order);zone=order.GetComponent<ForestZone>();}
        HashSet<XYZ> positions;
        Brix.Utils.CollectionPool.Request(out positions);
        try{
            zone.Fill(provider.Balise,positions);
            return positions;
        }catch{
            Brix.Utils.CollectionPool.Dispose(positions);
            throw;
        }
    }

    internal static ForestZone Zone(TreeGoal goal)
    {
        var zone=goal ? goal.GetComponentInParent<ForestZone>() : null;
        // A pooled harvest project may have become a lumber order since
        // this component was attached. Never suppress normal tree cutting.
        return zone && IsForest(zone.Order) ? zone : null;
    }
    public static bool Valid(bool original,TreeGoal goal)
    {
        var zone=Zone(goal);
        return zone ? zone.Pending(goal.voxel.position) : original;
    }

    // Keep the native goal reservation and approach. The actual work can
    // contain two separate animations, each with its own cancellation point.
    static readonly WorkNodeGenerator<TreeGoal> sow=new WorkNodeGenerator<TreeGoal>{
        GetLocation=ForestLabor.Approach,
        UseCustomAnimation=true,
        CustomAnimation=delegate(Transform target,Labor worker){return Node.Empty;},
        LoopAction=false,
        WorkAction=ForestLabor.Perform,
        WorkInvalidCondition=Done,
        WorkDoneCondition=Done,
        ReleaseWhen=ReleaseNodeWhen.Ended|ReleaseNodeWhen.Invalid
    };
    public static Node PlantWork(TreeGoal goal,Labor worker)
    {
        return Zone(goal) ? sow.BuildNode(goal,worker) : null;
    }
    public static StaticNode EndScan(FailException reason,Labor worker)
    {
        var order=worker.Project as HarvestProject;
        return IsForest(order) && RtsMode.CanPlant(worker,order) ? Node.Break() : Node.Fail(reason);
    }
    public static SearchPathRequest.BranchEvaluator PlantingPath(Func<XYZ,bool> presence,
        bool climb,bool forest,bool breaking,SearchPathRequest request)
    {
        return new ForestLabor.Branches(presence,climb,forest,breaking,request);
    }
    static bool Done(TreeGoal goal,Labor worker)
    {
        var zone=Zone(goal);
        return !zone || !RtsMode.CanPlant(worker,zone.Order) || !zone.Pending(goal.voxel.position);
    }
}
