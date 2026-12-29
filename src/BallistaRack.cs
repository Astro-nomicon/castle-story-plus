using UnityEngine;
using UnityEngine.Networking;
using Brix.Game.AI;
using Brix.Game.Components.CatapultSpace;
using Brix.Engine;

public enum BoltKind { Empty, Wood, Iron }

public sealed class BallistaRack : MonoBehaviour
{
    [HideInInspector] public MeshFilter[] slots;
    [HideInInspector] public Mesh[] variants;
    readonly BoltKind[] reserve = new BoltKind[6];
    public int Count { get; private set; }
    public BoltKind Loaded { get; private set; }
    public BoltKind Preferred { get; private set; }
    public int FreeSlots { get { return reserve.Length - Count; } }
    internal ushort State
    {
        get {
            int value=(int)Preferred | ((int)Loaded << 2);
            for(int i=0;i<reserve.Length;i++) value|=(int)reserve[i] << (4+2*i);
            return (ushort)value;
        }
        set {
            if (value == State) return;
            Preferred = (BoltKind)(value & 3);
            Loaded = (BoltKind)((value >> 2) & 3);
            Count = 0;
            for (int i = 0; i < reserve.Length; i++) {
                reserve[i] = (BoltKind)((value >> (4 + 2*i)) & 3);
                if (reserve[i] != BoltKind.Empty) Count++;
            }
            Refresh();
        }
    }

    public void CyclePreference()
    {
        Preferred = Preferred == BoltKind.Empty ? BoltKind.Wood :
            Preferred == BoltKind.Wood ? BoltKind.Iron : BoltKind.Empty;
        if(SwapPreferred())Refresh();
    }

    // Exchange occupied slots in place, even when both boxes are full.
    bool SwapPreferred(){
        if(Loaded==BoltKind.Empty || Preferred==BoltKind.Empty || Loaded==Preferred)return false;
        int i=System.Array.IndexOf(reserve,Preferred,0,Count);
        if(i<0)return false;
        reserve[i]=Loaded;
        Loaded=Preferred;
        return true;
    }

    // Version, preference, chamber, then occupied rack slots in delivery order.
    const string Symbols = "-WI";
    public static string Save(Catapult gun)
    {
        var rack = gun.GetComponent<BallistaRack>();
        if (!rack) return null;
        string state = "1" + Symbols[(int)rack.Preferred] + Symbols[(int)rack.Loaded];
        for (int i = 0; i < rack.Count; i++) state += Symbols[(int)rack.reserve[i]];
        return state;
    }

    public static void Restore(Catapult gun, string state)
    {
        var rack = gun.GetComponent<BallistaRack>();
        if (!rack || state == null || state.Length < 3 || state.Length > 3 + rack.reserve.Length ||
            state[0] != '1') return;
        for (int i = 1; i < state.Length; i++)
            if (Symbols.IndexOf(state[i]) < (i < 3 ? 0 : 1)) return;
        rack.Preferred = (BoltKind)Symbols.IndexOf(state[1]);
        rack.Loaded = (BoltKind)Symbols.IndexOf(state[2]);
        rack.Count = state.Length - 3;
        for (int i = 0; i < rack.reserve.Length; i++)
            rack.reserve[i] = i < rack.Count ? (BoltKind)Symbols.IndexOf(state[3+i]) : BoltKind.Empty;
        rack.started = -1f;
        rack.SwapPreferred();
        rack.Refresh();
    }
    bool NeedsLoad { get { return Count > 0 && Loaded == BoltKind.Empty; } }
    Labor loader;
    Transform model;
    SkinnedMeshRenderer rig;
    bool previousOffscreen;
    Vector3 originalPosition;
    Quaternion originalRotation;
    float started = -1f;
    float Elapsed { get { return started < 0 ? 0f : Time.time - started; } }
    public const float ReloadSeconds = 3f;
    public float Draw { get { return Loaded != BoltKind.Empty ? 1f : Mathf.Clamp01(Elapsed / ReloadSeconds); } }

