using System;
using System.IO;
using Path=System.IO.Path;
using System.Collections;
using System.Reflection;
using Brix.Assets;
using Brix.Engine;
using Brix.Engine.Blocks;
using Brix.Engine.Nature;
using Brix.External.Factories;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.KnowledgeSpace;
using Brix.Game.Components.Volumes;
using Brix.Game.Network;
using Brix.Game.Semantique;
using Brix.Lifecycle.Pooling;
using Brix.UI.GameSelector;
using Brix.UI.Icons;
using Brix.Input;
using Brix.Legacy;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

// Offline map test. This assembly is not packaged.
public sealed partial class ForestProbe : MonoBehaviour
{
    static bool booted,ready;
    static readonly MethodInfo Batch=typeof(MegaVoxel).GetMethod("GetNatureOrDefault",BindingFlags.Instance|BindingFlags.NonPublic);
    IEnumerator steps;
    float deadline;
    XYZ root;
    bool follow;
    float cameraYaw=25,cameraPitch=35;
    Canvas[] panels;
    string folder;

    public static void Boot()
    {
        if(booted || !Path.GetFullPath(".").Replace('\\','/').TrimEnd('/').EndsWith("/build/forest-lab/player") ||
           !File.Exists("forest.lab") || File.ReadAllText("forest.lab").Trim()!="Plus offline forest test" ||
           !File.Exists("trial.txt"))return;
        booted=true;
        var host=new GameObject("Local forest check");
        DontDestroyOnLoad(host);
        host.AddComponent<ForestProbe>();
    }

    static void Log(string message){Debug.Log("[Forestry] "+message);}
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    void Start()
    {
        Application.runInBackground=true;
        folder=Path.GetFullPath(File.ReadAllText("trial.txt").Trim());
        deadline=Time.realtimeSinceStartup+510;
        steps=Run();
    }
    void LateUpdate()
    {
        try{
            Require(Time.realtimeSinceStartup<deadline,"Timeout");
            if(follow){
                foreach(var panel in panels)if(panel)panel.enabled=false;
                var angle=Quaternion.Euler(cameraPitch,cameraYaw,0);
                CameraScript.Instance.Positionner(root.ToVector3()+Vector3.up*focusHeight-angle*Vector3.forward*cameraDistance,angle,cameraDistance);
                var target=CameraScript.Instance.GizmoTarget;
                if(target && target.activeSelf)target.SetActive(false);
            }
            if(steps.MoveNext())return;
            Log("PASS");
        }catch(Exception e){Log("FAIL "+e);}
        enabled=false;
        Application.Quit();
    }
    void Capture(string name){Application.CaptureScreenshot(Path.Combine(folder,name+".png"));}

    static MegaVoxel Region(XYZ p)
    {
        return Architecte.TryGetMegaVoxel(Brix.Engine.Abstract.Voxel.GetGScalaire(p.x,p.y,p.z));
    }
    static float Height(XYZ p,int expected)
    {
        var mv=Region(p);
        Require(mv!=null && mv.TreePositions.Contains(p),"Missing tree at "+p);
        var obj=(MegaVoxel.BatchedTrees)Batch.Invoke(mv,new object[]{MegaVoxel.NatureType.Tree,0});
        Require(obj!=null && obj.WarpTex && obj.ColliderMesh,"No rendered batch or collider");
        int i=obj.Positions.IndexOf(p);
        Require(i>=0,"Unbatched tree");
        var tex=obj.WarpTex.GetPixels32()[i];
        var local=p-obj.MvOffset;
        Require(tex.r==local.x && tex.g==local.y && tex.b==local.z && tex.a==expected,
            "Unexpected shader data "+tex+" expected "+local+" data "+expected);
        var verts=obj.ColliderMesh.vertices;
        int n=verts.Length/obj.Positions.Count;
        Require(n>0 && n*obj.Positions.Count==verts.Length,"Unexpected collider mesh");
        float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
        for(int j=i*n;j<(i+1)*n;j++){
            lo=Mathf.Min(lo,verts[j].y);
            hi=Mathf.Max(hi,verts[j].y);
        }
        Log("size "+(expected>>4)+" variant "+(expected&15)+" shader "+tex+" collider height "+(hi-lo));
        return hi-lo;
    }

    static XYZ Ground(int x,int z){return new XYZ(x,VoxelEngine.GetColumnTop(x,z)-1,z);}
    static Recepteur Depot()
    {
        var stores=AutoList.Instance.GetInstances(ObjetsDynamiques.Palette);
        if(stores!=null)foreach(var obj in stores)
            if(obj && obj.activeInHierarchy && obj.GetComponent<Recepteur>())return obj.GetComponent<Recepteur>();
        return null;
    }

