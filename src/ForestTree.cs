using System.Collections.Generic;
using Brix.Engine;
using Brix.Engine.Blocks;
using Brix.Engine.Nature;
using Brix.External.Factories;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Batchers;
using Brix.Game.Components.Volumes;
using Brix.Game.Semantique;
using Brix.Legacy;
using UnityEngine;
using UnityEngine.Networking;

// The native, harvestable part of a planting. The order and its clock live
// outside this class. Never scan the world or tick trees from Update.
public sealed class ForestTree
{
    // Soil and headroom are independent of the random horizontal spacing.
    const int EdgeMargin=2;
    public const int FullSize=15;
    // Mature colliders can exceed nine cells. Leave space above the trunk.
    internal const int Headroom=11;
    const int Limit=Brix.Engine.Abstract.Voxel.PG;
    const VPropertyMask Structures=VPropertyMask.fantome | VPropertyMask.obstacle |
        VPropertyMask.occupy | VPropertyMask.natureBlocker;

    readonly TreeRegistry owner;
    public readonly XYZ Root;
    int data;

    ForestTree(TreeRegistry trees,XYZ root,int info)
    {
        owner=trees;
        Root=root;
        data=info;
    }

    // Editor trees are anchored in the crust, not the air voxel above it.
    static bool Soil(XYZ p)
    {
        if(p.x<EdgeMargin || p.z<EdgeMargin || p.x>Limit-EdgeMargin || p.z>Limit-EdgeMargin ||
           p.y<2 || p.y>Limit-Headroom || VoxelEngine.GetColumnTop(p.x,p.z)!=p.y+1 ||
           !Voxel.IsTerrain(p-XYZ.up) || Voxel.IsTerrain(p+XYZ.up))return false;
        // A stump replaces the grassy crust. DeBlock removes the wood but
        // does not restore that layer. Accept the bare surface at the same
        // column height with solid terrain directly beneath it. Clear() still
        // checks every block and rejects anything except a removable stump.
        if(Voxel.IsTerrain(p) && !Voxel.IsCrust(p))return false;
        switch(VoxelEngine.GetColumnType(p.x,p.z)){
            case VoxelTerrainType.Grass:
            case VoxelTerrainType.ThickGrass:
            case VoxelTerrainType.Clover:
            case VoxelTerrainType.Earth:
            // Stock maps use Sand (heightmap type 4) for bare forest ground,
            // including the soil beneath natural trees and their stumps.
            case VoxelTerrainType.Sand:
                return true;
            default:
                return false;
        }
    }

    static IBlockData StumpAt(XYZ p)
    {
        var blocks=BlockEngine.Instance;
        if(!blocks)return null;
        var block=blocks.GetBlockData(p);
        if(block==null || !ReferenceEquals(block.RootOrSelf,block) ||
           block.BlockInfo.ID!=Blocks.Wood_Stump.ToBlockInfo().ID)return null;
        return block;
    }

    public static bool IsStump(XYZ p){return StumpAt(p)!=null;}

    static bool Removable(IBlockData stump,IVolume volume)
    {
        if(stump.IsInvincible || volume==null ||
           (volume.Faction && volume.Faction!=Faction.DefaultNeutral))return false;
        // A structure can require support even when its own occupied cells
        // are off the trunk axis. Keep the stump if any such dependency exists.
        const VPropertyMask dependencies=VPropertyMask.mainSupportReq |
            VPropertyMask.auxiliarySupportReq | VPropertyMask.fantome;
        foreach(XYZ cell in volume.GetCases(VProperty.occupy))
            if(VolumeRegistry.HasVolumesWithPropertyAtExcluding(cell,dependencies,volume))return false;
        return true;
    }

    static bool Clear(XYZ p,bool planting,bool ignoreCharacters=false,List<GameObject> logs=null)
    {
        if(!Soil(p) || DamagedTree.GetAt(p))return false;
        var stump=planting ? StumpAt(p) : null;
        var volume=stump!=null ? stump.Volume : null;
        if(stump!=null && !Removable(stump,volume))return false;
        for(int y=0;y<=Headroom;y++){
            var cell=new XYZ(p.x,p.y+y,p.z);
            var block=BlockEngine.Instance.GetBlockData(cell);
            if(block!=null && !ReferenceEquals(block.RootOrSelf,stump))return false;
            var obstruction=volume!=null ? VolumeRegistry.VolumeWithPropertyAtExcluding(cell,Structures,volume) :
                VolumeRegistry.VolumeWithPropertyAt(cell,Structures);
            if(obstruction!=null){
                // A fallen log can cover the stump. Only the planner can
                // request hauling it. Actual planting still needs clear ground.
                if(logs==null || !obstruction.GameObject ||
                   !(Apparence.PrincipaleOf(obstruction.GameObject) is WoodBlock))return false;
                if(!logs.Contains(obstruction.GameObject))logs.Add(obstruction.GameObject);
            }
            if(planting && (NatureRegistry.HasNatureAt(cell) ||
                (!ignoreCharacters && VolumeRegistry.HasVolumesWithPropertyAt(cell,VProperty.character))))return false;
        }
        return true;
    }

