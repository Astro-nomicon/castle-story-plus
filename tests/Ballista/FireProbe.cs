using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.External.Factories;

// Isolated sandbox only. Supply bolts and hold both characters at their test cells.
public class FireProbe : MonoBehaviour
{
    Labor worker;
    BricktronDamageReceiver enemy;
    Vector3 site, spot;
    float deadline;

    void Update()
    {
        if (worker) worker.transform.position = spot;
        if (enemy) enemy.transform.position = site;
        if (Time.realtimeSinceStartup > deadline) Finish("FAIL timeout");
    }

    void Finish(string result)
    {
        Debug.Log("[Fire] " + result);
        enabled = false;
        Application.Quit();
    }

    IEnumerator Start()
    {
        deadline = Time.realtimeSinceStartup + 90;
        var rack = FindObjectOfType<BallistaRack>();
        var gun = rack.GetComponent<CatapultOperations>();
        var catapult = rack.GetComponent<Catapult>();
        site = rack.transform.position + Vector3.left * 13f;
        Brix.Legacy.AIGlobal.Spawn(new Factory.AssetKey("Test", "Corruptron"), site,
            Quaternion.identity, Faction.GetAllFactions().First(f => f.isAI), Occupation.Type.Corruptron, false);
        yield return new WaitForSeconds(3);
        enemy = FindObjectsOfType<BricktronDamageReceiver>().First(w => w.name.StartsWith("Corruptron"));
        spot = catapult.GetPositionPilotage().ToVector3();
        rack.TryStore(BoltKind.Wood);
        rack.TryStore(BoltKind.Iron);
        worker = FindObjectsOfType<Labor>().First(w => !w.name.StartsWith("Corruptron") &&
            BallistaRack.DirectJob(gun, w) == OperatorActions.CrankAndAim);
        worker.transform.position = spot;
        gun.Hire(worker);
        gun.RequestHoldFire();
        typeof(BallistaAim).GetMethod("SetManual",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
            .Invoke(rack.GetComponent<BallistaAim>(),new object[]{null,site+Vector3.up,Vector3.up});
        var aim=rack.GetComponent<BallistaAim>();
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var begin=typeof(BallistaAim).GetMethod("Begin",flags);
        var running=typeof(BallistaAim).GetProperty("Running",flags);
        float started = Time.time;
        foreach (var kind in new[] { BoltKind.Wood, BoltKind.Iron })
        {
            while (rack.Loaded == BoltKind.Empty) yield return null;
            if (rack.Loaded != kind || Time.time - started < BallistaRack.ReloadSeconds)
            {
                Finish("FAIL reload " + kind);
                yield break;
            }
            float hp = enemy.CurrentHP;
            started = Time.time;
            if(kind==BoltKind.Wood)begin.Invoke(aim,null);
            else if(!(bool)running.GetValue(aim,null)){Finish("FAIL stopped after wood");yield break;}
            bool seen = false;
            while (Time.time - started < 12f && enemy.CurrentHP >= hp)
            {
                yield return null;
                var bolt = FindObjectOfType<BallistaBolt>();
                if (bolt && bolt.Kind == kind) seen = true;
            }
            Debug.Log("[Fire] " + kind + " HP " + hp + " -> " + enemy.CurrentHP);
            if (!seen || enemy.CurrentHP >= hp || rack.Loaded != BoltKind.Empty)
            {
                Finish("FAIL " + kind);
                yield break;
            }
        }
        if (rack.Count != 0 || !rack.TryStore(BoltKind.Wood))
        {
            Finish("FAIL reserve");
            yield break;
        }
        var obstacle = new GameObject("Test obstruction");
        obstacle.layer = rack.gameObject.layer;
        obstacle.transform.position = site + new Vector3(6,1,0);
        obstacle.AddComponent<BoxCollider>().size = new Vector3(1,6,6);
        float remaining = enemy.CurrentHP;
        begin.Invoke(aim,null);
        yield return new WaitForSeconds(BallistaRack.ReloadSeconds + 2f);
        bool blocked = enemy.CurrentHP == remaining && !(bool)running.GetValue(aim,null)
            && rack.Loaded == BoltKind.Empty && rack.Count == 0;
        Destroy(obstacle);
        gun.Fire(worker);
        Finish(blocked ? "PASS" : "FAIL obstruction");
    }
}
