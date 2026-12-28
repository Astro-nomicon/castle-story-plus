using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;
using Brix.Game.AI;
using Brix.Game.Components.CatapultSpace;

// Isolated reload test. Supply the ammunition and pin a real worker at the controls.
public class RackProbe : MonoBehaviour
{
    BallistaRack rack;
    CatapultOperations gun;
    Vector3 spot;
    Labor worker;
    int phase;
    float next;
    float deadline;

    void Start() { deadline = Time.realtimeSinceStartup + 90; }

    void Check(bool state, string description)
    {
        if (!state) throw new Exception(description);
        Debug.Log("[Rack] OK " + description);
    }

    void Update()
    {
        try {
            if (Time.realtimeSinceStartup > deadline) throw new Exception("Timeout");
            if (worker) worker.transform.position = spot;
            if (Time.time < next) return;
            next = Time.time + 4;
            switch (phase++) {
                case 0:
                    rack = FindObjectOfType<BallistaRack>();
                    gun = rack.GetComponent<CatapultOperations>();
                    spot = rack.GetComponent<Catapult>().GetPositionPilotage().ToVector3();
                    Check(NetworkServer.active && FindObjectsOfType<CatapultOperations>().Any(o => !BallistaRack.Present(o)), "original separate");
                    Check(!rack.slots.Any(f => f.sharedMesh), "empty on load");
                    Check(rack.TryStore(BoltKind.Wood) && rack.TryStore(BoltKind.Iron) &&
                        rack.TryStore(BoltKind.Wood) && rack.TryStore(BoltKind.Iron) && rack.TryStore(BoltKind.Wood) &&
                        rack.TryStore(BoltKind.Iron) && !rack.TryStore(BoltKind.Iron), "capacity");
                    break;
                case 1:
                    Check(!gun.Operator && rack.Count == 6 && rack.Loaded == BoltKind.Empty, "waiting for operator");
                    worker = FindObjectsOfType<Labor>().First(w => w.affiliation.faction==gun.affiliation.faction && w.Operable==null && w.Profession!=null &&
                        (int)w.Profession.OccupationType==0 && w.recepteur.IsEmpty());
                    worker.transform.position = spot;
                    Check(BallistaCrew.Assign(gun.gameObject,worker.gameObject) && gun.Operator == worker &&
                        worker.Operable as CatapultOperations==gun, "keeps assignment after sending work order");
                    break;
                case 2:
                    Check(rack.Loaded == BoltKind.Wood && rack.Count == 5 && rack.slots[6].sharedMesh.name == "ChamberWood", "wood");
                    gun.Fire(worker);
                    Check(!gun.Operator && rack.TryRelease() == BoltKind.Empty, "cannot release unattended");
                    gun.Hire(worker);
                    Check(rack.TryRelease() == BoltKind.Wood && rack.TryRelease() == BoltKind.Empty, "release once");
                    break;
                case 3:
                    Check(rack.Count == 4 && rack.Loaded == BoltKind.Iron && rack.slots[6].sharedMesh.name == "ChamberIron", "iron");
                    Check(rack.TryRelease() == BoltKind.Iron, "iron release");
                    gun.Fire(worker);
                    worker = null;
                    break;
                case 4:
                    Check(rack.Count == 4 && rack.Loaded == BoltKind.Empty, "stop on dismissal");
                    Debug.Log("[Rack] PASS");
                    enabled = false;
                    Application.Quit();
                    break;
            }
        } catch (Exception e) {
            Debug.LogError("[Rack] FAIL " + e);
            enabled = false;
            Application.Quit();
        }
    }
}
