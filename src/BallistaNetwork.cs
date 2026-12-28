using UnityEngine;
using UnityEngine.Networking;
using Brix.Game;
using Brix.Game.AI.Damage;
using Brix.Game.Components.CatapultSpace;

internal enum BallistaOrder : byte { Auto, Stop, Point, Track, Priority, Begin, Leave, WoodStore, IronStore, Staff }

// The prefab is built on every peer before spawning. UNet sends this behaviour
// only to observers of the weapon, including its initial state on late joins.
public sealed class BallistaNetwork : NetworkBehaviour
{
    const short OrderMessage = 24871;
    sealed class OrderPacket : MessageBase
    {
        public NetworkInstanceId user, weapon, unit;
        public BallistaOrder order;
        public Vector3 point, normal;
        public override void Serialize(NetworkWriter w)
        {
            w.Write(user); w.Write(weapon); w.Write((byte)order);
            if (order == BallistaOrder.Track) w.Write(unit);
            if (order == BallistaOrder.Point) { w.Write(point); w.Write(normal); }
        }
        public override void Deserialize(NetworkReader r)
        {
            user = r.ReadNetworkId(); weapon = r.ReadNetworkId(); order = (BallistaOrder)r.ReadByte();
            if (order > BallistaOrder.Staff) throw new System.FormatException();
            if (order == BallistaOrder.Track) unit = r.ReadNetworkId();
            if (order == BallistaOrder.Point) { point = r.ReadVector3(); normal = r.ReadVector3(); }
            if (r.Position != r.Length) throw new System.FormatException();
        }
    }

    internal static void StoreOrder(BoltSupply depot,BoltKind kind){
        var user=User.LocalUser;
        if(!user || !depot || !Affiliation.BelongsToMe(depot.gameObject))return;
        if(NetworkServer.active)depot.Filter(kind);
        else if(ClientScene.readyConnection!=null)ClientScene.readyConnection.Send(OrderMessage,
            new OrderPacket{user=user.netId,weapon=depot.netId,order=kind==BoltKind.Wood?BallistaOrder.WoodStore:BallistaOrder.IronStore});
    }
    public override void OnStartServer(){EnsureHandler();}
    internal static void EnsureHandler()
    {
        NetworkMessageDelegate handler;
        if (!NetworkServer.handlers.TryGetValue(OrderMessage, out handler))
            NetworkServer.RegisterHandler(OrderMessage, ReceiveOrder);
        else if (handler != ReceiveOrder) Debug.LogError("[Plus] Ballista message ID already in use");
    }

    internal void Order(BallistaOrder order, BricktronDamageReceiver unit = null,
                        Vector3 point = default(Vector3), Vector3 normal = default(Vector3))
    {
        var user = User.LocalUser;
        if (!user || !Affiliation.BelongsToMe(gameObject)) return;
        var packet = new OrderPacket { user = user.netId, weapon = netId, order = order,
            unit = unit ? unit.netId : default(NetworkInstanceId), point = point, normal = normal };
        if (NetworkServer.active) Apply(packet, unit);
        else if (ClientScene.readyConnection != null) ClientScene.readyConnection.Send(OrderMessage, packet);
    }

    static void ReceiveOrder(NetworkMessage msg)
    {
        if (!NetworkServer.active || msg.conn == null || !msg.conn.isReady) return;
        var packet = new OrderPacket();
        try { packet.Deserialize(msg.reader); }
        catch (System.Exception) { return; }
        var player = NetworkServer.FindLocalObject(packet.user);
        var user = player ? player.GetComponent<User>() : null;
        if (!user || user.connectionToClient != msg.conn || !user.LevelReady) return;
        var obj = NetworkServer.FindLocalObject(packet.weapon);
        // A queued order can arrive while the old scene is losing its faction.
        var affiliation = obj ? obj.GetComponent<Brix.Game.Components.AffiliationComponent>() : null;
        var faction = affiliation ? affiliation.faction : null;
        if (!faction || !faction.OwnerSyncList.Contains(player)) return;
        if(packet.order==BallistaOrder.WoodStore || packet.order==BallistaOrder.IronStore){
            var depot=obj.GetComponent<BoltSupply>();
            if(depot && depot.isActiveAndEnabled)
                depot.Filter(packet.order==BallistaOrder.WoodStore?BoltKind.Wood:BoltKind.Iron);
            return;
        }
        var weapon = obj.GetComponent<BallistaNetwork>();
        if (!weapon || !weapon.isActiveAndEnabled) return;
        var unit = packet.order == BallistaOrder.Track ? NetworkServer.FindLocalObject(packet.unit) : null;
        weapon.Apply(packet, unit ? unit.GetComponent<BricktronDamageReceiver>() : null);
    }

