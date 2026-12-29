using System.Collections.Generic;
using System.Reflection;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Legacy;
using Brix.Lifecycle.Pooling;
using UnityEngine;
using UnityEngine.Networking;

// The same planner drives both the translucent trees and the native goals.
// No trees, blocks or tasks are created by the preview.
public sealed class ForestZone : MonoBehaviour
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly FieldInfo savedSown=typeof(HarvestData).GetField("CSP_ForestSown",Hidden);
    static readonly FieldInfo savedReclaimed=typeof(HarvestData).GetField("CSP_ForestReclaimed",Hidden);
    HarvestData progress;
    readonly List<XYZ> sites=new List<XYZ>();
    readonly HashSet<XYZ> completed=new HashSet<XYZ>();
    readonly ForestLayout layout=new ForestLayout();
    readonly HashSet<XYZ> reclaimed=new HashSet<XYZ>();
    readonly HashSet<GameObject> blockingLogs=new HashSet<GameObject>();
    readonly List<GameObject> columnLogs=new List<GameObject>(4);
    readonly Dictionary<XYZ,float> removing=new Dictionary<XYZ,float>();
    ForestPreview preview;
    Beacon ghost;
    public HarvestProject Order {get;private set;}
    public bool WaitingForLogs {get{return blockingLogs.Count!=0;}}
    public bool HasSites {get;private set;}
    XYZ center;
    int radius=-1;
    float nextPreview;
    bool continuous;
    bool finished;

    public void Show(Beacon beacon)
    {
        if(ghost==beacon)return;
        ghost=beacon;
        nextPreview=0;
    }
    public void Bind(HarvestProject order)
    {
        if(Order!=order){ResetPlan();Order=order;}
        bool mode=ForestOrders.Continuous(order);
        bool changed=continuous!=mode;
        if(changed){continuous=mode;finished=false;}
        if(NetworkServer.active){
            if(changed)completed.Clear();
            progress=order.GetComponent<HarvestData>();
            Attach(savedSown,completed);
            Attach(savedReclaimed,reclaimed);
            if(continuous)completed.Clear();
            if(changed)ForestNetwork.SiteChanged(this,default(XYZ),ForestNetwork.ResetSown);
        }
        nextPreview=0;
    }

    internal uint Id {get{return progress ? progress.netId.Value : 0;}}
    internal bool SharedWith(User user)
    {
        return Id!=0 && Order && user.faction && Order.faction==user.faction && ForestOrders.IsForest(Order);
    }
    internal static void Snapshot(ForestNetwork.Peer peer)
    {
        foreach(var zone in FindObjectsOfType<ForestZone>()){
            if(!zone.SharedWith(peer.user))continue;
            uint id=zone.Id;
            peer.ScheduleSite(id,0,ForestNetwork.Reset);
            foreach(var p in zone.reclaimed)peer.ScheduleSite(id,p.ToScalaire(),ForestNetwork.Uprooted);
            foreach(var p in zone.completed)peer.ScheduleSite(id,p.ToScalaire(),ForestNetwork.Sown);
        }
    }
    internal static void Receive(ForestNetwork.Packet packet)
    {
        var target=ClientScene.FindLocalObject(new NetworkInstanceId(packet.order));
        if(!target)return;
        var order=target.GetComponent<HarvestProject>();
        if(!ForestOrders.IsForest(order))return;
        var zone=target.GetComponent<ForestZone>();
        if(!zone || zone.Order!=order){ForestOrders.OnChanged(order);zone=target.GetComponent<ForestZone>();}
        for(int i=0;i<packet.count;i++){
            switch(packet.stages[i]){
                case ForestNetwork.Reset: zone.reclaimed.Clear();zone.completed.Clear();break;
                case ForestNetwork.ResetSown: zone.completed.Clear();break;
                case ForestNetwork.Uprooted: zone.reclaimed.Add(XYZ.FromScalaire(packet.keys[i]));break;
                case ForestNetwork.Sown: zone.completed.Add(XYZ.FromScalaire(packet.keys[i]));break;
            }
        }
        zone.nextPreview=0;
    }
    // Share the two sets with the game's serializer. This also handles a
    // network update before the saved component has finished populating.
    void Attach(FieldInfo field,HashSet<XYZ> target)
    {
        var loaded=(HashSet<XYZ>)field.GetValue(progress);
        if(ReferenceEquals(loaded,target))return;
        if(loaded!=null){
            // A moved beacon may remember sites beyond its current radius.
            // Keep only plausible terrain coordinates, never a previous order.
            const int limit=Brix.Engine.Abstract.Voxel.PG;
            target.Clear();
            if(loaded.Count<=(limit+1)*(limit+1))foreach(var p in loaded)
                if(p.x>=2 && p.x<=limit-2 && p.z>=2 && p.z<=limit-2 && p.y>=2 && p.y<=limit-11)
                    target.Add(p);
        }
        field.SetValue(progress,target);
    }
    void ResetPlan()
    {
        // A pooled harvest project may next be used for ordinary logging.
        if(progress){
            savedSown.SetValue(progress,null);
            savedReclaimed.SetValue(progress,null);
        }
        progress=null;
        continuous=false;
        completed.Clear();
        removing.Clear();
        blockingLogs.Clear();
        reclaimed.Clear();
        sites.Clear();
        HasSites=false;
        finished=false;
        radius=-1;
        nextPreview=0;
    }
    void OnDisable()
    {
        if(preview!=null){preview.Dispose();preview=null;}
        ghost=null;
        ResetPlan();
        Order=null;
    }
    static bool Inside(XYZ p,XYZ at,int r)
    {
        int x=p.x-at.x,z=p.z-at.z,y=p.y-at.y;
        return x*x+z*z+y*y<=r*r;
    }
    // Work outwards to keep approaches open. A reservation still takes
    // precedence over this preference and unreachable goals are skipped by AI.
    public static int Priority(int normal,TreeGoal goal)
    {
        var zone=goal.GetComponentInParent<ForestZone>();
        if(!zone || !ForestOrders.IsForest(zone.Order))return normal;
        var pos=goal.voxel.position;
        int depth=Mathf.Max(Mathf.Abs(pos.x-zone.center.x),Mathf.Abs(pos.z-zone.center.z));
        return normal-Mathf.Min(80,depth*3);
    }
    public bool BlocksPlanting(GameObject item){return blockingLogs.Contains(item);}
    public float LogRadius(float radius)
    {
        var beacon=Order.Balise;
        if(!beacon)return radius;
        var origin=beacon.transform.position;
        float distance=radius*radius;
        foreach(var log in blockingLogs)
            if(log && log.activeInHierarchy)
                distance=Mathf.Max(distance,(log.transform.position-origin).sqrMagnitude);
        // A log may move before the next refresh. Limit extra reach to the
        // headroom we actually inspect, plus the offset of its pivot.
        return distance>radius*radius ? Mathf.Min(radius+ForestTree.Headroom+2,Mathf.Sqrt(distance)+.5f) : radius;
    }
    void Calculate(Beacon beacon,HashSet<XYZ> targets=null)
    {
        center=beacon.position;
        radius=(int)beacon.radius;
        sites.Clear();
        if(targets!=null)blockingLogs.Clear();
        layout.Build(center.x,center.z,radius);
        int limit=Brix.Engine.Abstract.Voxel.PG;
        int left=Mathf.Max(0,center.x-radius),right=Mathf.Min(limit,center.x+radius);
        int bottom=Mathf.Max(0,center.z-radius),top=Mathf.Min(limit,center.z+radius);
        // Include old stumps off the generated footprint. Preserve those
        // slots across DeBlock and later cuts without re-rolling the rest.
        for(int x=left;x<=right;x++)for(int z=bottom;z<=top;z++){
            int y=VoxelEngine.GetColumnTop(x,z)-1;
            if(y<2)continue;
            var p=new XYZ(x,y,z);
            if(!Inside(p,center,radius) || (!continuous && completed.Contains(p)))continue;
            if(!layout.Contains(x,z) && !reclaimed.Contains(p) &&
               !(Voxel.IsBlock(p) && ForestTree.IsStump(p)))continue;
            if(!ForestTree.Plan(p,columnLogs))continue;
            sites.Add(p);
            if(targets==null)continue;
            if(columnLogs.Count==0)targets.Add(p);
            else foreach(var log in columnLogs)blockingLogs.Add(log);
        }
        columnLogs.Clear();
    }
    public void Fill(Beacon beacon,HashSet<XYZ> result)
    {
        if(!beacon || !Order || !NetworkServer.active)return;
        Calculate(beacon,result);
        HasSites=sites.Count!=0;
        finished=!continuous && completed.Count!=0 && !HasSites;
        nextPreview=0;
    }
    public bool Pending(XYZ p)
    {
        if(!Order || !ForestOrders.IsForest(Order) || (!continuous && completed.Contains(p)))return false;
        var beacon=Order.Balise;
        return beacon && center==beacon.position && radius==(int)beacon.radius &&
            Inside(p,center,radius) && (layout.Contains(p.x,p.z) || reclaimed.Contains(p) ||
            ForestTree.IsStump(p)) && ForestTree.CanPlant(p,true);
    }
    public void Sow(XYZ p)
    {
        if(!NetworkServer.active || !Pending(p) || Order.Balise.Editing || !Order.ReadyToAssignGoals())return;
        float retry;
        if(removing.TryGetValue(p,out retry) && ForestTree.IsStump(p) && Time.time<retry)return;
        bool uprooting;
        if(ForestGrowth.TrySow(p,out uprooting)){
            removing.Remove(p);
            if(!continuous && completed.Add(p))ForestNetwork.SiteChanged(this,p,ForestNetwork.Sown);
            nextPreview=0;
        }else if(uprooting){
            if(reclaimed.Add(p))ForestNetwork.SiteChanged(this,p,ForestNetwork.Uprooted);
            removing[p]=Time.time+3;
        }
    }
    void LateUpdate()
    {
        if(!TreeRegistry.Instance)return;
        Beacon beacon;
        if(ghost){
            if(!User.LocalUser || !ghost.Showing || !ForestOrders.Placing)return;
            beacon=ghost;
        }else{
            if(!Order || !ForestOrders.IsForest(Order))return;
            beacon=Order.Balise;
            if(!beacon)return;
            bool local=User.LocalUser && Order.faction==User.LocalUser.faction;
            if(finished && !beacon.Editing && NetworkServer.active && Order.ReadyToAssignGoals()){
                finished=false;
                // Preview and work updates run independently. Recheck the
                // final area in case the user moved or resized it meanwhile.
                if(completed.Count!=0 && !ForestOrders.Continuous(Order)){
                    Calculate(beacon);
                    if(sites.Count==0){
                        if(local)Order.RequestDelete();
                        else{
                            // The server completes its own simulation. A local
                            // player's delete command cannot own a remote team.
                            var project=Order.gameObject;
                            NetworkServer.UnSpawn(project);
                            ObjectPoolSingleton.Release(project);
                        }
                        return;
                    }
                }
            }
            if(!local || (!Order.selection && !beacon.Editing))return;
        }
        if(Time.time>=nextPreview || center!=beacon.position || radius!=(int)beacon.radius || preview==null){
            Calculate(beacon);
            if(preview==null)preview=new ForestPreview();
            preview.Rebuild(sites);
            nextPreview=Time.time+.75f;
        }
        preview.Draw();
    }
}