    static void AddDepot(XYZ root)
    {
        var net=User.LocalUser.GetComponent<UNetBlueprint>();
        var offset=Factory.Peek(Blueprints.Pallet).GetComponent<Brix.Game.Components.VoxelTransform>().CenterOffset;
        for(int z=6;z<12 && !Depot();z+=2)for(int x=0;x<8 && !Depot();x+=2){
            var c=Ground(root.x+x,root.z+z);
            if(!Voxel.IsCrust(c))continue;
            var p=c.ToVector3()+new Vector3(.5f,-offset.y,.5f);
            foreach(var pos in new[]{p,p+Vector3.up,c.ToVector3(),c.ToVector3()+Vector3.up}){
                var test=ObjectPoolSingleton.Request_Unsafe(Blueprints.Pallet,pos,Quaternion.identity,true);
                var state=test.GetComponent<Brix.Game.Components.ValidatorComponent>().Validate(null);
                ObjectPoolSingleton.Release(test);
                if(state!=Brix.Game.Components.ValidationResult.Buildable)continue;
                net.CallCmdSpawnPlacedBlueprint("Blueprints","Pallet",pos,Quaternion.identity,true,null,false);
                if(Depot())return;
            }
        }
    }
    static void CheckGround(XYZ p,string stage)
    {
        var block=BlockEngine.Instance.GetBlockData(p);
        Log(stage+" at "+p+" crust="+Voxel.IsCrust(p)+" soil="+VoxelEngine.GetColumnType(p.x,p.z)+
            " surface="+Voxel.GetSurfaceType(p)+" top="+VoxelEngine.GetColumnTop(p.x,p.z)+
            " block="+BlockEngine.Instance.GetBlockID(p)+" stump="+ForestTree.IsStump(p)+
            " faction="+(block!=null && block.Volume!=null ? block.Volume.Faction : null)+
            " preview="+ForestTree.CanPlant(p,true)+" plant="+ForestTree.CanPlant(p));
    }

    static int Status(Labor worker)
    {
        return (ushort)typeof(RtsMode).GetMethod("Status",BindingFlags.NonPublic|BindingFlags.Static)
            .Invoke(null,new object[]{worker});
    }