    internal static readonly System.Collections.Generic.List<BallistaRack> All=new System.Collections.Generic.List<BallistaRack>();
    internal Labor Carrier;
    internal System.Action CancelDelivery;
    internal BallistaUI.TagCache label;
    CatapultOperations operations;
    internal CatapultOperations Operations {
        get {
            if(!operations)operations=GetComponent<CatapultOperations>();
            return operations;
        }
    }
    void OnEnable(){if(!All.Contains(this))All.Add(this);}
    public static bool Present(Component gun) { return gun && gun.GetComponent<BallistaRack>() != null; }
    public static OperatorActions Job(CatapultOperations gun, Labor worker)
    {
        if(!Assigned(gun,worker))return OperatorActions.Nothing;
        return DirectJob(gun,worker);
    }
    public static OperatorActions DirectJob(CatapultOperations gun, Labor worker)
    {
        if(worker.recepteur.RequiresBothHands() || (gun.Operator && gun.Operator!=worker))return OperatorActions.Nothing;
        return OperatorActions.CrankAndAim;
    }
    public static bool Done(CatapultOperations gun) { return !gun.Operator; }
    internal BoltKind ReturnKind {
        get {
            if(FreeSlots!=0 || Preferred==BoltKind.Empty)return BoltKind.Empty;
            for(int i=0;i<Count;i++)if(reserve[i]!=Preferred)return reserve[i];
            return BoltKind.Empty;
        }
    }
    internal bool Exchange(BoltKind incoming,BoltKind outgoing){
        if(!NetworkServer.active || !isActiveAndEnabled || incoming!=Preferred ||
           outgoing==BoltKind.Empty || outgoing!=ReturnKind)return false;
        int slot=System.Array.IndexOf(reserve,outgoing,0,Count);
        reserve[slot]=incoming;
        SwapPreferred();
        Refresh();
        return true;
    }
    public bool TryStore(BoltKind kind)
    {
        if (!NetworkServer.active || !isActiveAndEnabled || Count >= reserve.Length ||
            (kind != BoltKind.Wood && kind != BoltKind.Iron)) return false;
        reserve[Count++] = kind;
        SwapPreferred();
        Refresh();
        return true;
    }

    OperableLocation controls;
    internal bool AtControls(Labor worker)
    {
        if(!worker || !worker.isActiveAndEnabled)return false;
        if(controls==null)controls=new OperableLocation(Operations);
        var pos=worker.transform.position;
        if(controls.TargetReached(worker.gameObject,pos))return true;
        var access=GetComponent<Catapult>().GetPositionPilotage();
        if(XYZ.FromVector3(pos)==access)return true;
        // A path may end against the edge of the access cell.
        var delta=pos-access.ToVector3();
        return Mathf.Abs(delta.y)<=1.05f && delta.x*delta.x+delta.z*delta.z<=1.21f;
    }

    // Keep navigation and the dismount cell on the ground. The picking volume,
    // selection marker and skin follow the rotating deck on every peer.
    static readonly System.Collections.Generic.Dictionary<GameObject,BallistaRack> mounted=
        new System.Collections.Generic.Dictionary<GameObject,BallistaRack>();
    GameObject seated,pick;
    readonly System.Collections.Generic.List<Collider> hidden=new System.Collections.Generic.List<Collider>();
    BricktronOverheadDisplayDriver nameplate;
    Transform originalAnchor,deckAnchor;
    SelectionCircle circle;
    void Follow(Transform anchor){
        if(!nameplate || !anchor)return;
        nameplate.MasterTransform=anchor;
        var label=nameplate.overheadDisplay;
        if(!label)return;
        var constraint=label.GetComponent<TransformConstraint>();
        if(constraint)constraint.masterTransform=anchor;
        label.pivot=anchor;
    }
    Vector3 circleOrigin;
    public static bool Shielded(Component hp){
        return mounted.Count!=0 && hp && Protected(hp.gameObject);
    }
    static bool Protected(GameObject unit){
        BallistaRack rack;
        return unit && mounted.TryGetValue(unit,out rack) && rack && rack.isActiveAndEnabled &&
            rack.loader && rack.loader.isActiveAndEnabled && rack.Operations.Operator==rack.loader;
    }
    public static bool ProtectedVolume(Brix.Game.Components.Volumes.IVolume volume){
        return mounted.Count!=0 && volume!=null && Protected(volume.GameObject);
    }
    public static bool Assigned(CatapultOperations gun,Labor worker){
        if(!worker)return false;
        var current=gun.Operator;
        if(current)return current==worker;
        return worker.Operable as CatapultOperations==gun || gun.GetComponent<BallistaRack>().hiring==worker;
    }
    internal Labor hiring;
    void Mount(Labor worker){
        seated=worker.gameObject;
        mounted[seated]=this;
        foreach(var c in worker.GetComponentsInChildren<Collider>(true)){
            if(c.enabled && c.gameObject.layer==(int)Brix.Game.UnityLayer.UnitsPicking){
                hidden.Add(c);
                c.enabled=false;
            }
        }
        pick=new GameObject("Ballista operator");
        pick.layer=(int)Brix.Game.UnityLayer.UnitsPicking;
        pick.transform.SetParent(worker.transform,false);
        var capsule=pick.AddComponent<CapsuleCollider>();
        capsule.radius=.48f;capsule.height=1.6f;
        capsule.center=Vector3.up*.8f;
        capsule.isTrigger=true;
        nameplate=worker.GetComponent<BricktronOverheadDisplayDriver>();
        if(nameplate && nameplate.MasterTransform){
            originalAnchor=nameplate.MasterTransform;
            deckAnchor=new GameObject("Operator label").transform;
            deckAnchor.SetParent(pick.transform,false);
            deckAnchor.localPosition=worker.transform.InverseTransformPoint(originalAnchor.position);
            Follow(deckAnchor);
        }
    }
    void MoveMarker(Vector3 deck){
        if(pick)pick.transform.position=deck;
        if(!circle || !circle.transform.IsChildOf(loader.transform)){
            circle=loader.GetComponentInChildren<SelectionCircle>();
            if(circle)circleOrigin=circle.transform.localPosition;
        }
        if(circle)circle.transform.position=deck+Vector3.up*.04f;
    }
    internal void LeaveDeck()
    {
        if(!ReferenceEquals(seated,null)){
            mounted.Remove(seated);
            seated=null;
        }
        if(nameplate && deckAnchor && nameplate.MasterTransform==deckAnchor)Follow(originalAnchor);
        originalAnchor=deckAnchor=null;
        nameplate=null;
        if(pick){pick.SetActive(false);Destroy(pick);pick=null;}
        foreach(var c in hidden)if(c)c.enabled=true;
        hidden.Clear();
        if(circle && loader && circle.transform.IsChildOf(loader.transform))circle.transform.localPosition=circleOrigin;
        circle=null;
        if (model && loader) {
            model.position = loader.transform.TransformPoint(originalPosition);
            model.rotation = loader.transform.rotation * originalRotation;
        }
        if (rig) rig.updateWhenOffscreen = previousOffscreen;
        rig = null;
        model = null;
        loader = null;
        started = -1f;
    }

