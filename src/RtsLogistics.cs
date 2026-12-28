using System;
using System.Collections.Generic;
using Brix.Game.AI;
using Brix.Game.AI.KnowledgeSpace;
using Brix.Game.AI.Nodes;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Semantique;
using Motus.Behavior;
using UnityEngine;
using UnityEngine.Networking;

public static class RtsLogistics
{
    // Keep this value on the worker. Stock and resource searches cache their
    // results for a whole decision frame, which can include several worksites.
    public struct Lookup
    {
        internal long frame, generation;
        internal Vector3 origin;
        internal int radius;
    }

    internal static bool Within(Vector3 source, Vector3 target, int radius)
    {
        if (radius <= 0) return true;
        float x = target.x - source.x, z = target.z - source.z;
        return x*x + z*z <= radius*radius;
    }

    public static bool Near(Labor worker, Vector3 target)
    {
        int radius = RtsMode.Radius(worker);
        return radius <= 0 || Within(worker.transform.position, target, radius);
    }

    // IsMatchFor/CanFetch run before the worker gets the task. Limit this
    // override to the synchronous lookup, never across a behavior-tree yield.
    [ThreadStatic] static Component evaluating;

    // At this early stage the native project only checks that storage exists.
    // Its beacon can be far from the excavation. Do not select or reserve a
    // route here. The concrete goal and the actual trip both use the radius.
    [ThreadStatic] static bool preflight;
    public static GameObject CheckStorage(Labor w, GameObject item)
    {
        bool saved = preflight;
        try { preflight = true; return w.BestRecepteurToStore(item); }
        finally { preflight = saved; }
    }
    public static GameObject CheckResources(Labor w, Description need)
    {
        bool saved = preflight;
        try { preflight = true; return w.Find(need); }
        finally { preflight = saved; }
    }

    static Vector3 WorkSite(Labor w)
    {
        if (evaluating) return evaluating.transform.position;
        var station = w.Operable as Component;
        if (station && !(station is Project)) return station.transform.position;
        var goal = w.Goal;
        if (goal) return goal.transform.position;
        // After digging the goal may already be gone. The worker holding the
        // mined material is still at the dig, unlike the project beacon.
        if (w.recepteur && !w.recepteur.IsEmpty()) return w.transform.position;
        var project = w.Project;
        if (project && !(project is IdleProject) && project.Balise)
            return project.Balise.transform.position;
        return w.transform.position;
    }

    public static long Stamp(long frame, Labor worker, ref Lookup query)
    {
        int radius = preflight && ReferenceEquals(evaluating,null) ? 0 : RtsMode.Radius(worker);
        var origin = radius <= 0 ? Vector3.zero : WorkSite(worker);
        // The game's cache compares strictly greater-than, not inequality.
        if (query.generation == 0 || query.frame != frame || query.radius != radius ||
            query.origin.x != origin.x || query.origin.z != origin.z) {
            query.frame = frame;
            query.radius = radius;
            query.origin = origin;
            query.generation++;
        }
        return query.generation;
    }

    public static bool Candidate(ref Lookup query, IGameComponent item)
    {
        // The unrestricted path must not touch the scene or item transform.
        return query.radius <= 0 || InRange(ref query, item);
    }

    static bool InRange(ref Lookup query, IGameComponent item)
    {
        var c = item as Component;
        return c && Within(query.origin, c.transform.position, query.radius);
    }

    public static GameObject ForBlueprint(Labor w, Recepteur receiver, Component goal)
    {
        var saved = evaluating;
        try { evaluating = goal; return w.Find(receiver); }
        finally { evaluating = saved; }
    }

    public static GameObject ForIngredients(Labor w, Description remaining, Component goal)
    {
        var saved = evaluating;
        try { evaluating = goal; return w.Find(remaining); }
        finally { evaluating = saved; }
    }

    public static GameObject ForProfile(Labor w, Profile profile, Component goal)
    {
        var saved = evaluating;
        try { evaluating = goal; return w.Find(profile); }
        finally { evaluating = saved; }
    }

    public static GameObject ForRecipe(Func<Description, GameObject> find, Description recipe, Component station)
    {
        var saved = evaluating;
        try { evaluating = station; return find(recipe); }
        finally { evaluating = saved; }
    }

    public static GameObject Storage(Labor w, GameObject item, Component site)
    {
        var saved = evaluating;
        try { evaluating = site; return w.BestRecepteurToStore(item); }
        finally { evaluating = saved; }
    }

    // The operator stays hired. An independent carrier uses the ordinary
    // barrel and Catapult.Armer, without executing the operator's Hire step.
    sealed class SupplyPoint
    {
        internal CatapultOperations gun;
        internal Catapult machine;
        internal Labor carrier;
        internal Brix.Game.AI.Task trip;
        internal float retry;
    }
    static readonly List<SupplyPoint> points = new List<SupplyPoint>();
    static Brix.Game.AI.InstructionType.LaborInstruction delivery;