    void Apply(OrderPacket packet, BricktronDamageReceiver unit)
    {
        if (!NetworkServer.active) return;
        var gun = GetComponent<CatapultOperations>();
        switch (packet.order) {
            case BallistaOrder.Auto: GetComponent<BallistaAim>().Automatic(); break;
            case BallistaOrder.Begin: GetComponent<BallistaAim>().Begin(); break;
            case BallistaOrder.Staff: BallistaCrew.Staff(gun); break;
            case BallistaOrder.Leave: BallistaCrew.Leave(gun); break;
            case BallistaOrder.Stop: BallistaAim.RequestHoldFire(gun); break;
            case BallistaOrder.Priority: GetComponent<BallistaRack>().CyclePreference(); break;
            case BallistaOrder.Track:
                if (unit) GetComponent<BallistaAim>().SetManual(unit, Vector3.zero, Vector3.up);
                break;
            case BallistaOrder.Point:
                if (!(packet.point.sqrMagnitude < 1e10f) || !(packet.normal.sqrMagnitude <= 4f)) return;
                GetComponent<BallistaAim>().SetManual(null, packet.point,
                    packet.normal.sqrMagnitude > .001f ? packet.normal.normalized : Vector3.up);
                break;
        }
    }

    BallistaRack rack;
    BallistaAim aim;
    BallistaFire fire;
    void Bind()
    {
        if (rack) return;
        rack = GetComponent<BallistaRack>();
        aim = GetComponent<BallistaAim>();
        fire = GetComponent<BallistaFire>();
    }

    ushort inventory;
    byte flags, draw, cargo;
    NetworkInstanceId target, carrier;
    Vector3 point;
    Quaternion yaw, elevation;
    bool received, sampled;
    float nextUpdate;
    // Keep frequent changes in the single-byte range of UNet's packed mask.
    // The full initial record has no mask and keeps the original field order.
    const uint DrawChanged = 1, RackChanged = 2, FlagsChanged = 4, TargetChanged = 8,
               PointChanged = 16, YawChanged = 32, ElevationChanged = 64, CargoChanged = 128,
               FirstShot = 256, SecondShot = 512, ImpactsChanged = 1024;
    const uint AimChanged = FlagsChanged | TargetChanged | PointChanged;
    const uint PoseChanged = YawChanged | ElevationChanged | DrawChanged;
    const uint ShotsChanged = FirstShot | SecondShot;
    const uint Initial = AimChanged | PoseChanged | RackChanged | CargoChanged | ShotsChanged;
    struct ImpactEvent {
        public uint number;
        public float time;
        public BoltKind kind;
        public BoltHit type;
        public NetworkInstanceId unit;
        public Vector3 point;
        public Quaternion rotation;
    }
    // A piercing bolt can hit several units and the ground in one network tick.
    readonly ImpactEvent[] impacts=new ImpactEvent[16];
    uint impactSerial;
    internal void Strike(BoltKind kind,BoltHit type,Vector3 point,Quaternion pose,BricktronDamageReceiver unit){
        Bind();
        if(unit){
            point=unit.transform.InverseTransformPoint(point);
            pose=Quaternion.Inverse(unit.transform.rotation)*pose;
        }
        var hit=new ImpactEvent{number=++impactSerial,time=Time.time,kind=kind,type=type,
            unit=unit ? unit.netId : default(NetworkInstanceId),point=point,rotation=pose};
        impacts[hit.number%16]=hit;
        SetDirtyBit(ImpactsChanged);
        PlayImpact(hit,unit ? unit.gameObject : null);
    }
    void PlayImpact(ImpactEvent hit,GameObject unit){
        var pos=hit.point;
        var pose=hit.rotation;
        if(hit.type==BoltHit.Unit){
            if(!unit || !unit.activeInHierarchy)return;
            pos=unit.transform.TransformPoint(pos);
            pose=unit.transform.rotation*pose;
        }
        BoltEffects.Impact(pos,hit.kind,hit.type,pose,unit,rack);
    }
    void WriteImpacts(NetworkWriter w){
        for(int i=impacts.Length-1;i>=0;i--){
            var hit=impacts[(impactSerial-(uint)i)%16];
            if(hit.number==0 || Time.time-hit.time>.5f)continue;
            w.Write((byte)hit.kind);
            w.WritePackedUInt32(hit.number);
            w.Write((byte)hit.type);
            if(hit.type==BoltHit.Unit)w.Write(hit.unit);
            w.Write(hit.point);
            w.Write(hit.rotation);
        }
        w.Write((byte)0);
    }
    void ReadImpacts(NetworkReader r){
        for(byte k=r.ReadByte();k!=0;k=r.ReadByte()){
            var hit=new ImpactEvent{kind=(BoltKind)k,number=r.ReadPackedUInt32(),type=(BoltHit)r.ReadByte()};
            if(hit.type==BoltHit.Unit)hit.unit=r.ReadNetworkId();
            hit.point=r.ReadVector3();
            hit.rotation=r.ReadQuaternion();
            if(hit.number<=impactSerial)continue;
            impactSerial=hit.number;
            PlayImpact(hit,hit.type==BoltHit.Unit ? ClientScene.FindLocalObject(hit.unit) : null);
        }
    }

