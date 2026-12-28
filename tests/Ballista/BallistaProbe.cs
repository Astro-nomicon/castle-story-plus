using System;
using UnityEngine;
using Brix.External.Factories;
using Brix.Game.Components;
using Brix.Game.Factories;
using Key = Brix.External.Factories.Factory.AssetKey;

public static class BallistaProbe
{
    public static void Verify(Brix.Game.Utils.BlueprintMapper mapper)
    {
        try
        {
            var cat = new Key("Blueprints", "Catapult");
            var weapon = new Key("ObjetsDynamiques", "Catapulte");
            var plan = new Key("Blueprints", "CSP_Ballista");
            var result = new Key(weapon.Factory, "CSP_Ballista");
            var ids = new System.Collections.Generic.List<string>();
            foreach (var key in new[] { cat, plan })
            {
                var target = Factory.Peek(key).GetComponent<Blueprint>().BlueprintResult;
                var resolved = BlueprintAssetKeyResolver.Resolve(target);
                Debug.Log("[Ballista] " + key + " => " + target + " => " + resolved);
                if (mapper.GetMatchingConcreteAssetKey(key) != target || mapper.GetMatchingBlueprintAssetKey(target) != key)
                    throw new Exception("Mapping failed " + key);
                foreach (var k in new[] { key, target })
                {
                    var instance = Factory.Instantiate(k, false);
                    var frame = instance.transform.Find(k == key ? "CatapultFrame" : "Catapulte_Frame");
                    var footing = instance.GetComponent<MeshFilter>().sharedMesh;
                    var upper = frame.GetComponent<MeshFilter>().sharedMesh;
                    if ((footing.name == "Ballista base") != (key == plan) ||
                        (upper.name == "Ballista frame") != (key == plan))
                        throw new Exception("Unexpected model " + k);
                    var actual = instance.GetComponent<FactoryImprint>().AssetKey;
                    var id = actual.AssetId.ToString();
                    Debug.Log("[Ballista] instance " + actual + " id=" + instance.GetInstanceID() + " asset=" + id);
                    if (ids.Contains(id)) throw new Exception("Duplicate asset ID " + id);
                    ids.Add(id);
                    if (k == key && instance.GetComponent<Blueprint>().BlueprintResult != target)
                        throw new Exception("Instance lost build target " + key);
                    if (instance == Factory.Peek(k) || actual != k) throw new Exception("Instance mismatch " + k);
                }
                if (resolved != key || target != (key == cat ? weapon : result))
                    throw new Exception("Wrong blueprint " + key);
            }
            Debug.Log("[Ballista] PASS");
        }
        catch (Exception e) { Debug.LogError("[Ballista] FAIL " + e); }
        Application.Quit();
    }
}
