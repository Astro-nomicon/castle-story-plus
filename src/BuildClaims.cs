using System;
using System.Collections.Generic;
using Brix.Game.AI;
using Brix.Game.AI.Nodes;
using Brix.Game.Components;
using Brix.Game.Components.Volumes;
using Brix.Game.Semantique;
using Motus.Behavior;
using UnityEngine;
using UnityEngine.Networking;

// Knowledge.ReserveUntil protects the source object. This second reservation
// protects the missing quantity at the destination, across all sources.
// The only owner is the blueprint's BuildGoal. Never modify CurrentCapacity,
// which is also used to accept the delivery and to decide when to build.
public sealed class BuildClaims
{
    // Two players can cancel the same plan, or the host can finish it before
    // the second command arrives. The native owner check dereferences it first.
    public static bool LivePlan(GameObject plan)
    {
        if(!plan || !plan.activeInHierarchy)return false;
        var imprint=plan.GetComponent<Brix.External.Factories.FactoryImprint>();
        var side=plan.GetComponent<AffiliationComponent>();
        return imprint && !imprint.Released && side && side.faction && side.faction.OwnerSyncList!=null;
    }

    static bool StationPlan(string key){return key=="Workbench" || key=="MachineShop";}

    // Reject a late station removal before spawning an anti-blueprint. Never
    // clear the cell itself: an entirely different building may occupy it now.
    public static bool CanRemove(string name,Vector3 position,bool instant,GameObject project)
    {
        if(!instant && (!project || !project.activeInHierarchy || !project.GetComponent<BuildGoalProvider>()))return false;
        if(!StationPlan(name))return true;
        var cell=Brix.Engine.XYZ.FromVector3(position);
        foreach(var v in VolumeRegistry.VolumesWithPropertyAt(cell,VProperty.fantome)){
            var other=v.GameObject ? v.GameObject.GetComponent<Blueprint>() : null;
            if(other && other.isServer && other.IsAnti && other.AssetKey.Name==name)return false;
        }
        foreach(var v in VolumeRegistry.VolumesWithPropertyAt(cell,VProperty.occupy)){
            var station=v.GameObject ? v.GameObject.GetComponent<CraftingStation>() : null;
            if(station && station.isActiveAndEnabled && station.GetType().Name==name &&
               (station.transform.position-position).sqrMagnitude<.01f)return true;
        }
        return false;
    }

    // Both native removal paths used to release the local object first and
    // rely on a later OnDestroy to tell the other players about it.
    public static void ReleaseStation(GameObject obj)
    {
        if(!obj)return;
        if(NetworkServer.active){
            var blueprint=obj.GetComponent<Blueprint>();
            var supplies=obj.GetComponent<BoltSupply>();
            if((supplies && !supplies.depot) || (blueprint && blueprint.IsAnti && StationPlan(blueprint.AssetKey.Name))){
                GameComponentExtender.SafeNetworkDestroy(obj);
                return;
            }
        }
        Brix.Lifecycle.Pooling.ObjectPoolSingleton.Release(obj);
    }

    struct Trip
    {
        public Task Task;
        public Type Material;
        public int Units;
    }

    readonly List<Trip> trips = new List<Trip>(4);

    // Task identity matters: a worker may receive a replacement instruction
    // for the very same blueprint before the old instruction finishes.
    void Remove(Task ended)
    {
        for (int i = trips.Count - 1; i >= 0; --i) {
            var task = trips[i].Task;
            if (task == ended || GameComponentExtender.IsNullOrReleased(task.Worker) ||
                task.Worker.CurrentTask != task)
                trips.RemoveAt(i);
        }
    }

    public static void End(object state, Task ended)
    {
        if (state != null) ((BuildClaims)state).Remove(ended);
    }

    int Remaining(Description need, Type material, Task except)
    {
        int free = need.Value(material);
        for (int i = 0; i < trips.Count; ++i) {
            var trip = trips[i];
            if (trip.Material == material && trip.Task != except) free -= trip.Units;
        }
        return Math.Max(0, free);
    }

    static int Available(BuildClaims claims, Description need, Type material)
    {
        return claims == null ? need.Value(material) : claims.Remaining(need, material, null);
    }

    // Report "already enough workers" rather than "materials missing" when
    // the last item is on its way and therefore absent from storage.
    public static bool AllInTransit(BuildGoal goal, object state)
    {
        if (state == null) return false;
        var claims = (BuildClaims)state;
        claims.Remove(null);
        if (claims.trips.Count == 0) return false;
        var need = goal.recepteur.CurrentCapacity;
        foreach (var pair in need.DicoAdjectif)
            if (pair.Value is Ressource && claims.Remaining(need, pair.Key, null) > 0) return false;
        return true;
    }

    static void Add(ref object state, Task task, Type material, int units)
    {
        if (state == null) state = new BuildClaims();
        var trips = ((BuildClaims)state).trips;
        // A load of several planks is one trip. Merge the individual
        // inventory entries so matching scales with carriers, not planks.
        for (int i = trips.Count - 1; i >= 0; --i) {
            var trip = trips[i];
            if (trip.Task != task || trip.Material != material) continue;
            trip.Units += units;
            trips[i] = trip;
            return;
        }
        trips.Add(new Trip { Task = task, Material = material, Units = units });
    }