    internal void Carry(GameObject worker, BoltKind kind, int count)
    {
        var id = worker ? worker.GetComponent<NetworkIdentity>().netId : default(NetworkInstanceId);
        byte amount = (byte)((int)kind | count << 2);
        if (carrier == id && cargo == amount) return;
        carrier = id;
        cargo = amount;
        SetDirtyBit(CargoChanged);
    }

    internal void Publish(Transform frame, Transform bow, float tension)
    {
        Bind();
        for (int i=0; i<shots.Length; ++i) {
            if (shots[i] != null && !shots[i].projectile) {
                shots[i] = null;
                SetDirtyBit(FirstShot << i);
            }
        }
        if (Time.unscaledTime < nextUpdate) return;
        nextUpdate = Time.unscaledTime + .05f;
        ushort stock = rack.State;
        byte mode = aim.Flags;
        var id = aim.TargetId;
        var position = aim.Point;
        var heading = frame.rotation;
        var pitch = bow.localRotation;
        byte value = (byte)Mathf.RoundToInt(Mathf.Clamp01(tension) * 255f);
        // Compare with the last published value of each field. In particular,
        // sub-threshold rotations must accumulate even while the string moves.
        // A re-enabled weapon may reuse an identity. Clear its previous
        // carrier and projectile slots on existing observers as well.
        uint changed = sampled ? 0u : CargoChanged | ShotsChanged;
        if (!sampled || inventory != stock) { inventory = stock; changed |= RackChanged; }
        if (!sampled || flags != mode) { flags = mode; changed |= FlagsChanged; }
        if (!sampled || target != id) { target = id; changed |= TargetChanged; }
        if (!sampled || point != position) { point = position; changed |= PointChanged; }
        if (!sampled || yaw != heading) { yaw = heading; changed |= YawChanged; }
        if (!sampled || elevation != pitch) { elevation = pitch; changed |= ElevationChanged; }
        if (!sampled || draw != value) { draw = value; changed |= DrawChanged; }
        sampled = true;
        if (changed != 0) SetDirtyBit(changed);
    }

    // A bolt lives for at most five seconds and consecutive shots are three
    // seconds apart. Two independent slots also cover a piercing bolt in flight.
    sealed class Shot
    {
        public BallistaBolt projectile;
        public GameObject visual;
        public byte serial;
        public BoltKind kind;
        public float time;
        public Vector3 start, exit, velocity;
        public Quaternion rotation;
    }
    readonly Shot[] shots = new Shot[2];
    byte serial;

    internal void Fired(BallistaBolt bolt, Transform bow, Vector3 exit, Vector3 velocity)
    {
        serial++;
        shots[serial & 1] = new Shot { serial = serial, projectile = bolt, kind = bolt.Kind,
            time = Time.time, start = BallistaFire.StartTip(bow, exit), exit = exit,
            velocity = velocity, rotation = bow.rotation };
        nextUpdate = 0;
        // AimAndFire is followed by Publish in the same LateUpdate.
        SetDirtyBit(FirstShot << (serial & 1));
    }

    public override float GetNetworkSendInterval() { return .05f; }
    public override bool OnSerialize(NetworkWriter w, bool initial)
    {
        uint bits = initial ? Initial : syncVarDirtyBits;
        if (!initial) w.WritePackedUInt32(bits);
        if (bits == 0) return false;
        // Spawning for one observer must never consume changes for the others.
        // Before the first LateUpdate only, read the live pose and controls.
        bool live = initial && !sampled;
        if (live) Bind();
        if ((bits & RackChanged) != 0) w.Write(live ? rack.State : inventory);
        if ((bits & FlagsChanged) != 0) w.Write(live ? aim.Flags : flags);
        if ((bits & TargetChanged) != 0) w.Write(live ? aim.TargetId : target);
        if ((bits & PointChanged) != 0) w.Write(live ? aim.Point : point);
        var bow = live ? fire.cord.transform.parent : null;
        if ((bits & YawChanged) != 0) w.Write(live ? bow.parent.rotation : yaw);
        if ((bits & ElevationChanged) != 0) w.Write(live ? bow.localRotation : elevation);
        if ((bits & DrawChanged) != 0) w.Write(draw);
        if ((bits & CargoChanged) != 0) { w.Write(carrier); w.Write(cargo); }
        if ((bits & ImpactsChanged)!=0)WriteImpacts(w);
        if ((bits & ShotsChanged) != 0) for (int i=0; i<shots.Length; ++i) {
            if ((bits & (FirstShot << i)) == 0) continue;
            var shot = shots[i];
            if (shot == null || !shot.projectile) { w.Write((byte)0); continue; }
            w.Write((byte)shot.kind); w.Write(shot.serial); w.Write(Time.time - shot.time);
            w.Write(shot.start); w.Write(shot.exit); w.Write(shot.velocity); w.Write(shot.rotation);
        }
        return true;
    }