    public static void Register(IOperable<Labor> instance)
    {
        var gun = instance as CatapultOperations;
        if (!gun || BallistaRack.Present(gun)) return;
        foreach (var point in points) if (point.gun == gun) return;
        points.Add(new SupplyPoint { gun = gun, machine = gun.GetComponent<Catapult>() });
    }

    public static void Forget(IOperable<Labor> instance)
    {
        if (!(instance is CatapultOperations)) return;
        for (int i = points.Count - 1; i >= 0; --i)
            if (ReferenceEquals(points[i].gun, instance)) points.RemoveAt(i);
    }

    public static void Clear() { points.Clear(); }

    public static bool SeparateLoader(Labor w) { return RtsMode.Enabled(w); }

    static bool EmptyGun(SupplyPoint point, Labor w)
    {
        var gun = point.gun;
        return gun && gun.isActiveAndEnabled && gun.IsStillAlive &&
            gun.faction == w.faction && point.machine && point.machine.control &&
            !BallistaRack.Present(gun) && point.machine.PeutArmer();
    }

    static SupplyPoint Choose(Labor w, out GameObject barrel)
    {
        barrel = null;
        if (!NetworkServer.active || points.Count == 0 || !RtsMode.Enabled(w) ||
            !RtsMode.General(w) || !BallistaCrew.Free(w)) return null;
        int radius = RtsMode.Radius(w);
        var start = w.transform.position;
        float best = float.MaxValue;
        SupplyPoint selected = null;
        foreach (var point in points) {
            if (!ReferenceEquals(point.carrier,null) && (!point.carrier || !point.carrier.isActiveAndEnabled ||
                point.carrier.CurrentTask != point.trip)) {
                point.carrier = null;
                point.trip = null;
            }
            if (point.carrier || point.retry > Time.time || !EmptyGun(point, w)) continue;
            var target = point.gun.transform.position;
            float distance = (target - start).sqrMagnitude;
            if (distance >= best || !Within(start, target, radius) ||
                !Knowledge.Instance.CanReach(w, point.gun, -1)) continue;
            var shell = ForProfile(w, Adjectif.explosiveBarrel.Profile, point.gun);
            if (!shell || !w.recepteur.HasRoomFor(shell)) continue;
            best = distance;
            selected = point;
            barrel = shell;
        }
        return selected;
    }

    public static OrderPackage<Labor> Delivery(Labor worker)
    {
        GameObject barrel;
        if (Choose(worker, out barrel) == null) return null;
        if (delivery == null) delivery = new Brix.Game.AI.InstructionType.LaborInstruction(
            "CSP_CatapultSupply", Brix.UI.Icons.IconKeys._Explosive_Barrel, Carry);
        return Order.Package.Of<Labor>(delivery, Labor.DecisionSource.Project);
    }

    static Node Carry(Labor w)
    {
        GameObject barrel;
        var point = Choose(w, out barrel);
        if (point == null) return Node.Empty;
        Brix.Game.AI.Task trip = null;
        bool loaded = false;
        return Node.Sequence
            .Do((Func<bool>)(() => {
                if (!w || !barrel || point.carrier || !EmptyGun(point, w) ||
                    !RtsMode.Enabled(w) || !RtsMode.General(w) || !BallistaCrew.Free(w)) return false;
                point.carrier = w;
                point.trip = trip = w.CurrentTask;
                return true;
            }))
            .Do((Func<StaticNode>)(() => PickUpNode.GoPickUp(w, barrel.GetComponent<GameComponent>(), 1)))
            .Do((Func<bool>)(() => w && EmptyGun(point, w) &&
                w.recepteur.FirstObjectOf(Adjectif.explosiveBarrel, out barrel)))
            .Do((Func<StaticNode>)(() => NavigationNodes.RunToExactly(w,
                Location.LeadingTo(point.gun.transform.position, 3, true))))
            .Do((Func<bool>)(() => {
                if (!w || point.carrier != w || !EmptyGun(point, w) || !barrel ||
                    !w.recepteur.Carries(barrel) || !RtsMode.Enabled(w) || !RtsMode.General(w)) return false;
                point.machine.Armer(barrel);
                loaded = point.gun.CatapultHasAmmo();
                return loaded;
            }))
            .Finally(() => {
                if (ReferenceEquals(point.carrier, w) && point.trip == trip) {
                    point.carrier = null;
                    point.trip = null;
                    if (!loaded) point.retry = Time.time + 3f;
                }
            }).ToNode;
    }
}
