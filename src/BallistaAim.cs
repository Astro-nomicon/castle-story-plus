using System.Collections.Generic;
using UnityEngine;

using UnityEngine.Networking;
using Brix.External.Factories;
using Brix.Game;
using Brix.Game.AI.Damage;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Network;
using Brix.Input;
using Brix.UI.GameSelector;

public sealed class BallistaAim : MonoBehaviour
{
    enum Mode { Direct, Auto, Point, Track }
    Mode mode;


    BallistaRack rack;
    BricktronDamageReceiver target;
    NetworkInstanceId targetId;
    Vector3 point;
    float nextScan;
    bool wasReady;
    public bool HasTarget { get; private set; }
    bool running;
    internal byte Flags { get { return (byte)((int)mode | (HasTarget ? 4 : 0) |
        (running ? 8 : 0)); } }
    internal NetworkInstanceId TargetId { get { return target ? target.netId : default(NetworkInstanceId); } }
    internal void Receive(byte flags, NetworkInstanceId id, Vector3 position)
    {
        var next=(Mode)(flags & 3);
        if(next!=mode && (next==Mode.Track || next==Mode.Auto))ClearPreview();
        mode=next;
        HasTarget = (flags & 4) != 0;
        running = (flags & 8) != 0;
        if (targetId != id) target = null;
        targetId = id;
        point = position;
    }
    internal Vector3 Point { get { return mode == Mode.Point ? point : Vector3.zero; } }

    void Start()
    {


        rack = GetComponent<BallistaRack>();
    }

    void ResetAim()
    {
        mode = Mode.Direct;
        target = null;
        targetId = default(NetworkInstanceId);
        point=Vector3.zero;
        HasTarget = wasReady = false;
        nextScan = 0;
    }

    void OnDisable()
    {
        if(marker)marker.gameObject.SetActive(false);
        running=false;
        ResetAim();

    }

    public static void RequestFireAtWill(CatapultOperations ops)
    {
        var aim = ops.GetComponent<BallistaAim>();
        if (aim) {
            aim.Automatic();
            aim.Begin();
            return;
        }
        ops.RequestFireAtWill();
    }

    public static void RequestHoldFire(CatapultOperations ops)
    {
        var aim = ops.GetComponent<BallistaAim>();
        if(!aim){ops.RequestHoldFire();return;}
        aim.running=false;
        aim.wasReady=false;
        aim.ClearPreview();
    }

    public static void ClearTarget(CatapultOperations ops)
    {
        if (ops.GetComponent<BallistaAim>()) RequestHoldFire(ops);
        else ops.ClearTarget();
    }

    bool Enemy(BricktronDamageReceiver hp)
    {
        if (!hp) return false;
        var unit = hp.gameObject;
        return unit.activeInHierarchy && hp.CurrentHP > 0 && !hp.IsInvincible && Affiliation.IsEnemy(gameObject, unit);
    }

    static Vector3 Center(BricktronDamageReceiver hp)
    {
        return hp.transform.position + Vector3.up;
    }

    static float DistanceSquared(Vector3 position,Vector3 origin)
    {
        Vector3 diff = position - origin;
        return diff.x * diff.x + diff.z * diff.z;
    }

    static bool InRange(float distanceSquared)
    {
        return distanceSquared >= 100f && distanceSquared <= 3600f;
    }

    Vector3 FindTarget()
    {
        float bestHp = 0, nearest = float.PositiveInfinity;
        target = null;
        var best = Vector3.zero;
        var origin = transform.position;
        // Relations are sampled afresh on each scan. Adjacent units often
        // belong to the same faction, particularly during an invasion.
        Faction owner = null, last = null;
        bool haveOwner = false, hostile = false;
        var units = UnitBars.Units;
        for (int i = 0; i < units.Count; ++i) {
            var hp = units[i] as BricktronDamageReceiver;
            if (!hp) continue;
            float health = hp.CurrentHP;
            if (!(health > 0) || health < bestHp) continue;
            var position = hp.transform.position;
            float distance = DistanceSquared(position,origin);
            if (!InRange(distance) || (health == bestHp && distance >= nearest)) continue;
            var unit = hp.gameObject;
            if (!unit.activeInHierarchy || hp.IsInvincible) continue;
            if (!haveOwner) { owner=Faction.GetFaction(gameObject); haveOwner=true; }
            var faction = Faction.GetFaction(unit);
            if (!ReferenceEquals(faction,last)) {
                last = faction;
                hostile = Affiliation.IsEnemy(owner,faction);
            }
            if (!hostile) continue;
            target = hp;
            best = position;
            bestHp = health;
            nearest = distance;
        }
        nextScan = Time.time + .25f;
        return target ? best + Vector3.up : Vector3.zero;
    }