    static void CheckCrew(HarvestProject order,Labor worker)
    {
        int state=Status(worker);
        Log("decision "+typeof(Labor).GetField("decisionFrame",BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance).GetValue(worker)+
            " activity="+worker.Activity+" available="+worker.IsAvailable()+" delay="+worker.DelayBeforeAvailable+
            " current="+worker.CurrentTask+" pending="+worker.PendingTask+" ready="+order.ReadyToAssignGoals()+
            " autonomy="+worker.Autonomy.Id+" work="+order.HasWorkFor(worker)+" alive="+order.IsStillAlive);
        Log("crew t="+Time.time+" pos="+worker.transform.position+" project="+worker.Project+" state="+worker.navigation.Locomotion.state+
            " thought="+(worker.Thought==null?"":worker.Thought.GetLabel())+" allowed="+RtsMode.CanPlant(worker,order)+" goal="+worker.Goal+
            " label="+(state&255)+" reason="+(state>>8));
        foreach(var goal in order.GetComponentsInChildren<TreeGoal>())
            Log("goal "+goal.voxel.position+" valid="+goal.IsValid()+" reachable="+Knowledge.Instance.CanReach(worker,goal,-1)+
                " approach="+ForestLabor.CanApproach(false,goal,worker)+
                " reserved="+goal.AssignedWorkerCount()+" interact="+worker.CanInteract(goal));
    }
    static void CheckStump(XYZ p,ForestZone zone)
    {
        CheckGround(p,"worker");
        var type=typeof(ForestZone);
        var done=(System.Collections.Generic.HashSet<XYZ>)type.GetField("completed",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(zone);
        Log("completed="+done.Contains(p)+" damaged="+(bool)DamagedTree.GetAt(p)+" active="+(bool)zone.Order+
            " order="+(zone.Order ? zone.Order.Balise.position.ToString() : "-")+" mode="+
            type.GetField("continuous",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(zone));
        var block=BlockEngine.Instance.GetBlockData(p);
        var vol=block==null ? null : block.Volume;
        if(vol==null)return;
        foreach(XYZ support in vol.GetCases(VProperty.occupy))
            if(VolumeRegistry.HasVolumesWithPropertyAtExcluding(support,VPropertyMask.mainSupportReq|
                VPropertyMask.auxiliarySupportReq|VPropertyMask.fantome,vol))Log("support at "+support);
        for(int i=0;i<12;i++){
            XYZ v=p+XYZ.up*i;
            foreach(var flag in new[]{VProperty.occupy,VProperty.obstacle,VProperty.natureBlocker,VProperty.fantome}){
                var extra=VolumeRegistry.VolumeWithPropertyAtExcluding(v,flag,vol);
                if(extra!=null)Log("extra "+flag+" at "+v+" "+extra.Name+" "+extra.GameObject);
            }
            if(NatureRegistry.HasNatureAt(v))Log("nature at "+v);
        }
    }

    static XYZ Choose()
    {
        int ok=0,paths=0,both=0;
        var chosen=XYZ.zero;
        float best=Single.MaxValue;
        for(int x=591;x<=625;x++)for(int z=418;z<=452;z++){
            XYZ p=Ground(x,z);
            if(p.y<1)continue;
            bool plant=ForestTree.CanPlant(p);
            if(plant)ok++;
            if(!RouteProbe.CanProbe(p))continue;
            paths++;
            if(!plant || !ForestTree.CanPlant(p+XYZ.right))continue;
            both++;
            float score=Mathf.Abs(x-599)+Mathf.Abs(z-427);
            if(score<best){best=score;chosen=p;}
        }
        Log("plantable="+ok+" routes="+paths+" both="+both+" chosen="+chosen);
        if(both==0){
            for(int i=0;i<5;i++){
                var p=Ground(599+i,427);
                Log("ground "+p+" crust="+Voxel.IsCrust(p)+" soil="+VoxelEngine.GetColumnType(p.x,p.z)+
                    " terrainBelow="+Voxel.IsTerrain(p-XYZ.up)+" nature="+NatureRegistry.HasNatureAt(p)+
                    " block="+Voxel.IsBlock(p)+" pathAbove="+RouteProbe.CanProbe(p+XYZ.up));
            }
            throw new Exception("No test sites");
        }
        return chosen;
    }

    // Exercise the same nested menu as ContainerPiePopulator. Calling the
    // "New Task" leaf alone misses duplicate entries added by parent menus.
    static Action WheelAction(string menu,object target,Sprite sprite)
    {
        var old=RadialLayoutGroup.pieMenuTarget;
        try{
            RadialLayoutGroup.pieMenuTarget=target;
            var items=PieContenu.GetGeneratedButtonData(menu,new Vector3(Screen.width/2,Screen.height/2));
            Action action=null;
            int matches=0;
            foreach(Hashtable item in items){
                if(item==null || (item["sprite"] as Sprite)!=sprite)continue;
                matches++;
                Require(item["icone"]==null,"Raw atlas on "+menu);
                action=item["accept"] as Action;
            }
            Log("wheel "+menu+" buttons="+(items.Count-1)+" icon="+sprite.name+" matches="+matches);
            Require(matches==1 && action!=null,"Missing or duplicate wheel command "+menu);
            return action;
        }finally{RadialLayoutGroup.pieMenuTarget=old;}
    }

    IEnumerator ShowWheel()
    {
        var wheel=Array.Find(FindObjectsOfType<RadialLayoutGroup>(),w=>w.containerPiePopulator &&
            !w.containerPiePopulator.isSubMenu);
        Require(wheel,"Missing game wheel");
        var old=RadialLayoutGroup.pieMenuTarget;
        RadialLayoutGroup.pieMenuTarget=root;
        // Keep the worker-count badge over the starting crystal clear
        // of the tree. Hover within the wheel without moving the OS cursor.
        // Don't let Update alternate between real and simulated positions.
        wheel.enabled=false;
        wheel.mouseDownPos=new Vector2(Screen.width*.68f,Screen.height*.46f);
        wheel.SetBaseOffsetPos(wheel.mouseDownPos);
        wheel.mousePos=wheel.baseOffsetPos+new Vector2(-81,103)*Neo.canvasScale;
        typeof(RadialLayoutGroup).GetMethod("Create",Hidden).Invoke(wheel,null);
        float at=Time.realtimeSinceStartup+.7f;
        do{
            yield return null;
            wheel.UpdateAll();
        }while(Time.realtimeSinceStartup<at);
        Log("wheel "+wheel.name+" scale="+Neo.canvasScale+" center="+wheel.baseOffsetPos+
            " visible="+RadialLayoutGroup.PieMenuIsOpen);
        Require(RadialLayoutGroup.PieMenuIsOpen && Neo.canvasScale>.01f,"Wheel not visible");
        Capture("wheel");
        yield return null;
        yield return null;
        wheel.HideSelf();
        wheel.enabled=true;
        RadialLayoutGroup.pieMenuTarget=old;
    }

    IEnumerator Run()
    {
        float at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        GameParam.Map=AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
        GameParam.Gamemode=AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
        GameParam.Preset=AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
            null,(AssetQueryParameters)15,(AssetPlayableContext)255);
        if(Neo.canvasScale<=.01f)Neo.canvasScale=1f;
        GameParam.StartGame(delegate{Log("starting sandbox");});
        while(!User.LocalUser || !Architecte.commence || !FindObjectOfType<Labor>())yield return null;
        GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate{ready=true;},null);
        while(!ready)yield return null;
        // The isolated player has no launcher profile. Level load can
        // reset the HUD scale to zero after the main menu was initialized.
        if(Neo.canvasScale<=.01f)Neo.canvasScale=1f;
        foreach(var scaler in FindObjectsOfType<UnityEngine.UI.CanvasScaler>())
            if(scaler.scaleFactor<=.01f)scaler.scaleFactor=Neo.canvasScale;
        Log("workers "+FindObjectsOfType<Labor>().Length+" host="+NetworkServer.active);
        at=Time.realtimeSinceStartup+3;
        while(Time.realtimeSinceStartup<at)yield return null;
        root=Choose();
        if(File.Exists(Path.Combine(folder,"soil-only"))){
            var soil=TestForestSoil();
            while(soil.MoveNext())yield return null;
            var leave=Leave();
            while(leave.MoveNext())yield return null;
            yield break;
        }
        WheelAction("Start",root,IconKeys.UI_TreeBrush.Get64());
        var wheel=ShowWheel();
        while(wheel.MoveNext())yield return null;
        if(File.Exists(Path.Combine(folder,"wheel-only"))){
            WheelAction("Start",root,IconKeys.UI_TreeBrush.Get64())();
            yield return null;
            yield return null;
            Require(ForestOrders.Placing,"Wheel did not start placement");
            Picking.Instance.CancelPickOrder();
            yield return null;
            var leave=Leave();
            while(leave.MoveNext())yield return null;
            yield break;
        }
        panels=Array.FindAll(FindObjectsOfType<Canvas>(),delegate(Canvas panel){return panel.isRootCanvas && panel.enabled;});
        follow=true;
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        var trees=TreeRegistry.Instance;
        var worker=FindObjectOfType<Labor>();
        float timeout;
        ForestTree tree,other;
        var commands=User.LocalUser.GetComponent<UNetGroupe>();
        RouteProbe.Check(root,false);
        var growth=GrowthCycle();
        while(growth.MoveNext())yield return null;
        CheckGround(root,"before planting");
        Capture("before");
        yield return null;
        yield return null;
        Require(!ForestTree.TryPlant(root+XYZ.up,out other),"Accepted air");
        Require(ForestTree.TryPlant(root,out tree),"Plant failed");
        int variant=trees.GetTree(root);
        Require(variant>=1 && variant<=15,"Invalid variation");
        Require(!ForestTree.TryPlant(root,out other),"Duplicate planting");
        Require(ForestTree.CanPlant(root+XYZ.right),"Rejected adjacent trunk");
        Require(!tree.TryGrow(16) && !tree.TryGrow(-1),"Invalid size");
        float initial=0,last=0;
        foreach(int size in new[]{0,4,8,12,15}){
            if(size!=0)Require(tree.TryGrow(size),"Growth failed "+size);
            Require(!tree.TryGrow(size) && !tree.TryGrow(size-1),"Duplicate or reversed growth");
            int expected=variant|(size<<4);
            Require(trees.GetTree(root)==expected,"Wrong stored size");
            at=Time.realtimeSinceStartup+1.5f;
            while(Time.realtimeSinceStartup<at)yield return null;
            at=Time.realtimeSinceStartup+5;
            while(!RouteProbe.Ready(root,true) && Time.realtimeSinceStartup<at)yield return null;
            RouteProbe.Check(root,true);
            float h=Height(root,expected);
            if(size==0)initial=h;
            Require(h>last && Mathf.Abs(h/initial-Mathf.Lerp(.45f,1,size/15f)/.45f)<.015f,"Wrong size ratio");
            last=h;
            Capture("size-"+size);
            yield return null;
            yield return null;
        }
        XYZ east=root+XYZ.right;
        Require(!ForestTree.TryPlant(root,out other),"Accepted duplicate trunk");
        Require(ForestTree.TryPlant(east,out other) && other.TryGrow(15),"Failed to plant second tree");
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(trees.HasTree(east) && Region(east).TreePositions.Contains(east) &&
            trees.HasTree(root) && Region(root).TreePositions.Contains(root),"Dense trees not present");
        Log("dense planting at "+root+" and "+east);
        Capture("dense");
        yield return null;
        yield return null;
        Require(trees.Remove(east) && trees.Remove(root),"Remove failed");
        at=Time.realtimeSinceStartup+5;
        while((!RouteProbe.Ready(root,false) || Region(root).TreePositions.Contains(root)) &&
            Time.realtimeSinceStartup<at)yield return null;
        RouteProbe.Check(root,false);
        Require(!trees.HasTree(root) && !Region(root).TreePositions.Contains(root),"Tree still present");
        Require(ForestTree.TryPlant(root,out other),"Replant failed");
        Require(trees.Remove(root) && !other.TryGrow(8) && !trees.HasTree(root),"Regrew removed tree");
        Log("removal, replant and stale growth OK");
        Require(ForestTree.TryPlant(root,out tree) && tree.TryGrow(ForestTree.FullSize),"No harvestable tree");
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        // Use the ordinary final axe strike, not explosive destruction.
        var cut=DamagedTree.GetAtOrCreate(root);
        at=Time.realtimeSinceStartup+6;
        while(!cut.Ready && Time.realtimeSinceStartup<at)yield return null;
        Require(cut.Ready && cut.Hp>0,"Tree could not be targeted");
        cut.Strike((root+XYZ.right).ToScalaire(),cut.Hp);
        at=Time.realtimeSinceStartup+12;
        while((DamagedTree.GetAt(root) || !Voxel.IsBlock(root)) &&
            Time.realtimeSinceStartup<at)yield return null;
        Require(!trees.HasTree(root) && Voxel.IsBlock(root) &&
            BlockEngine.Instance.GetBlockID(root)==Blocks.Wood_Stump.ToBlockInfo().ID,"Missing stump");
        // The stump appears at the start of the physics animation. Wait for
        // the falling logs to reach the ground before capturing the frame.
        float settled=Time.time+5;
        at=Time.realtimeSinceStartup+15;
        while(Time.time<settled && Time.realtimeSinceStartup<at)yield return null;
        CheckGround(root,"after normal axe strike");
        Require(ForestTree.IsStump(root) && ForestTree.CanPlant(root,true),"Preview rejected stump");
        Capture("stump");
        at=Time.realtimeSinceStartup+1;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(ForestTree.IsStump(root),"Preview removed a stump");
        bool uprooting;
        Require(!ForestTree.TryPlant(root,out other,out uprooting) && uprooting && other==null,
            "Expected queued stump removal");
        at=Time.realtimeSinceStartup+6;
        while((Voxel.IsBlock(root) || !ForestTree.CanPlant(root)) && Time.realtimeSinceStartup<at)yield return null;
        CheckGround(root,"after stump removal");
        Require(!Voxel.IsBlock(root) && !trees.HasTree(root),"Failed to remove stump or created tree prematurely");
        Capture("uprooted");
        yield return null;
        yield return null;
        Require(ForestTree.TryPlant(root,out other,out uprooting) && !uprooting &&
            trees.HasTree(root),"Replant failed after uprooting");
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(Region(root).TreePositions.Contains(root),"Replanted tree missing from batch");
        Capture("replanted");
        yield return null;
        yield return null;
        Log("preview, queued stump removal and replant OK");
        var change=typeof(RtsNetwork).GetMethod("Change",BindingFlags.NonPublic|BindingFlags.Static);
        Require(!RtsMode.LocalEnabled(),"Unexpected policy on test map");
        change.Invoke(null,new object[]{1});
        yield return null;
        Require(RtsMode.LocalEnabled(),"RTS did not start");
        var crew=FindObjectsOfType<Labor>();
        var jobs=User.LocalUser.GetComponent<UNetProjectCmd>();
        WheelAction("Start",root,IconKeys.UI_TreeBrush.Get64())();
        yield return null;
        yield return null;
        Log("placing "+ForestOrders.Placing+" mode "+InputModeController.HarvestBeingPlaced());
        Require(ForestOrders.Placing,"Forest picker not active");
        Picking.Instance.CancelPickOrder();
        yield return null;
        commands.CallCmdSpawnHarvestProject(root.ToVector3(),Quaternion.identity,true,32);
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        var order=Array.Find(FindObjectsOfType<HarvestProject>(),ForestOrders.IsForest);
        Require(order && order.Balise && !ForestOrders.Continuous(order),"Missing one-shot order");
        var zone=order.GetComponent<ForestZone>();
        Log("new order position="+order.Balise.position+" radius="+order.Balise.radius+" type="+
            order.AcceptedTypes+" selected="+order.selection+" zone="+(bool)zone+" crew="+order.CrewCount());
        Require(zone,"Missing forest planner");
        Require(ForestMenu.BeaconIcon(order),"Missing forest icon");
        var sites=new System.Collections.Generic.HashSet<XYZ>();
        order.Balise.radius=5;
        zone.Fill(order.Balise,sites);
        int small=sites.Count;
        sites.Clear();
        order.Balise.radius=9;
        zone.Fill(order.Balise,sites);
        Log("radius 5 sites="+small+" radius 9 sites="+sites.Count);
        Require(small>0 && sites.Count>small && !sites.Contains(root),"Wrong planting radius");
        var repeatSites=new System.Collections.Generic.HashSet<XYZ>();
        zone.Fill(order.Balise,repeatSites);
        Require(sites.SetEquals(repeatSites),"Preview jittered");
        UIGameSelector.Select(order.gameObject);
        WheelAction("Project",order.gameObject,IconKeys._Pine_Tree.Get64())();
        at=Time.realtimeSinceStartup+1;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(ForestOrders.Continuous(order),"Continuous planting did not start");
        Capture("preview");
        yield return null;
        yield return null;
        ForestOrders.Toggle(order);
        yield return null;
        yield return null;
        Require(!ForestOrders.Continuous(order),"Cannot switch back to one-shot");
        ForestOrders.Toggle(order);
        if(!order.ReadyToAssignGoals())commands.CallCmdCommit(order.gameObject);
        at=Time.realtimeSinceStartup+5;
        while(!order.ReadyToAssignGoals() && Time.realtimeSinceStartup<at)yield return null;
        Require(order.ReadyToAssignGoals(),"Planting order not confirmed");
        at=Time.realtimeSinceStartup+5;
        while(Time.realtimeSinceStartup<at){
            foreach(var pos in sites)Require(!ForestGrowth.IsYoung(pos) && !trees.HasTree(pos),"Automatic planting in RTS");
            foreach(var unit in crew)Require(!RtsMode.CanPlant(unit,order),"Unexpected assignment");
            yield return null;
        }
        Log("RTS no automatic planting");
        worker=Array.Find(crew,w=>w.recepteur.IsEmpty() && RtsMode.General(w));
        Require(worker,"No idle worker");
        UIGameSelector.Select(worker.gameObject);
        Brix.UI.UIGameActor.AssignSelectionToProject(order);
        ForestLabor work=null;
        timeout=Time.realtimeSinceStartup+35;
        while(Time.realtimeSinceStartup<timeout){
            work=worker.GetComponent<ForestLabor>();
            if(work && work.Active && work.Elapsed>.15f)break;
            yield return null;
        }
        Require(work && work.Active && !work.Uprooting,"Worker did not start sowing");
        var cancelled=work.Target;
        Require(RtsMode.CanPlant(worker,order) && (Status(worker)&255)==15,"Missing planting assignment");
        Log("cancel sowing "+cancelled+" at "+work.Elapsed+" of "+work.Duration);
        jobs.CallCmdChangeProject(worker.gameObject,IdleProject.GetAlliedProject().gameObject);
        at=Time.realtimeSinceStartup+4;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(!ForestGrowth.IsYoung(cancelled) && !trees.HasTree(cancelled) && !work.Active && RtsMode.General(worker),"Cancelled action planted a tree");
        Log("cancellation OK");
        var second=Array.Find(crew,w=>w!=worker && w.recepteur.IsEmpty() && RtsMode.General(w));
        Require(second,"No second worker");
        jobs.CallCmdChangeProject(worker.gameObject,order.gameObject);
        jobs.CallCmdChangeProject(second.gameObject,order.gameObject);
        timeout=Time.realtimeSinceStartup+30;
        int planted=0;
        bool seen=false,capturedSow=false,capturedStump=false;
        bool both=false,measured=false;
        float started=0;
        var target=XYZ.zero;
        var secondWork=second.GetComponent<ForestLabor>();
        at=0;
        while(Time.realtimeSinceStartup<timeout){
            if(!secondWork)secondWork=second.GetComponent<ForestLabor>();
            if(work.Active && secondWork && secondWork.Active){
                Require(work.Target!=secondWork.Target,"Two workers on one seed");
                both=true;
            }
            if(!seen && work.Active){
                target=work.Target;
                started=Time.time-work.Elapsed;
                Log("sowing at="+target+" worker="+worker.transform.position+" duration="+work.Duration);
                Require(!ForestGrowth.IsYoung(target) && !trees.HasTree(target),"Planted before animation");
                Capture("approach");
                seen=true;
            }
            if(seen && work.Active && work.Target==target && work.Elapsed>work.Duration*.45f && work.Elapsed<work.Duration*.65f && !capturedSow){
                Capture("sowing");
                capturedSow=true;
            }
            planted=0;
            foreach(var pos in sites)if(ForestGrowth.IsYoung(pos))planted++;
            if(seen && !measured && ForestGrowth.IsYoung(target)){
                Log("first sowing lasted "+(Time.time-started));
                Require(Time.time-started>=work.Duration-.001f,"Premature sowing");
                measured=true;
            }
            if(Time.realtimeSinceStartup>=at){
                Log("work goals="+order.GoalCounts()+" crew="+order.CrewCount()+" state="+
                    worker.Project+" job="+worker.Goal+" at="+worker.transform.position+" placed="+planted);
                at=Time.realtimeSinceStartup+5;
            }
            if(seen && ForestGrowth.IsYoung(target) && planted>=3)break;
            yield return null;
        }
        Require(trees.HasTree(root),"Planting order cut an existing tree");
        Require(measured && capturedSow && ForestGrowth.IsYoung(target) && planted>=3,"Missing sowing");
        Log("RTS assigned pair planted "+planted+" overlapping activity="+both);
        Capture("workers");
        yield return null;
        yield return null;
        AddDepot(root);
        yield return null;
        Require(Depot(),"Missing log stockpile");
        Log("log stockpile at "+Depot().transform.position);
        // Keep enough room for a log crossing the stump to be picked up.
        // A dense radius-two plot can also contain neighbouring sites.
        order.Balise.radius=2;
        UIGameSelector.Select(order.gameObject);
        at=Time.realtimeSinceStartup+3;
        while(Time.realtimeSinceStartup<at)yield return null;
        timeout=Time.realtimeSinceStartup+38;
        while(Time.realtimeSinceStartup<timeout &&
              (zone.HasSites || Status(worker)!=(15|(16<<8)) || Status(second)!=(15|(16<<8))))
            yield return null;
        Require(RtsMode.CanPlant(worker,order) && RtsMode.CanPlant(second,order),"Continuous order lost workers");
        CheckCrew(order,worker);
        CheckCrew(order,second);
        Require(Status(worker)==(15|(16<<8)) && Status(second)==(15|(16<<8)),"Missing wait for site status");
        Log("continuous crew retained");
        // Actual workers must clear new stumps, including the last one
        // after switching to planting once.
        const int repeats=3;
        for(int pass=0;pass<=repeats;pass++){
            if(pass==repeats){
                ForestOrders.Toggle(order);
                at=Time.realtimeSinceStartup+1;
                while(Time.realtimeSinceStartup<at)yield return null;
                Require(!ForestOrders.Continuous(order),"Could not end continuous mode");
            }
            var chop=DamagedTree.GetAtOrCreate(root);
            at=Time.realtimeSinceStartup+6;
            while(!chop.Ready && Time.realtimeSinceStartup<at)yield return null;
            Require(chop.Ready && chop.Hp>0,"Cannot cut for replanting");
            // Approach from the four sides in succession. Dropping every
            // trunk on top of the previous logs can seal off the approach.
            XYZ from=pass==0 ? XYZ.right : pass==1 ? new XYZ(0,0,1) :
                pass==2 ? new XYZ(-1,0,0) : new XYZ(0,0,-1);
            chop.Strike((root+from).ToScalaire(),chop.Hp);
            at=Time.realtimeSinceStartup+10;
            while((trees.HasTree(root) || !ForestTree.IsStump(root)) && Time.realtimeSinceStartup<at)yield return null;
            Require(!trees.HasTree(root) && ForestTree.IsStump(root),"Missing stump before worker replant");
            Log("replant pass="+pass+" radius="+order.Balise.radius+" crew="+order.CrewCount());
            timeout=Time.realtimeSinceStartup+65;
            for(int tick=0;Time.realtimeSinceStartup<timeout && !ForestGrowth.IsYoung(root);tick++){
                at=Time.realtimeSinceStartup+1;
                while(Time.realtimeSinceStartup<at){
                    if(!capturedStump && ((work.Active && work.Uprooting) ||
                        (secondWork && secondWork.Active && secondWork.Uprooting))){
                        Capture("digging");
                        capturedStump=true;
                    }
                    yield return null;
                }
                if(tick==1)Capture(pass==0?"target":"again-"+pass);
                if((tick==3 || tick==13) && order && order.isActiveAndEnabled){
                    CheckStump(root,zone);
                    CheckCrew(order,worker);
                    CheckCrew(order,second);
                }
                if(tick%5==0 && order && order.isActiveAndEnabled)Log("stump="+ForestTree.IsStump(root)+
                    " pending="+zone.Pending(root)+" search="+zone.LogRadius(order.Balise.radius)+
                    " goals="+order.GoalCounts()+" crew="+order.CrewCount()+
                    " worker="+worker.Goal+" at="+worker.transform.position);
            }
            Require(ForestGrowth.IsYoung(root) && !ForestTree.IsStump(root),"No worker replant, pass "+pass);
            Log("worker uprooted and replanted pass="+pass);
            Log("depot empty="+Depot().IsEmpty());
            if(pass<repeats){
                var mature=MatureInDaylight(root);
                while(mature.MoveNext())yield return null;
                Require(order && order.isActiveAndEnabled && ForestOrders.Continuous(order),"Repeat order ended");
                if(pass==0)Capture("renewed");
            }
        }
        at=Time.realtimeSinceStartup+15;
        while(order && order.isActiveAndEnabled && Time.realtimeSinceStartup<at)yield return null;
        Require(!order || !order.isActiveAndEnabled,"One-shot order did not finish");
        Require(ForestGrowth.IsYoung(root),"Seed lost after project release");
        Require(capturedStump,"No uprooting animation");
        Log("one-shot order finished");
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(RtsMode.General(worker) && RtsMode.General(second),"RTS did not release planting crew");
        change.Invoke(null,new object[]{1});
        yield return null;
        Require(!RtsMode.LocalEnabled(),"Could not turn RTS off");
        Log("RTS released both workers, normal mode restored");
        var firstPlot=root;
        // Use a clean site for logging. A stock lumber order would otherwise
        // start hauling the pile from the repeated felling test first.
        var clearSite=XYZ.zero;
        for(int x=8;x<16 && clearSite==XYZ.zero;x++)
            for(int z=-2;z<6;z++){
                var test=Ground(root.x+x,root.z+z);
                if(!ForestTree.TryPlant(test,out other))continue;
                Require(other.TryGrow(15),"Cannot mature tree for logging");
                clearSite=test;
                break;
            }
        Require(clearSite!=XYZ.zero,"No clear logging area");
        root=clearSite;
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        commands.CallCmdSpawnHarvestProject(root.ToVector3(),Quaternion.identity,true,16);
        at=Time.realtimeSinceStartup+1;
        while(Time.realtimeSinceStartup<at)yield return null;
        var logging=Array.Find(FindObjectsOfType<HarvestProject>(),p=>!ForestOrders.IsForest(p) && (int)p.AcceptedTypes==16);
        Require(logging && ForestOrders.LeaveStumps(logging),"Missing default stump setting");
        WheelAction("Project",logging.gameObject,IconKeys._Log.Get64())();
        yield return null;
        yield return null;
        Require(!ForestOrders.LeaveStumps(logging) && (int)logging.AcceptedTypes==16,"Stump flag changed tree filter");
        logging.Balise.radius=3;
        if(!logging.ReadyToAssignGoals())commands.CallCmdCommit(logging.gameObject);
        at=Time.realtimeSinceStartup+5;
        while(!logging.ReadyToAssignGoals() && Time.realtimeSinceStartup<at)yield return null;
        Require(logging.ReadyToAssignGoals(),"Logging order not confirmed");
        worker=Array.Find(FindObjectsOfType<Labor>(),w=>w.recepteur.IsEmpty());
        Require(worker,"Missing free logger");
        UIGameSelector.Select(worker.gameObject);
        Brix.UI.UIGameActor.AssignSelectionToProject(logging);
        timeout=Time.realtimeSinceStartup+60;
        bool hit=false;
        float note=0;
        while(trees.HasTree(root) && Time.realtimeSinceStartup<timeout){
            if(DamagedTree.GetAt(root) && !hit){hit=true;Capture("logger");}
            if(Time.realtimeSinceStartup>note){
                note=Time.realtimeSinceStartup+5;
                Log("log order at="+logging.Balise.position+" goals="+logging.GoalCounts()+" crew="+logging.CrewCount()+
                    " active="+logging.isActiveAndEnabled+" forest="+ForestOrders.IsForest(logging)+" hit="+hit);
            }
            yield return null;
        }
        Require(hit,"No worker chop under logging order");
        at=Time.realtimeSinceStartup+6;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(!trees.HasTree(root) && !ForestTree.IsStump(root),"Stump toggle did not prevent the stump");
        Capture("cleared");
        // CaptureScreenshot writes at the end of the frame, before teardown.
        yield return null;
        yield return null;
        Log("worker felling without a stump OK");

        // The previous trees can scatter timber nine cells from their
        // roots. Keep the entire plot clear of both felling
        // areas and check approaches, including the edge of the plateau.
        root=XYZ.zero;
        const int plotRadius=3;
        var layout=new ForestLayout();
        for(int dz=16;dz<=22 && root==XYZ.zero;dz++)for(int dx=-2;dx<=17;dx++){
            var center=Ground(firstPlot.x+dx,firstPlot.z+dz);
            if(center.y!=firstPlot.y || !ForestTree.CanPlant(center) || !RouteProbe.CanProbe(center))continue;
            layout.Build(center.x,center.z,plotRadius);
            int open=0;
            bool clear=true;
            for(int x=center.x-plotRadius;x<=center.x+plotRadius;x++)
            for(int z=center.z-plotRadius;z<=center.z+plotRadius;z++){
                if(!layout.Contains(x,z))continue;
                var cell=Ground(x,z);
                if(!ForestTree.CanPlant(cell,true))continue;
                if(cell.y!=center.y || !RouteProbe.CanProbe(cell))clear=false;
                open++;
            }
            if(clear && open>=8 && open<=13){root=center;break;}
        }
        Require(root!=XYZ.zero,"No clear second plot");
        Log("ordinary planting center "+root);
        commands.CallCmdSpawnHarvestProject(root.ToVector3(),Quaternion.identity,true,32);
        at=Time.realtimeSinceStartup+1;
        while(Time.realtimeSinceStartup<at)yield return null;
        var normal=Array.Find(FindObjectsOfType<HarvestProject>(),ForestOrders.IsForest);
        Require(normal && !ForestOrders.Continuous(normal),"Missing ordinary planting order");
        normal.Balise.radius=plotRadius;
        sites.Clear();
        normal.GetComponent<ForestZone>().Fill(normal.Balise,sites);
        Require(sites.Count>=8,"Too few ordinary planting sites");
        if(!normal.ReadyToAssignGoals())commands.CallCmdCommit(normal.gameObject);
        timeout=Time.realtimeSinceStartup+85;
        note=0;
        while(Time.realtimeSinceStartup<timeout && normal && normal.isActiveAndEnabled){
            if(Time.realtimeSinceStartup>note){
                note=Time.realtimeSinceStartup+8;
                int count=0;
                foreach(var cell in sites)if(ForestGrowth.IsYoung(cell))count++;
                Log("ordinary planting "+count+"/"+sites.Count+" crew="+normal.CrewCount()+" goals="+normal.GoalCounts());
                if(count>0 && normal.GoalCounts()<=2){
                    foreach(var member in crew)if(member.Project==normal)CheckCrew(normal,member);
                    foreach(var cell in sites)if(!ForestGrowth.IsYoung(cell)){
                        CheckGround(cell,"remaining");
                        Log("pending="+normal.GetComponent<ForestZone>().Pending(cell)+" tree="+trees.GetTree(cell)+
                            " character="+VolumeRegistry.HasVolumesWithPropertyAt(cell,VProperty.character));
                    }
                }
            }
            yield return null;
        }
        foreach(var cell in sites)Require(ForestGrowth.IsYoung(cell),"Unplanted site "+cell);
        Require(!normal || !normal.isActiveAndEnabled,"Ordinary planting did not finish");
        var grown=MatureInDaylight(root);
        while(grown.MoveNext())yield return null;
        // The entire growth cycle was accelerated to seconds. A passing worker
        // may still occupy a trunk location for several growth transitions.
        timeout=Time.realtimeSinceStartup+24;
        int waiting=0;
        do{
            waiting=0;
            foreach(var cell in sites){
                if((trees.GetTree(cell)>>4)==15 && !ForestGrowth.IsYoung(cell))continue;
                waiting++;
                double age;
                Log("delayed "+cell+" stage="+PlantedStage(cell,out age)+" age="+age+" tree="+trees.GetTree(cell));
                CheckGround(cell,"delayed");
                for(int h=0;h<12;h++){
                    var v=cell+XYZ.up*h;
                    foreach(var bit in new[]{VProperty.occupy,VProperty.obstacle,VProperty.natureBlocker,VProperty.fantome,VProperty.character}){
                        var blocker=VolumeRegistry.VolumeWithPropertyAt(v,bit);
                        if(blocker!=null)Log("blocker "+bit+" at "+v+" "+blocker.Name);
                    }
                    if(NatureRegistry.HasNatureAt(v))Log("nature at "+v);
                }
                if(VolumeRegistry.HasVolumesWithPropertyAt(cell,VProperty.character)){
                    Require(!trees.HasTree(cell),"Trunk spawned inside a character");
                    foreach(var member in crew)if(member.voxel.position==cell && member.IsAvailable()){
                        Log("Asking idle worker to leave occupied trunk "+cell);
                        jobs.CallCmdAddMoveToGoal(member.gameObject,firstPlot.ToVector3()+Vector3.forward*5,false,false);
                    }
                }
            }
            if(waiting==0)break;
            at=Time.realtimeSinceStartup+3;
            while(Time.realtimeSinceStartup<at)yield return null;
        }while(Time.realtimeSinceStartup<timeout);
        Require(waiting==0,"Grove has "+waiting+" delayed sites");
        at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        Capture("grove");
        yield return null;
        yield return null;
        Log("ordinary crew planted "+sites.Count+" sites without assignment");
        follow=false;
        foreach(var panel in panels)if(panel)panel.enabled=true;
        panels=null;
        var exit=Leave();
        while(exit.MoveNext())yield return null;
    }

    IEnumerator Leave()
    {
        typeof(Architecte).GetMethod("LeaveGame",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(FindObjectOfType<Architecte>(),null);
        while(SceneManager.GetActiveScene().name!="SceneMenu")yield return null;
        float at=Time.realtimeSinceStartup+4;
        while(Time.realtimeSinceStartup<at)yield return null;
        Require(ReferenceEquals(typeof(ForestGrowth).GetField("current",BindingFlags.Static|BindingFlags.NonPublic)
            .GetValue(null),null),"Growth manager survived map unload");
        Log("growth manager released");
    }
}