    public override void OnDeserialize(NetworkReader r, bool initial)
    {
        uint bits = initial ? Initial : r.ReadPackedUInt32();
        if (bits == 0) return;
        Bind();
        if ((bits & RackChanged) != 0) rack.State = r.ReadUInt16();
        if ((bits & AimChanged) != 0) {
            // The target may not have spawned locally yet. Preserve its wire ID
            // across a mode-only change instead of resolving it from the scene.
            if ((bits & FlagsChanged) != 0) flags = r.ReadByte();
            if ((bits & TargetChanged) != 0) target = r.ReadNetworkId();
            if ((bits & PointChanged) != 0) point = r.ReadVector3();
            aim.Receive(flags, target, point);
        }
        if ((bits & YawChanged) != 0) yaw = r.ReadQuaternion();
        if ((bits & ElevationChanged) != 0) elevation = r.ReadQuaternion();
        if ((bits & DrawChanged) != 0) draw = r.ReadByte();
        if ((bits & PoseChanged) == PoseChanged) received = true;
        if ((bits & CargoChanged) != 0) { carrier = r.ReadNetworkId(); cargo = r.ReadByte(); }
        if ((bits & ImpactsChanged)!=0)ReadImpacts(r);
        if ((bits & ShotsChanged) != 0) for (int i=0; i<shots.Length; ++i) {
            if ((bits & (FirstShot << i)) == 0) continue;
            var kind = (BoltKind)r.ReadByte();
            if (kind == BoltKind.Empty) {
                RemoveShot(i); continue;
            }
            byte number = r.ReadByte();
            if (shots[i] != null && shots[i].serial != number) RemoveShot(i);
            var shot = shots[i] ?? (shots[i] = new Shot());
            shot.serial = number; shot.kind = kind; shot.time = Time.time - r.ReadSingle();
            shot.start = r.ReadVector3(); shot.exit = r.ReadVector3();
            shot.velocity = r.ReadVector3(); shot.rotation = r.ReadQuaternion();
            if (!shot.visual) {
                if(!initial) BoltEffects.Sound(shot.exit,false,kind);
                shot.visual = new GameObject("Remote ballista bolt");
                shot.visual.layer = fire.cord.gameObject.layer;
                shot.visual.AddComponent<MeshFilter>().sharedMesh = rack.variants[12+(int)kind-1];
                shot.visual.AddComponent<MeshRenderer>().sharedMaterial = fire.cord.GetComponent<MeshRenderer>().sharedMaterial;
            }
        }
    }

    internal void Render(Transform frame, Transform bow)
    {
        if (!received || NetworkServer.active) return;
        frame.rotation = yaw; bow.localRotation = elevation;
        float tension = draw / 255f;
        foreach (var shot in shots) {
            if (shot == null || !shot.visual) continue;
            float age = Time.time - shot.time;
            float t = Mathf.Max(0, age - BallistaBolt.Snap);
            var rotation = Quaternion.FromToRotation(shot.velocity, shot.velocity + Physics.gravity*t) * shot.rotation;
            Vector3 tip = shot.exit + shot.velocity*t + .5f*Physics.gravity*t*t;
            if (age < BallistaBolt.Snap) {
                float fraction = Mathf.Pow(age / BallistaBolt.Snap, 2);
                tension = 1 - fraction;
                tip = Vector3.Lerp(shot.start, shot.exit, fraction);
            }
            shot.visual.transform.rotation = rotation;
            shot.visual.transform.position = tip - rotation * BallistaFire.Tip;
        }
        fire.SetString(tension);
    }

    void RemoveShot(int index)
    {
        if (shots[index] != null && shots[index].visual) Destroy(shots[index].visual);
        shots[index] = null;
    }
    void OnDisable()
    {
        RemoveShot(0); RemoveShot(1);
        impactSerial=0;
        System.Array.Clear(impacts,0,impacts.Length);
        received = sampled = false; draw = cargo = 0; nextUpdate = 0;
        carrier = default(NetworkInstanceId);
    }
}