    // A speculative match must not reserve anything. Recheck on execution
    // because several workers can have selected this goal in the same tick.
    public static GameObject Find(Labor worker, Recepteur target, object state)
    {
        var first = RtsLogistics.ForBlueprint(worker, target, target);
        if (state == null || !first || !NetworkServer.active) return first;
        var claims = (BuildClaims)state;
        claims.Remove(null);
        if (claims.trips.Count == 0) return first;
        var material = Apparence.PrincipaleOf(first);
        var need = target.CurrentCapacity;
        if (material == null || need.Get(material) == null ||
            claims.Remaining(need, material.GetType(), null) >= Math.Max(1, material.valeur))
            return first;

        // The first choice is fully booked. Ask the game's ordinary resource
        // search for another ingredient, retaining its path and storage rules.
        // Avoid allocating a description for the common last-item case.
        Description remaining = null;
        foreach (var pair in need.DicoAdjectif) {
            var item = pair.Value as Ressource;
            if (item == null || claims.Remaining(need, pair.Key, null) <= 0) continue;
            if (remaining == null) remaining = new Description();
            remaining.Add(item);
        }
        if (remaining == null) return null;
        var other = RtsLogistics.ForIngredients(worker, remaining, target);
        // GetWorkNode takes the direct store branch whenever the worker
        // already has a fitting item. Do not send a booked load there.
        if (worker.recepteur.Carries(first) && (!other || !worker.recepteur.Carries(other))) return null;
        return other;
    }

    public static Node Pickup(Labor worker, Recepteur target, int limit, ref object state)
    {
        if (!NetworkServer.active || worker.CurrentTask == null)
            return PickUpNode.FindAndPickUp(worker, target, limit);
        End(state, worker.CurrentTask);
        var item = Find(worker, target, state);
        if (!item) return Node.FailWork<Exceptions.CannotFindWhatINeedToPickUp>();
        var source = item.GetComponent<GameComponent>();
        var material = Apparence.PrincipaleOf(item);
        var need = target.CurrentCapacity;
        if (material == null || need.Get(material) == null)
            return PickUpNode.GoPickUp(worker, source, limit);

        int unit = Math.Max(1, material.valeur);
        int missing = Available((BuildClaims)state, need, material.GetType());
        int count = Math.Min(limit, missing / unit);
        if (count < 1) return Node.FailWork<Exceptions.GoalTooCrowded>();
        // StoreEverything takes multiple objects of the selected key, even
        // when there is just one slot left in the blueprint.
        var capacity = worker.recepteur.CurrentCapacity;
        int hands = capacity.Value(material);
        if (hands > 0) count = Math.Min(count, Math.Max(1, hands / unit));
        int space = capacity.Value(typeof(Encombrement));
        if (space > 0 && count > 1) {
            int bulk = source.apparence.description.Value(typeof(Encombrement));
            if (bulk > 0) count = Math.Min(count, Math.Max(1, space / bulk));
        }
        var parent = source.ParentRecepteur;
        if (parent && count > 1) {
            int stock = 0;
            foreach (var stored in parent.StoredItems)
                if (stored.AssetKey == source.AssetKey && ++stock >= count) break;
            count = Math.Min(count, Math.Max(1, stock));
        }
        Add(ref state, worker.CurrentTask, material.GetType(), count * unit);
        return PickUpNode.GoPickUp(worker, source, count);
    }

    // A manual delivery may have filled the last slot during the walk.
    // This guard runs immediately before the native pickup transaction.
    public static bool BeforeTake(Labor worker, GameComponent source, ref int count, object state)
    {
        if (state == null) return true;
        var claims = (BuildClaims)state;
        claims.Remove(null);
        for (int i = 0; i < claims.trips.Count; ++i) {
            var trip = claims.trips[i];
            if (trip.Task != worker.CurrentTask) continue;
            var item = Apparence.PrincipaleOf(source);
            if (item == null || item.GetType() != trip.Material) return false;
            int free = claims.Remaining(worker.Goal.recepteur.CurrentCapacity, trip.Material, trip.Task);
            count = Math.Min(count, Math.Min(free, trip.Units) / Math.Max(1, item.valeur));
            return count > 0;
        }
        return true;
    }

    // Replace the estimate with the cargo actually obtained. This also covers
    // direct deliveries by a worker who already had the item in their hands.
    public static Node Store(Labor worker, GameComponent goal, ref object state)
    {
        if (!NetworkServer.active || worker.CurrentTask == null)
            return StoreNode.GoStoreIn(worker, goal);
        End(state, worker.CurrentTask);
        var target = goal.recepteur;
        var need = target.CurrentCapacity;
        bool accepted = false;
        foreach (var item in worker.recepteur.StoredItems) {
            if (!target.HasRoomFor(item)) continue;
            var material = item.Principale;
            if (material != null && need.Get(material) != null) {
                int unit = Math.Max(1, material.valeur);
                if (Available((BuildClaims)state, need, material.GetType()) < unit) continue;
                Add(ref state, worker.CurrentTask, material.GetType(), unit);
            }
            accepted = true;
        }
        if (!accepted) return Node.FailWork<Exceptions.GoalTooCrowded>();
        return StoreNode.GoStoreIn(worker, goal);
    }
}
