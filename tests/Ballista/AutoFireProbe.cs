using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Brix.Game;
using Brix.Engine;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.External.Factories;

// Isolated sandbox only. Keep both enemies in their lanes, but let the
// actual server, physics, crew and magazine perform the shot.
public sealed class AutoFireProbe : MonoBehaviour
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    Labor worker;
    BricktronDamageReceiver strong, weak;
    Vector3 spot, first, second;
    float deadline;

    void Update()
    {
        if (worker) worker.transform.position = spot;
        if (strong) strong.transform.position = first;
        if (weak) weak.transform.position = second;
        if (Time.realtimeSinceStartup > deadline) Finish("FAIL timeout");
    }

    void Finish(string result)
    {
        Debug.Log("[AutoFire] " + result);
        enabled = false;
        Application.Quit();
    }

    static GameObject Wall(int layer, Vector3 gun, Vector3 target)
    {
        var wall = new GameObject("Auto fire test wall");
        wall.layer = layer;
        wall.transform.position = Vector3.Lerp(gun, target, .6f) + Vector3.up;
        wall.AddComponent<BoxCollider>().size = new Vector3(.8f, 6, 2.5f);
        return wall;
    }

    static BricktronDamageReceiver Spawn(Vector3 p)
    {
        Brix.Legacy.AIGlobal.Spawn(new Factory.AssetKey("Test", "Corruptron"), p,
            Quaternion.identity, Faction.GetAllFactions().First(f => f.isAI), Occupation.Type.Corruptron, false);
        return FindObjectsOfType<BricktronDamageReceiver>().First(hp => hp.name.StartsWith("Corruptron") &&
            (hp.transform.position - p).sqrMagnitude < 4f);
    }

    IEnumerator Start()
    {
        deadline = Time.realtimeSinceStartup + 130;
        var rack = FindObjectOfType<BallistaRack>();
        var gun = rack.GetComponent<CatapultOperations>();
        var aim = rack.GetComponent<BallistaAim>();
        var target = typeof(BallistaAim).GetField("target", Hidden);
        var origin = rack.transform.position;
        first = origin + Vector3.left * 13f;
        second = first + Vector3.forward * 6f;
        strong = Spawn(first);
        weak = Spawn(second);
        spot = rack.GetComponent<Catapult>().GetPositionPilotage().ToVector3();
        worker = FindObjectsOfType<Labor>().First(w => !w.name.StartsWith("Corruptron") &&
            BallistaRack.DirectJob(gun, w) == OperatorActions.CrankAndAim);
        worker.transform.position = spot;
        gun.Hire(worker);
        rack.TryStore(BoltKind.Wood);
        typeof(BallistaAim).GetMethod("Automatic", Hidden).Invoke(aim, null);
        BallistaAim.RequestHoldFire(gun);
        yield return new WaitForSeconds(BallistaRack.ReloadSeconds + 1);
        // Give the heavier enemy less remaining health than the lighter one.
        // Start a fresh selection so an existing lock cannot mask a bad ranking.
        strong.MaxHP = 2400f;
        strong.CurrentHP = 700f;
        weak.MaxHP = 800f;
        weak.CurrentHP = weak.MaxHP;
        typeof(BallistaAim).GetMethod("Automatic", Hidden).Invoke(aim, null);
        yield return new WaitForSeconds(.6f);
        float hp = weak.CurrentHP;
        if (rack.Loaded != BoltKind.Wood || strong.CurrentHP != 700f || hp != 800f ||
            strong.MaxHP <= weak.MaxHP || (BricktronDamageReceiver)target.GetValue(aim) != strong) {
            Finish("FAIL open lane, HP or loading " + rack.Loaded + " " + strong.CurrentHP + "/" + hp + " " + target.GetValue(aim));
            yield break;
        }
        var lane = second;
        second = first + Vector3.right * 2.5f;
        yield return new WaitForSeconds(.6f);
        if ((BricktronDamageReceiver)target.GetValue(aim) != weak) {
            Finish("FAIL wooden bolt through front unit");
            yield break;
        }
        rack.TryStore(BoltKind.Iron);
        rack.CyclePreference();
        rack.CyclePreference();
        yield return new WaitForSeconds(.6f);
        if (rack.Loaded != BoltKind.Iron || (BricktronDamageReceiver)target.GetValue(aim) != weak) {
            Finish("FAIL switching bolts lost a reachable target");
            yield break;
        }
        // A fresh order must consider the newly reachable enemy behind it.
        typeof(BallistaAim).GetMethod("Automatic", Hidden).Invoke(aim, null);
        yield return new WaitForSeconds(.6f);
        if (rack.Loaded != BoltKind.Iron || (BricktronDamageReceiver)target.GetValue(aim) != strong || weak.CurrentHP != hp) {
            Finish("FAIL iron bolt through front unit");
            yield break;
        }
        Debug.Log("[AutoFire] wood and iron penetration OK");
        rack.CyclePreference();
        rack.CyclePreference();
        second = lane;
        var wall = Wall(rack.gameObject.layer, origin, first);
        yield return new WaitForSeconds(.6f);
        if ((BricktronDamageReceiver)target.GetValue(aim) != weak) {
            Finish("FAIL fallback to clear lane");
            yield break;
        }
        Debug.Log("[AutoFire] preferred 700/2400 HP over 800/800 HP, fell back when blocked");
        // Force a stale scan and erect a wall after traversal. The check
        // immediately before release must still reject the cached target.
        yield return new WaitForSeconds(12f);
        var lastWall = Wall(rack.gameObject.layer, origin, second);
        typeof(BallistaAim).GetMethod("Begin", Hidden).Invoke(aim, null);
        typeof(BallistaAim).GetField("nextScan", Hidden).SetValue(aim, Time.time + 30);
        yield return new WaitForSeconds(1f);
        if (rack.Loaded != BoltKind.Wood || aim.HasTarget || weak.CurrentHP != hp) {
            Finish("FAIL obstruction before release");
            yield break;
        }
        Debug.Log("[AutoFire] blocked discharge retained ammunition");
        // Reopen both lanes. Finish the wounded heavy before switching lanes.
        rack.TryStore(BoltKind.Wood);
        Destroy(wall);
        Destroy(lastWall);
        float timeout = Time.time + 10f;
        while (strong && strong.CurrentHP == 700f && Time.time < timeout) yield return null;
        yield return new WaitForSeconds(.6f);
        if (!strong || strong.CurrentHP != 220f || weak.CurrentHP != hp ||
            rack.Loaded != BoltKind.Empty || (BricktronDamageReceiver)target.GetValue(aim) != strong) {
            Finish("FAIL first hit or focus during reload " + (strong ? strong.CurrentHP : -1f) + "/" + weak.CurrentHP);
            yield break;
        }
        Debug.Log("[AutoFire] 700 -> 220 HP, kept focus with 800 HP enemy in range");
        timeout = Time.time + 7f;
        while (strong && strong.CurrentHP > 0 && Time.time < timeout) yield return null;
        BallistaAim.RequestHoldFire(gun);
        if ((strong && strong.CurrentHP > 0) || weak.CurrentHP != hp) {
            Finish("FAIL second shot did not finish the wounded enemy");
            yield break;
        }
        yield return new WaitForSeconds(BallistaRack.ReloadSeconds + 1f);
        if ((BricktronDamageReceiver)target.GetValue(aim) != weak || weak.CurrentHP != hp) {
            Finish("FAIL retarget after death");
            yield break;
        }
        Debug.Log("[AutoFire] finished wounded enemy and acquired next target");
        worker = null;
        strong = weak = null;
        typeof(Architecte).GetMethod("LeaveGame", Hidden).Invoke(FindObjectOfType<Architecte>(), null);
        while (SceneManager.GetActiveScene().name != "SceneMenu") yield return null;
        float until = Time.realtimeSinceStartup + 4f;
        while (Time.realtimeSinceStartup < until) yield return null;
        Finish("PASS");
    }
}