    // Terrain picking can return a block well behind the visible character.
    // Test the live camera ray against the unit before accepting that block.
    RaycastHit[] hoverHits;
    BricktronDamageReceiver PickEnemy(VoxelRaycastHit cursor,bool hover=false)
    {
        var obj=cursor.HitRelevantGameObject;
        var direct=obj ? obj.GetComponentInParent<BricktronDamageReceiver>() : null;
        if(Enemy(direct))return direct;
        var cam=StoryProbe.MainCamera();
        var ray=cam ? cam.ScreenPointToRay(UnityEngine.Input.mousePosition) : cursor.LastRay;
        if(ray.direction.sqrMagnitude<.5f)return null;
        float limit=Vector3.Distance(ray.origin,cursor.RayHit.point)+.35f;
        if(!cursor.HasHit || limit<1f)limit=cam ? cam.farClipPlane : 500f;
        int layers=(1<<(int)UnityLayer.UnitPhysics)|(1<<(int)UnityLayer.UnitsPicking);
        BricktronDamageReceiver best=null;
        // Hover only needs a yes/no answer. Keep the original hit ordering
        // on confirmation and retry a saturated buffer with the full query.
        if(hover && hoverHits==null)hoverHits=new RaycastHit[16];
        int count=hover ? Physics.RaycastNonAlloc(ray,hoverHits,limit,layers,QueryTriggerInteraction.Collide) : 0;
        var hits=hoverHits;
        if(!hover || count==hits.Length){
            hits=Physics.RaycastAll(ray,limit,layers,QueryTriggerInteraction.Collide);
            count=hits.Length;
        }
        for(int i=0;i<count;i++){
            var hit=hits[i];
            if(!hit.collider || hit.distance>limit)continue;
            var hp=SignificantParent<DamageReceiver>.Of(hit) as BricktronDamageReceiver;
            if(!hp)hp=hit.collider.GetComponentInParent<BricktronDamageReceiver>();
            if(!Enemy(hp))continue;
            if(hover)return hp;
            best=hp;
            limit=hit.distance;
        }
        if(best)return best;
        // A visible head or shoulder can extend beyond the picking capsule.
        // Only accept a mesh under this ray and in front of the picked ground.
        var units=UnitBars.Units;
        for(int i=0;i<units.Count;i++){
            var hp=units[i] as BricktronDamageReceiver;
            if(!hp || !hp.gameObject.activeInHierarchy)continue;
            var center=Center(hp);
            var offset=center-ray.origin;
            float depth=Vector3.Dot(offset,ray.direction);
            if(depth<=0f || depth>limit+2f || (offset-ray.direction*depth).sqrMagnitude>6.25f)continue;
            if(!Enemy(hp))continue;
            var skin=hp.GetComponentInChildren<SkinnedMeshRenderer>();
            float distance;
            var bounds=skin && skin.enabled && skin.bounds.size.sqrMagnitude>.1f ?
                skin.bounds : new Bounds(center,new Vector3(1.35f,2.2f,1.35f));
            bounds.Expand(.18f);
            if(!bounds.IntersectRay(ray,out distance) || distance>limit)continue;
            if(hover)return hp;
            best=hp;
            limit=distance;
        }
        return best;
    }

    internal bool HoverEnemy(VoxelRaycastHit hit){
        return PickEnemy(hit,true)!=null;
    }

    // Hover never replaces a committed target.
    public static void Confirm(UNetCatapult client, GameObject weapon, Vector3 position,
                               Vector3 normal, VoxelRaycastHit cursor)
    {
        var aim = weapon.GetComponent<BallistaAim>();
        if (!aim) {
            client.CallCmdSetTarget(weapon, position, normal);
            return;
        }
        if (!User.LocalUser || !Affiliation.BelongsToMe(weapon)) return;
        BallistaFire.EndPreview(weapon.GetComponent<Catapult>());
        var hit = cursor.RayHit;
        position = hit.point;
        normal = hit.normal;
        var unit=aim.PickEnemy(cursor);
        if(unit) aim.GetComponent<BallistaNetwork>().Order(BallistaOrder.Track,unit);
        else aim.GetComponent<BallistaNetwork>().Order(BallistaOrder.Point, null, position, normal);
    }

