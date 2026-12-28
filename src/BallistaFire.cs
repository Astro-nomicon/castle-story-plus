using UnityEngine;
using UnityEngine.Networking;
using Brix.External.Factories;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Rules;
using Brix.Game;
using System.Collections.Generic;

public sealed class BallistaFire : MonoBehaviour
{
    [HideInInspector] public MeshFilter cord;
    BallistaRack rack;
    CatapultOperations gun;
    BallistaAim aim;
    BallistaNetwork sync;
    Transform frame, bow;
    Mesh stringMesh;
    Vector3[] drawn, vertices;
    float previous = -1, released = -1;
    const float Speed = 78f;
    // The exported rail is inclined 8 degrees before the longitudinal 0.9 scale.
    internal static readonly Vector3 Stroke = new Vector3(1.114f, .174f, 0);
    internal static readonly Vector3 Tip = new Vector3(2.0553f, .816f, 0);
    static readonly float Incline = Mathf.Atan2(Stroke.y, Stroke.x) * Mathf.Rad2Deg;

    void Start()
    {
        rack = GetComponent<BallistaRack>();
        gun = GetComponent<CatapultOperations>();
        aim = GetComponent<BallistaAim>();
        sync = GetComponent<BallistaNetwork>();
        bow = cord.transform.parent;
        frame = bow.parent;
        var body=GetComponent<CatapultBody>();
        turnSpeed=body && body.rotationVitesseMax>0 ? body.rotationVitesseMax : 20f;
        stringMesh = cord.mesh;
        drawn = stringMesh.vertices;
        vertices = new Vector3[drawn.Length];
    }

    void OnDestroy() { if (stringMesh) Destroy(stringMesh); }
    void OnDisable() { released = previous = -1; hovering = pathVisible = false; if(path) path.enabled=false; }

    internal void SetString(float draw)
    {
        if (Mathf.Approximately(previous, draw)) return;
        previous = draw;
        for (int i = 0; i < vertices.Length; ++i)
        {
            // The two limb tips stay pinned while the center follows the nock.
            float weight = Mathf.Clamp01((2.96f - Mathf.Abs(drawn[i].z)) / 2.90f);
            vertices[i] = drawn[i] + Stroke * ((1f - draw) * weight);
        }
        stringMesh.vertices = vertices;
        stringMesh.RecalculateBounds();
    }

    LineRenderer path;
    Vector3[] pathPoints;
    static Material pathMaterial;
    bool hovering,overEnemy,pathVisible;
    Vector3 cursor;
    float turnSpeed;

    public static void Preview(Catapult gun,Vector3 position,Vector3 normal,Brix.Input.VoxelRaycastHit hit)
    {
        var fire=gun.GetComponent<BallistaFire>();
        if(!fire){gun.Viser(position,normal);return;}
        fire.overEnemy=fire.GetComponent<BallistaAim>().HoverEnemy(hit);
        fire.hovering=true;
        fire.cursor=position;
    }
    public static void EndPreview(Catapult gun)
    {
        var fire=gun.GetComponent<BallistaFire>();
        if(!fire){gun.ArreterDeViser();return;}
        fire.hovering=fire.pathVisible=false;
        if(fire.path)fire.path.enabled=false;
    }

    void LateUpdate()
    {

        pathVisible=false;
        if (NetworkServer.active) {
            AimAndFire();
            rack.UpdateOperator();
            sync.Publish(frame,bow,previous);
        } else {
            sync.Render(frame,bow);
            rack.UpdateOperator();
            if(!hovering && aim.FixedPoint && aim.HasTarget && Selected())ShowPath(aim.Point);
        }
        // Preview belongs to the picking player. Never publish its pose or shoot at it.
        if(hovering && !overEnemy)ShowPath(cursor);
        if(path && path.enabled!=pathVisible)path.enabled=pathVisible;
    }

    internal static Vector3 StartTip(Transform bow, Vector3 exit)
    {
        var start=bow.TransformPoint(Tip);
        return (start-bow.position).sqrMagnitude < (exit-bow.position).sqrMagnitude ?
            start : Vector3.Lerp(bow.position,exit,.6f);
    }

    bool Selected()
    {
        return Brix.UI.GameSelector.UIGameSelector.instance &&
            Brix.UI.GameSelector.UIGameSelector.IsSelected(gameObject);
    }

