using System;
using UnityEngine;
using UnityEngine.Networking;

// Host scene stand-ins. Publish and OnSerialize below use real Unity math
// and the installed UNet writer, with a deterministic clock for both builds.
enum BoltKind { Empty, Wood, Iron }
enum BoltHit { Pierce, Unit, Surface }
static class Time {
    public static float unscaledTime;
    public static float time { get { return unscaledTime; } }
}
class Transform {
    public Transform parent;
    public Quaternion rotation = Quaternion.identity, localRotation = Quaternion.identity;
}
class GameObject {
    public Transform transform = new Transform();
    public NetworkInstanceId netId = new NetworkInstanceId(40000);
    public GameObject GetComponent<T>() { return this; }
    public static implicit operator bool(GameObject obj) { return obj != null; }
}
class BallistaBolt {
    public BoltKind Kind;
    public bool active = true;
    public static implicit operator bool(BallistaBolt bolt) { return bolt != null && bolt.active; }
}
class BallistaFire {
    public GameObject cord = new GameObject();
    public static Vector3 StartTip(Transform bow, Vector3 exit) { return exit - Vector3.right; }
}
class Rack { public ushort State = 0x65; }
class Aim {
    public byte Flags = 13;
    public NetworkInstanceId TargetId = new NetworkInstanceId(875);
    public Vector3 Point;
}
abstract class Behaviour {
    protected uint syncVarDirtyBits;
    protected void SetDirtyBit(uint bits) { syncVarDirtyBits |= bits; }
    public abstract bool OnSerialize(NetworkWriter w, bool initial);
    public abstract float GetNetworkSendInterval();
}
class Host : Behaviour {
    readonly Transform frame = new Transform(), bow = new Transform();
    readonly BallistaFire fire = new BallistaFire();
    readonly Rack rack = new Rack();
    readonly Aim aim = new Aim();
    readonly System.Text.StringBuilder snapshots = new System.Text.StringBuilder();
    void Bind() {}
    // HOST CODE

    Host() {
        Time.unscaledTime = 0;
        bow.parent = frame;
        fire.cord.transform.parent = bow;
        Snapshot();
        Publish(frame,bow,0);
        Snapshot();
        Flush(true);
    }
    void Snapshot() {
        var writer = new NetworkWriter();
        uint pending = syncVarDirtyBits;
        if (!OnSerialize(writer,true) || syncVarDirtyBits != pending) throw new Exception("Invalid initial state");
        snapshots.Append(Convert.ToBase64String(writer.ToArray())).Append(':');
    }
    int Flush(bool expected) {
        var writer = new NetworkWriter();
        bool sent = OnSerialize(writer,false);
        if (sent != expected) throw new Exception("Unexpected host update at " + Time.unscaledTime);
        syncVarDirtyBits = 0;
        // A clean behaviour emits a zero for stream alignment when another
        // component sends. This probe counts only traffic this host initiates.
        return sent ? writer.ToArray().Length : 0;
    }
    static Quaternion Turn(int i) {
        double radians = .01 * i;
        return new Quaternion(0,(float)Math.Sin(radians),0,(float)Math.Cos(radians));
    }
    void Run(string scenario) {
        int bytes = 0, updates = 0;
        var worker = new GameObject();
        var first = new BallistaBolt { Kind = BoltKind.Iron };
        var second = new BallistaBolt { Kind = BoltKind.Wood };
        for (int i = 1; i <= 60; ++i) {
            Time.unscaledTime += .06f;
            bool mixed = scenario == "mixed";
            bool changed = scenario != "idle";
            if (scenario == "yaw" || (mixed && i <= 15)) frame.rotation = Turn(i);
            if (scenario == "point") {
                aim.Flags = 14;
                aim.TargetId = default(NetworkInstanceId);
                aim.Point = new Vector3(i,2,-14);
            }
            if (scenario == "cargo" || (mixed && i%10 == 0)) {
                bool carrying = scenario == "cargo" ? i%2 == 1 : i%20 == 10;
                Carry(carrying ? worker : null,carrying ? BoltKind.Iron : BoltKind.Empty,carrying ? 1 : 0);
            }
            if (mixed) {
                if (i <= 30) bow.localRotation = Turn(i);
                if (i%15 == 0) aim.TargetId = new NetworkInstanceId((uint)(875 + i));
                if (i == 20) rack.State = 0x165;
                if (i == 40) aim.Flags = 15;
            }
            if (scenario == "overlap") {
                // A piercing bolt survives until after the second shot.
                changed = i == 1 || i == 51 || i == 55;
                if (i == 1 || i == 51) Fired(i == 1 ? first : second,bow,Vector3.right,new Vector3(30,2,0));
                if (i == 55) first.active = false;
            }
            Publish(frame,bow,scenario == "draw" || mixed ? i / 60f : 0);
            // A new observer may need a full snapshot before the pending delta
            // is sent to existing observers. Measure only the latter.
            Snapshot();
            bytes += Flush(changed);
            if (changed) ++updates;
        }
        Console.WriteLine("{0},{1},{2},{3}",scenario,updates,bytes,snapshots);
    }
    static int Main() {
        try {
            foreach (string scenario in new[]{"idle","draw","yaw","point","cargo","mixed","overlap"})
                new Host().Run(scenario);
            return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
