using Brix.Lifecycle.Pooling;
using UnityEngine.Networking;
using System.Collections.Generic;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Network;
using Brix.Input;
using System.Linq;
using Brix.Engine;
using System;
using UnityEngine;
using Brix.Assets;
using Brix.External.Factories;
using System.Collections;
using Brix.Game;
public class MapProbe : MonoBehaviour
{
    public static void Picked(Factory.AssetKey k) { Log("picker request " + k); }
    static bool booted, leaving;
    static MoonSharp.Interpreter.Table ui;
    public static void Capture(string path, MoonSharp.Interpreter.Table table)
    {
        if (path.Replace('\\', '/').EndsWith("/Menus/GameMenu.lua")) ui = table;
    }
    public static void Boot() { if (booted) return; booted = true; var go = new GameObject("Lab"); DontDestroyOnLoad(go); go.AddComponent<MapProbe>(); }
    static void Log(object s) { Debug.Log("[Lab] " + s); }
    IEnumerator Start()
    {
        Log("menu");
        yield return new WaitForSeconds(3);
        GameParam.Map = AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
        GameParam.Gamemode = AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
        GameParam.Preset = AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794", null, (AssetQueryParameters)15, (AssetPlayableContext)255);
        if (System.IO.File.Exists("reload.flag")) GameParam.Map = AssetDispensary.saves.SendSaveQuery((Asset_Map.SaveType)4, (AssetQueryParameters)15, (AssetPlayableContext)255).First();
        Log("starting " + GameParam.Map + " " + GameParam.Gamemode + " " + GameParam.Preset);
        GameParam.StartGame(delegate { Log("started"); });
    }
    float tick, ready, quit;
    int step;
    List<GameObject> plans = new List<GameObject>();
    Vector3 center;
    Vector3 Spot(int x, int z)
    {
        var p = Architecte.SurfaceRaycast(center + new Vector3(x, 12, z), 40, true);
        return new Vector3(Mathf.Round(p.x), Mathf.Round(p.y), Mathf.Round(p.z));
    }
    void Place(string name)
    {
        var key = new Factory.AssetKey("Blueprints", name);

        Log("picker " + Picking.BlueprintBeingPlaced() + " override=" + Picking.Instance.OverridePicker + " paused=" + ClockConfig.Paused);
        Picking.Instance.CancelPickOrder();
        var net = User.LocalUser.GetComponent<UNetBlueprint>();
        for (int radius = 8; radius <= 26; radius += 2) for (int j = 0; j < 20; j++)
        {
            var p = Spot(Mathf.RoundToInt(radius * Mathf.Cos(j * .31416f)), Mathf.RoundToInt(radius * Mathf.Sin(j * .31416f)));
            if (plans.Any(x => Vector3.Distance(x.transform.position, p) < 12)) continue;
            var probe = ObjectPoolSingleton.Request_Unsafe(key, p, Quaternion.identity, true);
            var state = probe.GetComponent<ValidatorComponent>().Validate(null);
            ObjectPoolSingleton.Release(probe);
            if (j == 0) Log("probe " + p + " " + state);
            if (state != ValidationResult.Buildable) continue;
            net.CallCmdSpawnPlacedBlueprint("Blueprints", name, p, Quaternion.identity, false, null, false);
            var b = FindObjectsOfType<Blueprint>().FirstOrDefault(x => x.AssetKey == key && Vector3.Distance(x.transform.position, p) < .1f);
            if (b == null) continue;
            plans.Add(b.gameObject);
            Log("placed " + b.AssetKey + " " + b.State + " " + b.transform.position);
            return;
        }
        throw new Exception("No site " + name);
    }
    void LogCosts()
    {


        foreach (var plan in plans)
        {
            var cap = plan.GetComponent<Blueprint>().recepteur.BaseCapacity;
            var key = plan.GetComponent<Blueprint>().AssetKey;
            var actual = new[] { cap.Value(new StoneBlock()), cap.Value(new WoodBlock()), cap.Value(new PlankBlock()),
                cap.Value(new Cog()), cap.Value(new Iron()), cap.Value(new Rope()) };
            var expected = key.Name == "CSP_Ballista" ? new[] { 0, 2, 16, 4, 8, 2 } : new[] { 2, 0, 24, 6, 0, 0 };
            Log("cost " + key + " stone/log/plank/cog/iron/rope " + string.Join("/", actual.Select(v => v.ToString()).ToArray()));
            if (!actual.SequenceEqual(expected)) throw new Exception("Unexpected recipe for " + key);
        }
    }
    void Issue(Labor[] workers)
    {
        var materials = new Ressource[] { new WoodBlock(), new Iron(), new Rope(), new Cog(), new StoneBlock(), new PlankBlock() };
        foreach (var r in materials)
        {
            int demand = 0;
            foreach (var b in plans) if (b && b.activeInHierarchy)
            {
                var rec = b.GetComponent<Blueprint>().recepteur;
                demand += Math.Max(0, rec.BaseCapacity.Value(r) - rec.ContentDescription.Value(r));
            }
            foreach (var w in workers) demand -= w.GetComponent<Brix.Game.Semantique.Recepteur>().ContentDescription.Value(r);
            foreach (var w in workers)
            {
                if (demand <= 0) break;
                var hand = w.GetComponent<Brix.Game.Semantique.Recepteur>();
                if (hand.ContentString() != "Empty" || w.Goal != null) continue;
                var k = Description.RepresentativeOf(r);
                var item = ObjectPoolSingleton.Request_Unsafe(k, w.transform.position, Quaternion.identity, true);
                NetworkServer.Spawn(item, k.AssetId);
                hand.AddObject(item);
                demand -= hand.ContentDescription.Value(r);
                Log("issued " + hand.ContentString() + " " + hand.ContentDescription.Value(r));
            }
        }
    }
    void Update() { try { Run(); } catch (Exception e) { Log(e); Application.Quit(); } }
    void Run()
    {
        float t = Time.realtimeSinceStartup;
        if (leaving) { if (t > quit) Application.Quit(); return; }
        if (t > 230 || (quit > 0 && t > quit) || System.IO.File.Exists("stop.flag")) { leaving = true; quit = t + 7; typeof(Architecte).GetMethod("LeaveGame", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).Invoke(FindObjectOfType<Architecte>(), null); return; }
        if (quit > 0) return;
        if (t < tick) return;
        tick = t + 2;
        var workers = FindObjectsOfType<Labor>();
        if (workers.Length == 0) return;
        if (ready == 0) { ready = t + 15; center = workers[0].transform.position; Log("center " + center); }
        if (t < ready) return;
        if (System.IO.File.Exists("reload.flag"))
        {
            if (step == 0) { Log("reload count " + Report()); step++; ready = t + 30; return; }
            if (step == 1)
            {
                if (Report() != 2) throw new Exception("Expected two weapons after reload");
                Log("Both weapons restored");
                if (System.IO.File.Exists("bolt.flag"))
                {
                    gameObject.AddComponent<BoltProbe>();
                    enabled = false;
                    return;
                }
                if (System.IO.File.Exists("auto-fire.flag"))
                {
                    gameObject.AddComponent<AutoFireProbe>();
                    enabled = false;
                    return;
                }
                if (System.IO.File.Exists("fire.flag"))
                {
                    gameObject.AddComponent<FireProbe>();
                    enabled = false;
                    return;
                }
                if (System.IO.File.Exists("rack.flag"))
                {
                    gameObject.AddComponent<RackProbe>();
                    enabled = false;
                    return;
                }
                step++;
                if (ui != null) ui.OwnerScript.Call(ui.Get("BallistaQA"));
                return;
            }
            Log("picked after reload " + Picking.BlueprintBeingPlaced() + " override=" + Picking.Instance.OverridePicker);
            quit = t + 3; return;
        }
        if (step == 0)
        {
            step++;
            bool clicked = false;
            if (ui != null)
            {
                var action = ui.Get("BallistaQA");
                if (action.Type == MoonSharp.Interpreter.DataType.Function)
                {
                    ui.OwnerScript.Call(action);
                    Log("action invoked");
                    clicked = true;
                }
            }
            if (!clicked) throw new Exception("Menu action missing");
            return;
        }
        if (step == 1) { step++; Place("CSP_Ballista"); InputModeController.PlaceBlueprint(new Factory.AssetKey("Blueprints", "Catapult")); return; }
        if (step == 2) { step++; Place("Catapult"); return; }
        if (step == 3) { step++; User.LocalUser.GetComponent<UNetBlueprint>().CallCmdSendBlueprintsToNewProject(plans.ToArray()); LogCosts(); return; }
        if (step == 4)
        {
            step++;
            var project = FindObjectsOfType<BuildGoalProvider>().First(x => x.TrackedBlueprints.Count > 0);
            Log("project " + project + " " + project.TrackedBlueprints.Count);
            User.LocalUser.GetComponent<UNetGroupe>().CallCmdCommit(project.gameObject);
            foreach (var w in workers) User.LocalUser.GetComponent<UNetProjectCmd>().CallCmdChangeProject(w.gameObject, project.gameObject);
            Time.timeScale = 2;
            Log("goals " + project.GoalCount() + " actual " + workers[0].Project.GoalCounts() + " ready=" + workers[0].Project.ReadyToAssignGoals());
        }
        // Supply only the workers. The normal BuildGoal handles delivery and completion.
        if (step == 5 && t > 69) Issue(workers);
        Log("worker goals " + string.Join(";", workers.Select(w => w.Goal + " " + w.GetComponent<Brix.Game.Semantique.Recepteur>().ContentString()).ToArray()));
        Log(t + " " + Time.timeScale + " " + workers[0].Project + " " + workers[0].transform.position);
        foreach (var b in plans) if (b && b.activeInHierarchy) Log("progress " + b.GetComponent<Blueprint>().State + " " + b.name + " " + Totals(b));
        if (Report() == 2)
        {
            Time.timeScale = 1; quit = t + 12;
            typeof(Brix.NewUI.CornerMenus.MenuCalls).GetMethod("QuickSave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Invoke(null, new object[] { null, null });
            Log("saved");
        }
    }
    string Totals(GameObject go)
    {
        var d = go.GetComponent<Blueprint>().recepteur.ContentDescription;
        return d.Value(new StoneBlock()) + " stone " + d.Value(new PlankBlock()) + " plank " + d.Value(new Cog()) + " cog " + d.Value(new Rope()) + " rope " + d.Value(new WoodBlock()) + " log " + d.Value(new Iron()) + " iron";
    }
    int Report()
    {
        var names = new HashSet<string>();
        foreach (var x in FindObjectsOfType<FactoryImprint>()) if (x.AssetKey.Factory == "ObjetsDynamiques" && (x.AssetKey.Name == "Catapulte" || x.AssetKey.Name == "CSP_Ballista"))
        {
            Log("built " + x.AssetKey + " " + x.transform.position + " " + x.GetComponent<NetworkIdentity>().netId);
            if (!names.Add(x.AssetKey.Name)) throw new Exception("Duplicate weapon " + x.AssetKey);
        }
        return names.Count;
    }
}
