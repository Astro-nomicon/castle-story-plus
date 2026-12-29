using System;
using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;
using MoonSharp.Interpreter;

public static class StoryProbe {
    // The UI's private count request still uses the game's exact lists. All
    // other scripts get the original MoonSharp conversion, including order.
    public static DynValue CrewList(Script script,List<Brix.Lua.LuaDriver> workers,bool flag,CallbackArguments args){
        if(args.Count!=0){
            var mode=args[args.Count-1];
            if(mode.Type==DataType.String && mode.String=="__csp_crew_count")
                return DynValue.NewNumber(workers.Count);
        }
        return DynValue.FromObject(script,workers,flag);
    }

    static Vector2[] taps;
    static Vector3[] verts, normals;
    static int[] indices;
    static List<ParticleSystem> effects;
    static List<RaycastResult> hits;
    static EventSystem owner;
    static PointerEventData pointer;
    static bool inRaycast, inEffects;
    static int rayCalls, effectCalls, blurCalls, bridgeCalls, arrayHits;

    public static void UploadNatureMesh(Mesh mesh,string pool) {
        // MineralRegistry and BoulderRegistry reuse the LOD 0 render mesh
        // for the collider of a partially mined resource, even on a cache hit.
        if(pool=="Crystal L0" || pool=="Boulder L0") return;
        mesh.UploadMeshData(true);
    }

    public static Vector2[] Taps(int n) {
        blurCalls++;
        if(taps==null || taps.Length!=n) taps=new Vector2[n];
        else arrayHits++;
        return taps;
    }
    // The bridge can rebuild every frame. Never recycle a shared prefab mesh.
    public static Mesh BridgeMesh(ref Mesh mesh,MeshCollider collider) {
        if(!mesh) mesh=new Mesh();
        else {
            if(collider && collider.sharedMesh==mesh) collider.sharedMesh=null;
            mesh.Clear();
        }
        return mesh;
    }
    public static void ReleaseBridgeMesh(ref Mesh mesh) {
        if(mesh) UnityEngine.Object.Destroy(mesh);
        mesh=null;
    }
    // The bridge fills all four vertices and six indices per segment before Mesh copies them.
    public static Vector3[] Vertices(int n) {
        bridgeCalls++;
        if(n>16384) return new Vector3[n];
        if(verts==null || verts.Length!=n) verts=new Vector3[n];
        else arrayHits++;
        return verts;
    }
    public static Vector3[] Normals(int n) {
        if(n>16384) return new Vector3[n];
        if(normals==null || normals.Length!=n) normals=new Vector3[n];
        else arrayHits++;
        return normals;
    }
    public static int[] Indices(int n) {
        if(n>24576) return new int[n];
        if(indices==null || indices.Length!=n) indices=new int[n];
        else arrayHits++;
        return indices;
    }
    public static void PlayEffects(Component source) {
        effectCalls++;
        bool nested=inEffects;
        if(effects==null) effects=new List<ParticleSystem>(8);
        List<ParticleSystem> list=nested ? new List<ParticleSystem>() : effects;
        inEffects=true;
        try {
            source.GetComponentsInChildren<ParticleSystem>(false,list);
            for(int i=0;i<list.Count;i++) list[i].Play();
        } finally {
            list.Clear();
            inEffects=nested;
        }
    }
    public static bool Ray(Vector2 point,out RectTransform highest) {
        rayCalls++;
        var es=EventSystem.current;
        highest=null;
        if(!es) return false;
        bool nested=inRaycast;
        if(hits==null) hits=new List<RaycastResult>(16);
        var list=nested ? new List<RaycastResult>() : hits;
        if(owner!=es || pointer==null) {
            owner=es;
            pointer=new PointerEventData(es);
        }
        var data=nested ? new PointerEventData(es) : pointer;
        inRaycast=true;
        try {
            data.Reset();
            data.position=point+new Vector2(Screen.width/2f,Screen.height/2f);
            es.RaycastAll(data,list);
            for(int i=0;i<list.Count;i++) {
                var go=list[i].gameObject;
                if(!go) continue;
                var rect=go.GetComponent<RectTransform>();
                if(rect && (!highest || !rect.IsChildOf(highest))) highest=rect;
            }
            return highest!=null;
        } finally {
            list.Clear();
            inRaycast=nested;
        }
    }
    internal static void ReleaseView() {
        cached=null;
        cameraFrame=-1;
        visibility=sorting=default(View);
        owner=null;
        pointer=null;
    }
    static int cameraFrame = -1;
    static Camera cached;
    static float retryAfter;


    public static Camera MainCamera() { return CameraAt(Time.frameCount); }
    static Camera CameraAt(int frame) {
        if(cameraFrame!=frame || !cached || !cached.isActiveAndEnabled) {
            cached=Camera.main;
            cameraFrame=frame;
        }
        return cached;
    }
    // Drivers and canvases are updated in separate passes. The camera can
    // move between them, so each pass takes its own position snapshot.
    struct View {
        public int frame;
        public Camera camera;
        public Vector3 position;
        public float rangeSquared;
        public bool Read(bool needRange) {
            int current=Time.frameCount;
            var cam=CameraAt(current);
            if(!cam)return false;
            if(frame!=current || !ReferenceEquals(camera,cam)) {
                camera=cam;
                frame=current;
                position=cam.transform.position;
                if(needRange) {
                    float range=Screen.height/5f;
                    rangeSquared=range*range;
                }
            }
            return true;
        }
    }
    static View visibility,sorting;
    public static bool CloseEnough(Transform pivot,bool previous) {
        if(!visibility.Read(true) || !pivot)return previous;
        return (visibility.position-pivot.position).sqrMagnitude<visibility.rangeSquared;
    }
    public static void SortLabel(Canvas canvas,Transform pivot) {
        if(!sorting.Read(false) || !canvas || !pivot)return;
        int order=-(int)Vector3.Distance(pivot.position,sorting.position);
        if(canvas.sortingOrder!=order)canvas.sortingOrder=order;
    }
    public static void Failed() {
        retryAfter=Time.realtimeSinceStartup+30f;
    }
    public static float Interval(float original) {
        float remaining=retryAfter-Time.realtimeSinceStartup;
        return remaining>original ? remaining : original;
    }
}
