using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Brix.External.Factories;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Network;
using Brix.Lifecycle.Pooling;
using Brix.Transactions;
using UnityEngine.Networking;

// Runs on a disposable copy of the saved map with both siege weapons.
public sealed class BoltProbe : MonoBehaviour
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Static;
    const BindingFlags Fields=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    BallistaRack rack;
    CraftingStation station;
    Labor first,second;
    float deadline,checkAt;
    int step;
    Vector3 site;
    NetworkInstanceId retired;
    const string Bench="Workbench",Shop="MachineShop";
    ValidationResult Validate(string name){
        var plan=ObjectPoolSingleton.Request_Unsafe(new Factory.AssetKey("Blueprints",name),site,Quaternion.identity,true);
        var result=plan.GetComponent<ValidatorComponent>().Validate(null);
        ObjectPoolSingleton.Release(plan);
        return result;
    }
    void Dismantle(string name){
        retired=station.GetComponent<NetworkIdentity>().netId;
        var user=User.LocalUser.GetComponent<UNetBlueprint>();
        Check(BuildClaims.CanRemove(name,site,true,null),"live "+name+" removable");
        user.CallCmdPlaceAnti("Blueprints",name,site,Quaternion.identity,true,null);
        Check(!NetworkServer.FindLocalObject(retired),"station removed from server");
        Check(!BuildClaims.CanRemove(name,site,true,null),"late duplicate refused");
        user.CallCmdPlaceAnti("Blueprints",name,site,Quaternion.identity,true,null);
        user.CallCmdDestroyBluePrint(null);
    }
    bool Holding(Labor worker){
        return (bool)typeof(BoltSupply).GetMethod("Holding",Hidden).Invoke(null,new object[]{worker});
    }
    void Pickup(Labor worker){
        Check(BoltSupply.StationOrder(station,worker)!=null,"manual order available");
        var move=(Brix.Game.AI.InstructionType.LaborInstruction<GameObject>)typeof(BoltSupply)
            .GetMethod("MoveInstruction",Hidden).Invoke(null,null);
        move.Send(worker,station.gameObject,Labor.DecisionSource.User);
    }
    void Check(bool value,string label){
        if(!value)throw new Exception(label);
        Debug.Log("[Bolt] OK "+label);
    }
    void Finish(string result){
        Debug.Log("[Bolt] "+result);
        enabled=false;
        var map=GetComponent<MapProbe>();
        typeof(MapProbe).GetField("quit",Fields).SetValue(map,Time.realtimeSinceStartup);
        map.enabled=true;
    }
    void Update(){
        try{Run();}catch(Exception e){Finish("FAIL "+e);}
    }
    void Run(){
        if(step>0 && Time.realtimeSinceStartup>deadline)throw new Exception("Timeout at step "+step);
        if(step>0 && Time.realtimeSinceStartup>checkAt){
            checkAt=Time.realtimeSinceStartup+5;
            Debug.Log("[Bolt] step "+step+" station="+(station?BoltSupply.Save(station):-1)+
                " rack="+rack.Count+" first="+first.transform.position+" task="+first.CurrentTask+
                " next="+first.PendingTask+" thought="+first.Thought+" holding="+Holding(first)+","+Holding(second));
        }
        switch(step){
        case 0:
            deadline=Time.realtimeSinceStartup+125;
            rack=FindObjectOfType<BallistaRack>();
            var gun=rack.GetComponent<CatapultOperations>();
            var crew=FindObjectsOfType<Labor>().Where(w=>w.affiliation.faction==gun.affiliation.faction &&
                w.Profession!=null && (int)w.Profession.OccupationType==0 && w.recepteur.IsEmpty() && w.Operable==null)
                .OrderBy(w=>(w.transform.position-rack.transform.position).sqrMagnitude).ToArray();
            first=crew[0];second=crew[1];
            var key=Factory.Peek(new Factory.AssetKey("Blueprints","Workbench")).GetComponent<Blueprint>().BlueprintResult;
            site=rack.transform.position+Vector3.left*8;
            Check(Validate(Bench)==ValidationResult.Buildable,"empty site");
            station=Transactor.SpawnUNet(key,gun.affiliation.faction,site,
                Quaternion.identity,null,true).GetComponent<CraftingStation>();
            while(rack.FreeSlots>0)rack.TryStore(BoltKind.Wood);
            break;
        case 1:
            BoltSupply.Restore(station,1);
            Check(BoltSupply.Blocked(station),"restored output blocks queue");
            Pickup(first);
            break;
        case 2:
            if(!Holding(first))return;
            Check(!BoltSupply.Blocked(station) && BoltSupply.Save(station)==1,"one in transit, slot free");
            var recipe=new Recipe();
            typeof(Recipe).GetField("info",Fields).SetValue(recipe,typeof(BoltSupply).GetField("wood",Hidden).GetValue(null));
            Check(BoltSupply.Produce(recipe,station.recepteur) && BoltSupply.Blocked(station) &&
                BoltSupply.Save(station)==2,"next bolt ready during first transfer");
            Pickup(second);
            break;
        case 3:
            if(!Holding(second))return;
            Check(Holding(first) && BoltSupply.Save(station)==2 && !BoltSupply.Blocked(station),"two real carriers");
            typeof(BallistaRack).GetProperty("State",Fields).SetValue(rack,(ushort)0,null);
            BallistaCrew.Assign(rack.gameObject,second.gameObject);
            break;
        case 4:
            if(Holding(second))return;
            Check(rack.Count==1 && Holding(first) && BoltSupply.Save(station)==1,"reverse delivery");
            BallistaCrew.Assign(rack.gameObject,first.gameObject);
            break;
        case 5:
            if(Holding(first))return;
            Check(rack.Count==2 && BoltSupply.Save(station)==0 && !BoltSupply.Blocked(station),"no duplicate or phantom");
            BoltSupply.Restore(station,1);
            break;
        case 6:
            if(rack.Count<3)return;
            Check(BoltSupply.Save(station)==0 && rack.Count==3,"automatic delivery");
            BoltSupply.Restore(station,1);
            break;
        case 7:
            if(BoltSupply.Blocked(station))return;
            var cancel=(Action)typeof(BallistaRack).GetField("CancelDelivery",Fields).GetValue(rack);
            Check(cancel!=null,"automatic trip in flight");
            cancel();
            cancel();
            Check(BoltSupply.Save(station)==1 && BoltSupply.Blocked(station) && rack.Count==3,"single refund after cancellation");
            Dismantle(Bench);
            break;
        case 8:
            Check(Validate(Bench)==ValidationResult.Buildable,"same site next frame");
            var shop=Factory.Peek(new Factory.AssetKey("Blueprints",Shop)).GetComponent<Blueprint>().BlueprintResult;
            station=Transactor.SpawnUNet(shop,rack.GetComponent<CatapultOperations>().affiliation.faction,site,
                Quaternion.identity,null,true).GetComponent<CraftingStation>();
            BoltSupply.Restore(station,1);
            break;
        case 9:
            if(rack.Count<4)return;
            Check(rack.Count==4 && BoltSupply.Save(station)==0,"iron delivery from workshop");
            Dismantle(Shop);
            break;
        case 10:
            Check(Validate(Shop)==ValidationResult.Buildable,"workshop site free");
            var user=User.LocalUser.GetComponent<UNetBlueprint>();
            user.CallCmdSpawnPlacedBlueprint("Blueprints",Bench,site,Quaternion.identity,false,null,false);
            var plan=FindObjectsOfType<Blueprint>().First(bp=>bp.AssetKey.Name==Bench && (bp.transform.position-site).sqrMagnitude<.1f);
            Check(BuildClaims.LivePlan(plan.gameObject),"new plan cancellable");
            user.CallCmdDestroyBluePrint(plan.gameObject);
            break;
        case 11:
            Check(Validate(Bench)==ValidationResult.Buildable,"cancelled plan freed site");
            var net=User.LocalUser.GetComponent<UNetBlueprint>();
            var nearby=site+Vector3.forward*5;
            net.CallCmdSpawnPlacedBlueprint("Blueprints",Bench,nearby,Quaternion.identity,false,null,false);
            var marker=FindObjectsOfType<Blueprint>().First(bp=>bp.AssetKey.Name==Bench && (bp.transform.position-nearby).sqrMagnitude<.1f);
            net.CallCmdSendBlueprintsToNewProject(new[]{marker.gameObject});
            var machine=Factory.Peek(new Factory.AssetKey("Blueprints",Bench)).GetComponent<Blueprint>().BlueprintResult;
            station=Transactor.SpawnUNet(machine,rack.GetComponent<CatapultOperations>().affiliation.faction,site,
                Quaternion.identity,null,true).GetComponent<CraftingStation>();
            break;
        case 12:
            var project=FindObjectsOfType<BuildGoalProvider>().First(x=>x.TrackedBlueprints.Any(bp=>bp && bp.AssetKey.Name==Bench));
            var orders=User.LocalUser.GetComponent<UNetBlueprint>();
            orders.CallCmdPlaceAnti("Blueprints",Bench,site,Quaternion.identity,false,project.gameObject);
            orders.CallCmdPlaceAnti("Blueprints",Bench,site,Quaternion.identity,false,project.gameObject);
            var removals=project.TrackedBlueprints.Where(bp=>bp && bp.IsAnti && bp.AssetKey.Name==Bench).ToArray();
            Check(removals.Length==1,"one queued removal for two requests");
            removals[0].MorphToObject();
            break;
        case 13:
            Check(Validate(Bench)==ValidationResult.Buildable,"queued removal freed site");
            Finish("PASS");
            break;
        }
        step++;
    }
}