    bool Solve(Vector3 target, out Vector3 exit, out Vector3 velocity, out float time)
    {
        exit=velocity=Vector3.zero; time=0;
        var delta=target-bow.position;
        var flat=Vector3.ProjectOnPlane(delta,Vector3.up);
        float rangeSquared=flat.sqrMagnitude;
        if (rangeSquared<100 || rangeSquared>3600 || delta.sqrMagnitude<.0001f) return false;
        frame.rotation=Quaternion.LookRotation(flat)*Quaternion.Euler(0,-90,0);
        // Keep the launch point in front of the pivot and short of close targets.
        var gravity=Physics.gravity;
        float maxProjection=.82f*delta.sqrMagnitude;
        float pitch=Mathf.Atan2(delta.y,flat.magnitude)*Mathf.Rad2Deg;
        for(int i=0;i<5;i++){
            bow.localRotation=Quaternion.AngleAxis(pitch-Incline,Vector3.forward);
            var muzzle=bow.TransformPoint(Tip+Stroke);
            var origin=bow.position;
            float projection=Vector3.Dot(muzzle-origin,delta);
            exit=projection>maxProjection || projection<=0 ? origin+delta*.65f : muzzle;
            var remaining=target-exit;
            time=Mathf.Max(.01f,Mathf.Max(Vector3.ProjectOnPlane(remaining,Vector3.up).magnitude,
                Mathf.Abs(remaining.y))/Speed);
            velocity=remaining/time-gravity*(.5f*time);
            pitch=Mathf.Atan2(velocity.y,Vector3.ProjectOnPlane(velocity,Vector3.up).magnitude)*Mathf.Rad2Deg;
        }
        return true;
    }

    void ShowPath(Vector3 target)
    {
        Vector3 exit,velocity; float time;
        var yaw=frame.rotation;
        var tilt=bow.localRotation;
        bool valid=Solve(target,out exit,out velocity,out time);
        frame.rotation=yaw;
        bow.localRotation=tilt;
        if(valid)DrawPath(exit,velocity,time);
    }

    void DrawPath(Vector3 exit,Vector3 velocity,float time)
    {
        if(!path){
            var obj=new GameObject("Bolt trajectory");
            obj.transform.SetParent(transform,false);
            path=obj.AddComponent<LineRenderer>();
            if(!pathMaterial) pathMaterial=new Material(Shader.Find("Sprites/Default"));
            path.sharedMaterial=pathMaterial;
            path.useWorldSpace=true;
            path.startWidth=.055f;path.endWidth=.035f;
            path.startColor=path.endColor=new Color(1f,.79f,.12f,.92f);
            pathPoints=new Vector3[33];
            path.positionCount=pathPoints.Length;
        }
        pathVisible=true;
        var gravity=Physics.gravity;
        for(int i=0;i<pathPoints.Length;i++){
            float t=time*i/32f;
            pathPoints[i]=exit+velocity*t+gravity*(.5f*t*t);
        }
        path.SetPositions(pathPoints);
    }

    void AimAndFire()
    {
        float age = Time.time - released;
        SetString(age < BallistaBolt.Snap ? 1f - Mathf.Pow(age / BallistaBolt.Snap, 2) : rack.Draw);
        if(!rack.AtControls(gun.Operator))return;
        Vector3 target,exit,velocity;float time;
        var before=frame.rotation;
        var elevation=bow.localRotation;
        if(!aim.Resolve(out target) || !Solve(target,out exit,out velocity,out time)){
            bow.localRotation=Quaternion.RotateTowards(elevation,Quaternion.identity,turnSpeed*Time.deltaTime);
            return;
        }
        var desired=frame.rotation;
        var tilt=bow.localRotation;
        float step=turnSpeed*Time.deltaTime;
        frame.rotation=Quaternion.RotateTowards(before,desired,step);
        bow.localRotation=Quaternion.RotateTowards(elevation,tilt,step);
        if(!hovering && aim.FixedPoint && Selected())DrawPath(exit,velocity,time);
        if(Quaternion.Angle(before,desired)>step+.1f || Quaternion.Angle(elevation,tilt)>step+.1f)return;
        frame.rotation=desired;
        bow.localRotation=tilt;
        if(hovering || !gun.Operator || age<BallistaBolt.Snap || rack.Loaded==BoltKind.Empty || !aim.Running) return;
        var mesh = rack.slots[6].sharedMesh;
        var kind = rack.TryRelease();
        if (kind == BoltKind.Empty) return;
        released = Time.time;
        SetString(1);
        var bolt = new GameObject("Ballista " + kind);
        bolt.layer = cord.gameObject.layer;
        bolt.AddComponent<MeshFilter>().sharedMesh = mesh;
        bolt.AddComponent<MeshRenderer>().sharedMaterial = cord.GetComponent<MeshRenderer>().sharedMaterial;
        var shot = bolt.AddComponent<BallistaBolt>();
        shot.Launch(kind, gameObject, gun.Operator.gameObject, bow, Tip, exit, velocity);
        sync.Fired(shot, bow, exit, velocity);

        aim.AfterShot();
        BoltEffects.Sound(exit,false,kind);
    }
}

public sealed class BallistaBolt : MonoBehaviour
{
    public const float Snap = .10f;
    public BoltKind Kind { get; private set; }
    GameObject source, shooter;
    Vector3 tip, start, exit, velocity, last;
    Quaternion initial;
    float launchTime, flight;
    int mask;
    float damage;
    HashSet<int> struck;

