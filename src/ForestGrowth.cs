using System;
using System.Collections.Generic;
using Brix.Engine;
using Brix.Legacy;
using UnityEngine;
using UnityEngine.Networking;

// One host clock per loaded map. A planting belongs to the terrain, not to
// the worker or the beacon (both can be released before the first sprout).
public sealed partial class ForestGrowth : MonoBehaviour
{
    const int NativeStage=4;
    const int Mature=8;
    const double HoursPerStage=24d/Mature;
    sealed class Plant
    {
        public double born;
        public int stage;
        public ForestTree tree;
    }

    static ForestGrowth current;
    TreeRegistry owner;
    readonly ForestClock clock=new ForestClock();
    internal readonly ForestSeedlings seedlings=new ForestSeedlings();
    internal readonly ForestNetwork sync=new ForestNetwork();
    readonly Dictionary<XYZ,Plant> growing=new Dictionary<XYZ,Plant>();
    readonly List<XYZ> done=new List<XYZ>();
    double hours,nextChange;
    float nextCheck;
    bool loading;

    // Called by both the sowing planner and woodcutting orders. A seed
    // reserves only its own root and has no collision until a trunk appears.
    public static bool IsYoung(XYZ p)
    {
        return !ReferenceEquals(current,null) && ReferenceEquals(current.owner,TreeRegistry.Instance) &&
            (current.growing.ContainsKey(p) || current.sync.Young(p));
    }
    internal static ForestGrowth ForMap()
    {
        var registry=TreeRegistry.Instance;
        if(!registry)return null;
        if(!current || !ReferenceEquals(current.owner,registry)){
            current=registry.gameObject.AddComponent<ForestGrowth>();
            current.owner=registry;
        }
        return current;
    }
    public static bool TrySow(XYZ p,out bool uprooting)
    {
        if(!ForestTree.Prepare(p,out uprooting) || !ForMap())return false;
        if(current.growing.Count==0)current.clock.Reset();
        // Start on the first clock sample after the action, never before
        // the worker's hit event, even when the map has been running for days.
        current.growing.Add(p,new Plant{born=double.NaN});
        current.nextChange=0;
        current.seedlings.Set(p,0);
        current.sync.Change(p,0);
        return true;
    }

    // Invalidate immediately on successful removal, even if an identical
    // variant is replanted on the same tile before the next growth tick.
    public static void Removed(TreeRegistry registry,XYZ p)
    {
        if(ReferenceEquals(current,null) || !ReferenceEquals(registry,current.owner))return;
        if(current.growing.Remove(p))current.seedlings.Remove(p);
        current.sync.Forget(p);
    }

    internal static int NativeSize(int stage)
    {
        // Native tree height spans 45% to 100%, with 16 available sizes.
        return Math.Min(ForestTree.FullSize,(stage-NativeStage)*4);
    }

    bool Grow(XYZ root,Plant plant,int stage)
    {
        if(plant.tree==null){
            if(!ForestTree.SeedIntact(root)){
                seedlings.Remove(root);
                return false;
            }
            if(stage<NativeStage){
                if(stage!=plant.stage)seedlings.Set(root,stage);
                plant.stage=stage;
                return true;
            }
            // Never spawn a trunk through a passing character, a building
            // or fallen timber. Retry after the obstruction moves.
            if(!ForestTree.Sprout(root,out plant.tree))return true;
            seedlings.Remove(root);
            plant.stage=NativeStage;
        }
        if(!plant.tree.Intact)return false;
        if(stage>plant.stage && plant.tree.TryGrow(NativeSize(stage)))plant.stage=stage;
        return plant.stage<Mature;
    }

    void LateUpdate()
    {
        if(!owner || !ReferenceEquals(owner,TreeRegistry.Instance))return;
        if(!NetworkServer.active){seedlings.Draw();return;}
        if(loading)return;
        sync.SendPending();
        if(growing.Count==0)return;
        hours+=clock.Advance();
        // Only inspect planted sites when a transition is due or for a
        // periodic terrain check. Never enumerate the map's natural trees.
        if(hours>=nextChange || Time.time>=nextCheck){
            nextChange=double.PositiveInfinity;
            nextCheck=Time.time+1;
            foreach(var pair in growing){
                var plant=pair.Value;
                if(double.IsNaN(plant.born))plant.born=hours;
                int stage=Math.Min(Mature,(int)((hours-plant.born)/HoursPerStage));
                int previous=plant.stage;
                bool remaining=Grow(pair.Key,plant,stage);
                if(!remaining){
                    done.Add(pair.Key);
                    if(plant.stage!=Mature)sync.Forget(pair.Key);
                }else if(plant.stage==stage)
                    nextChange=Math.Min(nextChange,plant.born+(stage+1)*HoursPerStage);
                if(previous!=plant.stage)sync.Change(pair.Key,plant.stage);
            }
            foreach(var p in done)growing.Remove(p);
            done.Clear();
        }
        seedlings.Draw();
    }

    void OnDestroy()
    {
        if(ReferenceEquals(current,this))current=null;
        seedlings.Dispose();
        sync.Clear();
        growing.Clear();
        done.Clear();
        owner=null;
    }
}