    public static bool CanPlant(XYZ p){return CanPlant(p,false);}

    public static bool CanPlant(XYZ p,bool ignoreCharacters)
    {
        return Check(p,ignoreCharacters,null);
    }
    internal static bool Plan(XYZ p,List<GameObject> logs)
    {
        logs.Clear();
        return Check(p,true,logs);
    }

    static bool Check(XYZ p,bool ignoreCharacters,List<GameObject> logs)
    {
        var trees=TreeRegistry.Instance;
        if(!trees || ForestGrowth.IsYoung(p) || trees.HasTree(p) || !Clear(p,true,ignoreCharacters,logs))return false;
        return GentleSlope(p);
    }

    static bool GentleSlope(XYZ p)
    {
        for(int x=p.x-1;x<=p.x+1;x++){
            for(int z=p.z-1;z<=p.z+1;z++){
                int y=VoxelEngine.GetColumnTop(x,z)-1;
                // Leave a margin at cliffs. Small slopes still permit a tree.
                if(y<p.y-1 || y>p.y+1)return false;
            }
        }
        return true;
    }

    public static bool TryPlant(XYZ root,out ForestTree tree)
    {
        bool uprooting;
        return TryPlant(root,out tree,out uprooting);
    }

    internal static bool Prepare(XYZ root,out bool uprooting)
    {
        uprooting=false;
        if(!NetworkServer.active || !CanPlant(root))return false;
        var stump=StumpAt(root);
        if(stump!=null){
            // Same id-checked removal as a demolition order. The batcher
            // processes this on FixedUpdate and sends it through UNet.
            // The caller must wait for removal, then retry with fresh checks.
            if(!VoxelRequestBatcher.Instance)return false;
            stump.DeBlock(stump.BlockInfo.ID);
            uprooting=true;
            return false;
        }
        return true;
    }

    // Soil and a replacement trunk invalidate a seed. A character walking
    // across it or a log waiting to be moved only delays trunk placement.
    internal static bool SeedIntact(XYZ root)
    {
        return Soil(root) && !TreeRegistry.Instance.HasTree(root) &&
            !Voxel.IsBlock(root) && !Voxel.IsBlock(root+XYZ.up);
    }

    internal static bool Sprout(XYZ root,out ForestTree tree)
    {
        tree=null;
        if(!NetworkServer.active || !SeedIntact(root) || !Clear(root,true) || !GentleSlope(root))return false;
        return Create(root,out tree);
    }
    public static bool TryPlant(XYZ root,out ForestTree tree,out bool uprooting)
    {
        tree=null;
        return Prepare(root,out uprooting) && Create(root,out tree);
    }
    static bool Create(XYZ root,out ForestTree tree)
    {
        tree=null;
        var trees=TreeRegistry.Instance;
        // Native encoding: the low nibble selects the tree, bits 4..7 its size.
        // Zero means no tree. The game generator preserves Unity's random state.
        int info=TreeRegistry.GetPseudoRandomArbreInfo(root.ToScalaire());
        if(info==0 || !trees.Add(root,info))return false;
        tree=new ForestTree(trees,root,info);
        return true;
    }

    internal bool Intact
    {
        get {return owner && ReferenceEquals(owner,TreeRegistry.Instance) && owner.GetTree(Root)==data;}
    }
    // Native map loading has already restored trees.json. Adopt that
    // specific trunk without issuing a second Add or changing its size.
    internal static ForestTree Adopt(XYZ root,int size)
    {
        var registry=TreeRegistry.Instance;
        int info=registry.GetTree(root);
        if(info==0 || (info>>4)!=size ||
           (info&15)!=TreeRegistry.GetPseudoRandomArbreInfo(root.ToScalaire()))return null;
        return new ForestTree(registry,root,info);
    }
    public bool TryGrow(int size)
    {
        // ModifyTree is an upsert. Calling it after a cut could recreate a
        // tree, or overwrite a replacement at this position after a map change.
        if(!NetworkServer.active || size<=(data>>4) || size>FullSize ||
           !Intact || !Clear(Root,false))return false;
        data=(data&15)|(size<<4);
        owner.ModifyTree(Root,data);
        return true;
    }
}