    public void Launch(BoltKind kind, GameObject weapon, GameObject worker, Transform bow,
                       Vector3 localTip, Vector3 muzzle, Vector3 speed)
    {
        Kind = kind;
        damage = kind == BoltKind.Iron ? 840f : 480f;
        source = weapon;
        shooter = worker;
        tip = localTip;
        exit = muzzle;
        velocity = speed;
        initial = bow.rotation;
        transform.rotation = initial;
        transform.position = bow.position;
        start = BallistaFire.StartTip(bow, exit);
        last = bow.position;
        mask = Factory.Peek(new Factory.AssetKey("Test","Arrow")).GetComponent<Projectile>().LayerCollisionMask;
        launchTime = Time.time;
        Destroy(gameObject, 5f);
    }

    void Update()
    {
        if (!NetworkServer.active) { Destroy(gameObject); return; }
        float age = Time.time - launchTime;
        if (age <= Snap) {
            Advance(Vector3.Lerp(start, exit, Mathf.Pow(age / Snap, 2)), initial);
            return;
        }
        // Sweep every piece of the arc, even on a slow frame.
        if (flight == 0 && !Advance(exit, initial)) return;
        float end=Mathf.Min(age-Snap,5f);
        float from=flight;
        int steps=Mathf.Clamp(Mathf.CeilToInt((end-from)/.025f),1,32);
        for(int i=1;i<=steps;i++){
            flight=from+(end-from)*i/steps;
            var v = velocity + Physics.gravity * flight;
            var point = exit + velocity * flight + .5f * Physics.gravity * flight * flight;
            var rotation = Quaternion.FromToRotation(velocity, v) * initial;
            if (!Advance(point, rotation)) return;
        }
    }

    void Strike(RaycastHit hit,Quaternion rotation,Vector3 segment,BoltHit type,BricktronDamageReceiver unit)
    {
        if(!source)return;
        var pose=Quaternion.FromToRotation(rotation*BallistaFire.Stroke,segment.normalized)*rotation;
        source.GetComponent<BallistaNetwork>().Strike(Kind,type,hit.point,pose,unit);
    }

    // The usual flight segment is empty or has a single hit. Two results
    // can mean a truncated query, so keep the full search and its original
    // tie order for every multi-hit segment. Unity 5.6 hits hold colliders.
    static readonly RaycastHit[] probe=new RaycastHit[2];
    static int Sweep(Vector3 origin,Vector3 direction,float length,int mask,
                     out RaycastHit single,out RaycastHit[] multiple)
    {
        int count=Physics.RaycastNonAlloc(origin,direction,probe,length,mask,QueryTriggerInteraction.Collide);
        single=probe[0];
        probe[0]=default(RaycastHit);
        multiple=null;
        if(count<2)return count;
        probe[1]=default(RaycastHit);
        multiple=Physics.RaycastAll(origin,direction,length,mask,QueryTriggerInteraction.Collide);
        if(multiple.Length>1)System.Array.Sort(multiple,(a,b)=>a.distance.CompareTo(b.distance));
        return multiple.Length;
    }

    bool Advance(Vector3 point, Quaternion rotation)
    {
        var segment = point - last;
        if (segment.sqrMagnitude < 1e-10f) return true;
        RaycastHit single;
        RaycastHit[] hits;
        int count=Sweep(last,segment.normalized,segment.magnitude,mask,out single,out hits);
        for(int i=0;i<count;i++) {
            var hit=hits==null ? single : hits[i];
            if (!hit.collider || (source && hit.collider.transform.IsChildOf(source.transform)) ||
                (shooter && hit.collider.transform.IsChildOf(shooter.transform))) continue;
            var victim = SignificantParent<DamageReceiver>.Of(hit);
            var character=victim as BricktronDamageReceiver;
            if (victim) {
                if (CombatRules.ArrowShootThroughAllies && shooter && Affiliation.IsAllied(shooter, victim.gameObject)) continue;
                if (struck==null) struck=new HashSet<int>();
                if (!struck.Add(victim.GetInstanceID())) continue;
                bool unit = victim is BricktronDamageReceiver;
                bool through = Kind == BoltKind.Iron && unit && shooter && Affiliation.IsEnemy(shooter, victim.gameObject);
                if (!victim.IsInvincible && victim.CurrentHP > 0) {
                    // Character damage is fixed, independent of arrow multipliers and piercing resistance.
                    float amount = unit ? damage : damage * victim.ProjectileMultiplier;
                    if (Mathf.Approximately(amount, victim.CurrentHP)) amount = victim.CurrentHP;
                    victim.ReceiveAttack(amount, unit ? DamageType.Absolute : DamageType.Piercing,
                        DamageReaction.Twitch, hit.point, segment.normalized, 0f, shooter);
                }
                if (through) { Strike(hit,rotation,segment,BoltHit.Pierce,null); continue; }
            }
            // Terrain, buildings and other solid obstacles always stop the bolt.
            Strike(hit,rotation,segment,character!=null ? BoltHit.Unit : BoltHit.Surface,character);
            enabled = false;
            Destroy(gameObject);
            return false;
        }
        transform.rotation = rotation;
        last = point;
        transform.position = last - rotation * tip;
        return true;
    }
}