    internal void SetManual(BricktronDamageReceiver unit, Vector3 position, Vector3 normal)
    {
        if (unit && !Enemy(unit)) return;
        if(!InRange(DistanceSquared(unit ? unit.transform.position : position,transform.position))){
            ResetAim();
            running=false;
            ClearPreview();
            return;
        }
        ResetAim();
        if (unit) {
            mode = Mode.Track;
            target = unit;
            targetId = unit.netId;
            point = Center(unit);
        } else {
            mode = Mode.Point;
            point = position;
        }
        ClearPreview();
    }

    internal bool Resolve(out Vector3 position)
    {
        position = Vector3.zero;
        HasTarget = false;
        if (mode == Mode.Direct) {
            return false;
        } else if (mode == Mode.Point) {
            position = point;
        } else if (mode == Mode.Auto) {
            bool ready = rack.Loaded != BoltKind.Empty && rack.Operations.Operator;
            bool rescan = Time.time >= nextScan || (ready && !wasReady);
            wasReady = ready;
            if (!rescan) {
                if (!target) return false;
                if (Enemy(target)) {
                    position = Center(target);
                    if (InRange(DistanceSquared(position,transform.position))) {
                        HasTarget = true;
                        return true;
                    }
                }
            }
            position = FindTarget();
            HasTarget = target;
            return HasTarget;
        } else {
            if (!Enemy(target) || target.netId != targetId) {
                ResetAim();
                running=false;
                return false;
            }
            position = Center(target);
        }
        HasTarget = InRange(DistanceSquared(position,transform.position));
        return HasTarget;
    }

    internal bool Tracking { get {return mode==Mode.Track;} }
    internal bool FixedPoint { get {return mode==Mode.Point;} }
    internal bool HasOrder { get {return mode!=Mode.Direct;} }
    internal bool Auto { get {return mode==Mode.Auto;} }
    internal bool Running { get {return running;} }
    void ClearPreview(){
        BallistaFire.EndPreview(GetComponent<Catapult>());
    }
    internal void Automatic(){
        ResetAim();
        mode=Mode.Auto;
        ClearPreview();
    }
    internal void Begin(){
        if(!HasOrder)return;
        ClearPreview();
        running=true;
        nextScan=0;
    }
    internal void AfterShot(){
        if(FixedPoint && rack.Count==0 && rack.Loaded==BoltKind.Empty)running=false;
    }
    internal void Pick()
    {
        var list=new List<GameObject>{gameObject};
        Picking.Instance.SendPicker(Pickers.CatapultTargetPlacement,null,
            new CatapultTargetPicker.CatapultTargetPlacementOptions(list));
    }
    UnityEngine.UI.Image marker;
    void HideMarker(){if(marker && marker.gameObject.activeSelf)marker.gameObject.SetActive(false);}
    void LateUpdate()
    {
        if(!Tracking || !target || target.netId!=targetId || !Enemy(target) ||
            !User.LocalUser || !Affiliation.BelongsToMe(gameObject)){HideMarker();return;}
        var cam=StoryProbe.MainCamera();
        if(!cam){HideMarker();return;}
        var skin=target.GetComponentInChildren<SkinnedMeshRenderer>();
        if(skin && skin.enabled && !skin.isVisible){HideMarker();return;}
        var top=target.transform.position+Vector3.up*2.15f;
        if(skin)top.y=Mathf.Max(top.y,skin.bounds.max.y);
        var screen=cam.WorldToScreenPoint(top);
        if(screen.z<=cam.nearClipPlane || screen.z>=cam.farClipPlane){HideMarker();return;}
        if(!marker){
            var overlay=new GameObject("Ballista target",typeof(Canvas));
            overlay.transform.SetParent(transform,false);
            var canvas=overlay.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=25;
            marker=new GameObject("Crosshair",typeof(UnityEngine.UI.Image)).GetComponent<UnityEngine.UI.Image>();
            marker.transform.SetParent(overlay.transform,false);
            marker.raycastTarget=false;
            marker.sprite=Brix.UI.Icons.IconKeys._UI_Target.Get64();
            marker.color=new Color(1f,.77f,.04f,1f);
        }
        float size=Mathf.Clamp(Screen.height/36f,24f,44f);
        marker.rectTransform.sizeDelta=Vector2.one*size;
        marker.transform.position=new Vector3(screen.x,screen.y+size,0);
        if(!marker.gameObject.activeSelf)marker.gameObject.SetActive(true);
    }
    void Update()
    {
        if (!NetworkServer.active && targetId.Value!=0 && (!target || target.netId!=targetId)) {
            var obj=ClientScene.FindLocalObject(targetId);
            target=obj ? obj.GetComponent<BricktronDamageReceiver>() : null;
        }
    }
}