    internal void UpdateOperator()
    {
        var worker = Operations.Operator;
        if (!AtControls(worker)) { LeaveDeck(); return; }
        if (loader != worker) LeaveDeck();
        if (!loader)
        {
            loader = worker;
            var skin = worker.GetComponentInChildren<SkinnedMeshRenderer>();

            if (skin && skin.rootBone && skin.rootBone != worker.transform && skin.rootBone.IsChildOf(worker.transform)) {
                // At a half turn the deck is four cells away from the walking collider.
                rig = skin;
                previousOffscreen = rig.updateWhenOffscreen;
                rig.updateWhenOffscreen = true;
                model = skin.rootBone;
                originalPosition = worker.transform.InverseTransformPoint(model.position);
                originalRotation = Quaternion.Inverse(worker.transform.rotation) * model.rotation;
            }
            Mount(worker);
            if(NetworkServer.active)Debug.Log("[Plus] Ballista mounted "+worker.name);
        }
        var frame = slots[0].transform.parent;
        var deck = frame.TransformPoint(-2f, 1.30f + BallistaModel.Ground - frame.localPosition.y, 0f);
        MoveMarker(deck);
        if (model) {
            model.position = deck + worker.transform.TransformVector(originalPosition);
            model.rotation = Quaternion.LookRotation(frame.right) * originalRotation;
        }
        if (!NetworkServer.active || !NeedsLoad) return;
        if (started < 0f) started = Time.time;
        if (Elapsed < ReloadSeconds) return;
        started = -1f;
        int index = Preferred == BoltKind.Empty ? 0 : System.Array.IndexOf(reserve, Preferred, 0, Count);
        if (index < 0) index = 0;
        Loaded = reserve[index];
        for (int i = index + 1; i < Count; ++i) reserve[i-1] = reserve[i];
        reserve[--Count] = BoltKind.Empty;
        Refresh();
    }

    public BoltKind TryRelease()
    {
        if (!NetworkServer.active || !isActiveAndEnabled || Loaded == BoltKind.Empty ||
            !AtControls(Operations.Operator)) return BoltKind.Empty;
        if (Count > 0) started = Time.time;
        var shot = Loaded;
        Loaded = BoltKind.Empty;
        Refresh();
        return shot;
    }

    void Refresh()
    {
        for (int i = 0; i < slots.Length; ++i)
        {
            var kind = i == reserve.Length ? Loaded : reserve[i];
            slots[i].sharedMesh = kind == BoltKind.Empty ? null : variants[i*2+(int)kind-1];
        }
    }

    void OnDisable()
    {
        All.Remove(this);
        if(CancelDelivery!=null && NetworkServer.active)CancelDelivery();
        CancelDelivery=null;
        operations=null;
        Carrier=null;
        hiring=null;
        LeaveDeck();
        Count = 0;
        Preferred = BoltKind.Empty;
        Loaded = BoltKind.Empty;
        System.Array.Clear(reserve, 0, reserve.Length);
        if (slots != null && slots.Length == 7 && slots[0]) Refresh();
    }
}
