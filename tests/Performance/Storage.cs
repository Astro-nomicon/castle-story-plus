using System;
using System.Runtime.Serialization;
using Brix.Game.AI;
using Brix.Game.AI.KnowledgeSpace;
using Brix.Game.Semantique;

// Storage.ps1 keeps the game's selectors, delegate wrappers and score formulas.
// Only scene bindings, distance measurement and per-receiver bonuses are stubs.
public static class StorageProbe
{
    static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static readonly Labor worker = Empty<Labor>(), item = Empty<Labor>(), candidate = Empty<Labor>();
    static readonly Recepteur receiver = Empty<Recepteur>();
    static int distances, bonuses, mode;
    static float bonus;
    public static bool Missing(object o)
    {
        return o == null || (mode == 3 && ReferenceEquals(o,candidate)) || (mode == 4 && ReferenceEquals(o,receiver));
    }
    public static Recepteur Receiver(object o)
    {
        if (Missing(o) || !ReferenceEquals(o,candidate)) throw new Exception("candidate");
        return mode == 1 ? null : receiver;
    }
    public static bool Present(object o) { return o != null && mode != 2; }
    public static object Resource(object o)
    {
        if (!ReferenceEquals(o,item)) throw new Exception("item");
        return o;
    }
    public static float Distance(object a, object b)
    {
        if (Missing(a) || Missing(b)) return float.MaxValue;
        if (!ReferenceEquals(a,worker) || (!ReferenceEquals(b,receiver) && !ReferenceEquals(b,candidate))) throw new Exception("arguments");
        distances++;
        return ReferenceEquals(b,receiver) ? 27.5f : 13f;
    }
    public static float Pickup(object o)
    {
        if (!ReferenceEquals(o,receiver)) throw new Exception("receiver");
        bonuses++;
        return bonus;
    }
    public static float Store(object o, object cargo)
    {
        if (!ReferenceEquals(cargo,item)) throw new Exception("cargo");
        return Pickup(o);
    }
    public static void Main(string[] args)
    {
        var pickup = KnowledgeUtility.GetPickupDistance();
        var store = KnowledgeUtility.GetStorageDistance();
        bool patched = args[0] == "patched";
        for (int i = 0; i < 100; ++i)
        {
            pickup(worker, candidate);
            store(worker, candidate, item);
        }
        if (distances != (patched ? 200 : 400) || bonuses != 200) throw new Exception("call count");
        Console.WriteLine("{0}: 200 scores, {1} distance evaluations, {2} bonuses",args[0],distances,bonuses);
        int tests = 0;
        for (mode = 0; mode < 7; ++mode)
        foreach (float b in new[] { -3f, 0f, 0.125f, 14.5f, 16384f, 16384.5f })
        {
            var a = mode == 5 ? null : worker;
            var target = mode == 6 ? null : candidate;
            bonus = b;
            bonuses = 0;
            float expected = mode == 0 ? 27.5f-b : mode <= 2 ? 13f : float.MaxValue;
            if (pickup(a, target) != expected || store(a, target, item) != expected ||
                bonuses != (mode == 0 ? 2 : 0)) throw new Exception("mode " + mode);
            tests += 2;
        }
        Console.WriteLine("PASS {0} score checks", tests);
    }
}
