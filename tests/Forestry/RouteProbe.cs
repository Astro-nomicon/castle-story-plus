using System;
using Brix.Engine;
using Brix.Game.AI;
using Brix.Game.AI.Pathfinding;
using Brix.Pathfinding;
using Brix.Pathfinding.Test;
using UnityEngine;
using UnityEngine.Networking;

// Inspect the game's terrain graph on the host. Ignore transient character
// occupancy, as a passing worker must not be mistaken for a growing trunk.
public static class RouteProbe
{
    static readonly SearchPathRequest.BranchEvaluator walking =
        new SearchPathRequest.BranchEvaluator(delegate(XYZ cell){return true;},false,false,false);

    static bool Walk(XYZ from,XYZ step,int length)
    {
        for(int i=0;i<length;i++){
            if(PathNodeRegistry.At(from)==null)return false;
            XYZ next=from+step;
            bool pass=false;
            foreach(var edge in PathNodeRegistry.GetBranches(from)){
                if(edge.Node.RepresentativePosition==next && walking.CanCross(edge)){
                    pass=true;
                    break;
                }
            }
            if(!pass)return false;
            from=next;
        }
        return true;
    }

    static bool Direct(XYZ p){return Walk(p-XYZ.right*2,XYZ.right,4);}

    // Same endpoints as Direct. Stay two voxels away from the trunk so a
    // worker without forest permission still has an ordinary route.
    static bool Detour(XYZ p)
    {
        XYZ west=p-XYZ.right*2,north=XYZ.forward*2;
        return Walk(west,XYZ.forward,2) && Walk(west+north,XYZ.right,4) &&
            Walk(p+XYZ.right*2+north,XYZ.forward*(-1),2);
    }

    public static bool CanProbe(XYZ p)
    {
        return PathNodeRegistry.At(p)!=null && !TestPathfinding.IsNatureBlocker(p) &&
            !TestPathfinding.IsSemiWalkableNatureBlocker(p) && Direct(p) && Detour(p);
    }

    // NatureBlockerChanged queues the graph rebuild for TestPathfinding.Update.
    // Wait for that graph rather than issuing a rebuild from the probe itself.
    public static bool Ready(XYZ p,bool planted)
    {
        return TestPathfinding.IsNatureBlocker(p)==planted &&
            (PathNodeRegistry.At(p)==null)==planted &&
            (PathNodeRegistry.PermissionVers(p-XYZ.right*2,p-XYZ.right)==PathBranch.BranchType.Forest)==planted;
    }

    public static void Check(XYZ p,bool planted)
    {
        if(!NetworkServer.active)throw new Exception("Route probe requires an active server");
        bool direct=Direct(p),detour=Detour(p);
        string state="at "+p+" planted="+planted+" node="+(PathNodeRegistry.At(p)!=null)+
            " fringe="+PathNodeRegistry.PermissionVers(p-XYZ.right*2,p-XYZ.right)+
            " direct="+direct+" detour="+detour;
        if(!Ready(p,planted) || direct==planted || !detour)throw new Exception("Unexpected terrain route "+state);
        Debug.Log("[Forestry] route "+state);
    }
}
