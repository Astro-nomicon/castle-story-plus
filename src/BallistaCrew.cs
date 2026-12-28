using UnityEngine;
using UnityEngine.Networking;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components.CatapultSpace;
using Brix.UI.Icons;

public static class BallistaCrew
{
    internal static bool Free(Labor w)
    {
        return w && w.isActiveAndEnabled && w.Operable==null && w.Profession!=null &&
            (int)w.Profession.OccupationType==0 && w.recepteur.IsEmpty() && !BoltSupply.Holding(w);
    }
    public static void LockOperator(CatapultOperations gun,Labor worker){
        if(!worker || !BallistaRack.Present(gun))return;
        gun.GetComponent<BallistaRack>().hiring=worker;
        worker.Autonomy=AutonomyStatus.LockedToOperable;
    }
    public static void EndHire(CatapultOperations gun){
        if(BallistaRack.Present(gun))gun.GetComponent<BallistaRack>().hiring=null;
    }
    // The order already hired the worker. Hiring a second time calls AssignToIdle.
    public static bool Arrive(CatapultOperations gun,Labor worker){
        if(!gun || !worker || !BallistaRack.Assigned(gun,worker))return false;
        if(!gun.Operator && !gun.Hire(worker))return false;
        bool at=gun.GetComponent<BallistaRack>().AtControls(worker);
        if(!at)Debug.LogWarning("[Plus] Ballista arrival outside controls: "+worker.transform.position+" controls "+gun.GetComponent<Catapult>().GetPositionPilotage());
        return at;
    }
    internal static void Staff(CatapultOperations gun)
    {
        if(gun.Operator){
            if(!gun.GetComponent<BallistaRack>().AtControls(gun.Operator))
                Assign(gun.gameObject,gun.Operator.gameObject);
            return;
        }
        Labor nearest=null;
        float best=float.PositiveInfinity;
        foreach(var worker in Object.FindObjectsOfType<Labor>()){
            if(!Free(worker) || worker.affiliation.faction!=gun.affiliation.faction || !RtsMode.General(worker))continue;
            float distance=(worker.transform.position-gun.transform.position).sqrMagnitude;
            if(distance<best){best=distance;nearest=worker;}
        }
        if(nearest)Assign(gun.gameObject,nearest.gameObject);
    }
    public static bool CanInteract(Transform hovered,Labor worker)
    {
        if(!hovered || !worker)return false;
        var store=hovered.GetComponentInParent<BoltSupply>();
        if(store && Affiliation.BelongsToMe(store.gameObject) && (store.depot || store.ReadyOnBench))
            return store.CanHandle(worker);
        var rack=hovered.GetComponentInParent<BallistaRack>();
        if(!rack || !rack.isActiveAndEnabled || !Affiliation.BelongsToMe(rack.gameObject))return false;
        if(BoltSupply.Holding(worker))return BoltSupply.CanUnload(worker,rack);
        if(!Free(worker))return false;
        var gun=rack.GetComponent<CatapultOperations>();
        return gun && !gun.Operator && worker.affiliation.faction==gun.affiliation.faction;
    }
    public static bool Interact(CatapultOperations gun,Labor worker)
    {
        return gun && worker && (RtsMode.Staff(gun,worker) || Assign(gun.gameObject,worker.gameObject));
    }
    public static bool Assign(GameObject weapon,GameObject unit)
    {
        var gun=weapon ? weapon.GetComponent<CatapultOperations>() : null;
        if(!BallistaRack.Present(gun))return false;
        var worker=unit ? unit.GetComponent<Labor>() : null;
        if(!NetworkServer.active || !worker || worker.affiliation.faction!=gun.affiliation.faction)return true;
        if(BoltSupply.Holding(worker)){
            BoltSupply.Unload(worker,gun.GetComponent<BallistaRack>());
            return true;
        }
        if(worker.Operable as CatapultOperations!=gun && !Free(worker))return true;
        // A group move must not evict the first worker while he is walking.
        if(gun.Operator && gun.Operator!=worker)return true;
        if(!gun.Operator && !gun.Hire(worker))return true;
        RtsMode.PinGun(gun,worker);
        // Labor.SendOrder(User) calls LeaveOperation before it starts walking.
        // This is the work phase of the assignment we just accepted.
        gun.CrankAndAimInstruction.Send(worker,Labor.DecisionSource.Project);
        Debug.Log("[Plus] Ballista after dispatch "+worker.name+" operator="+(gun.Operator==worker)+
            " operable="+(worker.Operable as CatapultOperations==gun));
        return true;
    }
    public static bool Move(GameObject worker,GameObject obj)
    {
        return obj && Assign(obj,worker);
    }
    public static bool MovePoint(GameObject worker,Vector3 position,bool drop,bool queued)
    {
        if(!drop && !queued) foreach(var rack in BallistaRack.All){
            if(rack && (rack.transform.position-position).sqrMagnitude<2.25f)
                return Assign(rack.gameObject,worker);
        }
        return false;
    }
    public static bool Mobilize(GameObject unit)
    {
        var worker=unit.GetComponent<Labor>();
        if(!worker)return false;
        if(BallistaRack.Present(worker.Operable as Component))return true;
        if(!Free(worker))return false;
        float best=float.PositiveInfinity;
        GameObject nearest=null;
        foreach(var rack in BallistaRack.All){
            if(!rack || !rack.isActiveAndEnabled)continue;
            var gun=rack.GetComponent<CatapultOperations>();
            if(gun.Operator || gun.affiliation.faction!=worker.affiliation.faction)continue;
            float d=(unit.transform.position-rack.transform.position).sqrMagnitude;
            if(d<best){nearest=rack.gameObject;best=d;}
        }
        return nearest && Assign(nearest,unit);
    }
    public static void Leave(CatapultOperations gun)
    {
        var worker=gun.Operator;
        if(!worker)return;
        gun.GetComponent<BallistaRack>().LeaveDeck();
        gun.Fire(worker);
        RtsMode.Unstaff(worker);
        worker.Autonomy=AutonomyStatus.FreeAgent;
        worker.AssignToIdle();
    }
    public static void Recall()
    {
        if(!User.LocalUser)return;
        foreach(var rack in BallistaRack.All)
            if(rack && Affiliation.BelongsToMe(rack.gameObject))
                rack.GetComponent<BallistaNetwork>().Order(BallistaOrder.Leave);
    }
    public static Sprite WorkerIcon(Labor worker)
    {
        return worker && BallistaRack.Present(worker.Operable as Component) ?
            IconKey.FromString("CSP_Ballista").Get64() : null;
    }
}
