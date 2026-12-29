using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Brix.Assets;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Network;
using Brix.Input;
using UnityEngine;
using UnityEngine.Networking;
using Timer = System.Diagnostics.Stopwatch;

#if INVENTORY
// Cumulative volumes for discovery only. Do not retain references to the game.
public static class MatchMemory {
    static readonly int[] hits=new int[65536];
    static readonly long[] payload=new long[65536];
    public static void Hit(int id){System.Threading.Interlocked.Increment(ref hits[id]);}
    public static void ArrayHit(Array value,int stride,int id){
        Hit(id);
        System.Threading.Interlocked.Add(ref payload[id],(long)value.Length*stride);
    }
    public static void Save(string stage){
        using(var file=new StreamWriter(stage+".tsv"))
            for(int i=0;i<hits.Length;i++)if(hits[i]!=0)
                file.WriteLine(i+"\t"+hits[i]+"\t"+payload[i]);
    }
}
#endif

#if MEMORY
public static class MatchMemory {
    static int[] hits, lengths;
    static readonly int[][] windows=new int[12][];
    static readonly long[] heap=new long[12];
    static int slot;
    // Sampled updates are predominantly on the main thread. A job that
    // finishes at the window boundary may still hold the previous buffer.
    public static void Hit(int id) { var buffer=hits; if(buffer!=null)buffer[id]++; }
    public static void ArrayHit(int n,int id) {
        var buffer=hits;
        if(buffer!=null){buffer[id]++;lengths[id]+=n;}
    }
    public static void Start(int index) {
        if(windows[0]==null)for(int i=0;i<12;i++)windows[i]=new int[65536];
        slot=index*2;
        // The shipping Unity player returns zero for Profiler.GetMonoUsedSizeLong.
        // Do not request a collection to obtain a sample.
        heap[slot]=GC.GetTotalMemory(false);
        lengths=windows[slot+1];
        hits=windows[slot];
    }
    public static void Stop() {
        hits=null;
        heap[slot+1]=GC.GetTotalMemory(false);
    }
    public static void Save() {
        using(var file=new StreamWriter("memory.tsv")) {
            for(int j=0;j<12;j+=2){
                file.WriteLine((j/2)+"\theap\t"+heap[j]+"\t"+heap[j+1]);
                for(int i=0;i<windows[j].Length;i++) if(windows[j][i]!=0)
                    file.WriteLine((j/2)+"\t"+i+"\t"+windows[j][i]+"\t"+windows[j+1][i]);
            }
        }
    }
}
#endif

// Injected only into a fresh lab player, never into the shipped Plus DLL.
public sealed class MatchProbe : MonoBehaviour {
#if CAPPED
    const int limit=60;
#else
    const int limit=-1;
#endif
    static bool booted;
    static void Log(string text) { Debug.Log("[Match] " + text); }
    public static void Boot() {
        if (booted || !File.Exists("../match.lab") || !File.Exists("run.flag")) return;
        booted = true;
#if HEAP
        if(File.Exists("geometry.flag")) geometry=new System.Collections.Generic.List<Mesh>();
#endif
        var host = new GameObject("Frame sampler");
        DontDestroyOnLoad(host);
        host.AddComponent<MatchProbe>();
    }

    struct Sample { public int phase, frame, collections, round; public long ticks; }
    readonly Sample[] samples = new Sample[64000];
    readonly Vector3[] start = new Vector3[100];
    readonly Vector3[] home = new Vector3[100];
    int round;
    int total, step, rendered, previousGC, firstFrame, firstRender, count;
    long previous, began, postRender, workTicks;
    float checkAt, until, ready;
    Labor[] workers;
    Camera main;
    FogOfWarRenderer fog;
    UNetProjectCmd orders;
    Vector3 cameraPosition;
    Quaternion cameraRotation;
    static readonly Vector3 center = new Vector3(608,144,435);
    static readonly string[] phases = { "idle", "move" };
#if HEAP
    static int batches,readable;
    static long vertices,indices;
    static WeakReference terrainIndex;
    static System.Collections.Generic.List<Mesh> geometry;
    public static void RecordBatch(Mesh mesh) {
        if(geometry!=null)geometry.Add(mesh);
        ++batches;
        if(mesh.isReadable)++readable;
        vertices+=mesh.vertexCount;
        for(int i=0;i<mesh.subMeshCount;i++)indices+=mesh.GetIndexCount(i);
    }

    // Optional baseline-only diagnostic after all frame and in-match heap samples.
    // A standalone Unity player can report zero through the Profiler API.
    // Array payload is counted separately and is not a measurement of native RAM.
    static void CheckGeometry() {
        long before=0,after=0,attributes=0,indexCount=0;
        int live=0;
        foreach(var mesh in geometry) {
            if(!mesh)continue;
            if(!mesh.isReadable)throw new Exception("Use an unmodified 1.2.8 baseline for geometry.flag");
            ++live;
            attributes+=12L*(mesh.vertices.Length+mesh.normals.Length)+16L*mesh.tangents.Length+
                8L*(mesh.uv.Length+mesh.uv2.Length)+4L*mesh.colors32.Length;
            for(int i=0;i<mesh.subMeshCount;i++)indexCount+=mesh.GetIndexCount(i);
            before+=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh);
            var bounds=mesh.bounds;
            int n=mesh.vertexCount;
            mesh.UploadMeshData(true);
            if(mesh.isReadable || !mesh.bounds.Equals(bounds) || mesh.vertexCount!=n)
                throw new Exception("Batch metadata changed");
            after+=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh);
        }
        geometry=null;
        Log("geometry live "+live+" attributeBytes "+attributes+" indices "+indexCount+" profilerBefore "+before+" profilerAfter "+after);
    }

    // Test harness only. Collect outside the measured windows. The player
    // shipped to users never calls this code.
    static void Snapshot(string stage) {
        string scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        int n=FindObjectsOfType<Labor>().Length;
        long before=GC.GetTotalMemory(false);
        var clock=Timer.StartNew();
        GC.Collect();
        clock.Stop();
        long retained=GC.GetTotalMemory(false);
        Log("heap "+stage+" scene "+scene+" workers "+n+" before "+before+" after "+retained+" gcMs "+clock.ElapsedMilliseconds);
        if(stage=="loaded" || stage=="returned") {
            var lod=Brix.Game.AI.Pathfinding.PathNodeRegistry.TerrainLod as Brix.Pathfinding.Test.TestTerrainLod;
            if(stage=="loaded" && lod!=null)terrainIndex=new WeakReference(lod.pathNodes);
            Log("index "+stage+" registered "+(lod==null ? 0 : lod.pathNodes.Count)+
                " alive "+(terrainIndex!=null && terrainIndex.IsAlive));
        }
        if(stage=="played")
            Log("batches "+batches+" readable "+readable+" vertices "+vertices+" indices "+indices);
#if INVENTORY
        MatchMemory.Save(stage);
#endif
    }
#endif

    IEnumerator Start() {
        Log("boot " + SystemInfo.graphicsDeviceName + " " + SystemInfo.processorType);
        Application.runInBackground = true;
        yield return new WaitForSeconds(2);
#if CHECK_TRANSPORT
        var wire=new Loopback().Run();
        while(true){
            try{
                if(!wire.MoveNext())break;
            }catch(Exception e){
                Log("FAIL transport "+e);
                enabled=false;
                Application.Quit();
                yield break;
            }
            yield return null;
        }
        Log("UNet loopback OK");
#endif
#if HEAP
        Snapshot("menu");
#endif
        GameParam.Map = AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
        GameParam.Gamemode = AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
        GameParam.Preset = AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
            null,(AssetQueryParameters)15,(AssetPlayableContext)255);
        GameParam.StartGame(delegate { Log("started"); });
    }
    void Rendered(Camera camera) {
        if (camera == main) { ++rendered; postRender=Timer.GetTimestamp(); }
    }
    void Update() {
        try { Tick(); }
        catch(Exception ex) { Log("FAIL " + ex); Finish(); }
    }
    void Finish() {
        Camera.onPostRender -= Rendered;
        step=6;
        until=Time.realtimeSinceStartup+8;
#if HEAP
        workers=null;main=null;orders=null;fog=null;
        until=Time.realtimeSinceStartup+20;
#endif
        var world=FindObjectOfType<Architecte>();
        if(world && Architecte.commence)
            typeof(Architecte).GetMethod("LeaveGame",System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(world,null);
    }
    void Tick() {
        float now = Time.realtimeSinceStartup;
        if (step==6) {
            if (now>until) {
                enabled=false;
#if HEAP
                Snapshot("returned");
#endif
                Log("exit"); Application.Quit();
            }
            return;
        }
        if (now > 340) throw new Exception("Timeout at step " + step);
        if (step < 2) {
            if (now < checkAt) return;
            checkAt = now + .5f;
            if (File.Exists("stop.flag")) throw new Exception("Stop requested");
            if (!User.LocalUser || !Architecte.commence) return;
            workers = FindObjectsOfType<Labor>();
            if (workers.Length == 0) return;
            if (step == 0) {
                Log("first workers " + workers.Length + " t=" + now);
                GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate {
                    ready=Time.realtimeSinceStartup;
                    Log("ready t=" + ready);
                },null);
                checkAt = now+2;
                ++step;
                return;
            }
            if (ready==0 || now<ready+2) return;
            if (workers.Length != 100) throw new Exception("Expected 100 workers, got " + workers.Length);
            if (ClockConfig.Paused) throw new Exception("Paused");
            orders = User.LocalUser.GetComponent<UNetProjectCmd>();
            fog = FindObjectOfType<FogOfWarRenderer>();
            main = Camera.main;
            if (!orders || !main || !fog) throw new Exception("Missing orders, camera or fog");
            Application.runInBackground = true;
            Screen.SetResolution(1280,720,false);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = limit;
            if (LocalFactionVision.AllVisible) LocalFactionVision.ToggleFogSystem(true);
            var rig = FindObjectOfType<CameraScript>();
            var angle = Quaternion.Euler(54f, 45f, 0f);
            if (rig) {
                rig.enabled = false;
                rig.Positionner(center-angle*Vector3.forward*36f,angle,36f);
            }
            Camera.onPostRender += Rendered;
            Log("loaded " + workers.Length + " workers, rig " + (bool)rig + " t=" + now);
            until = now + 7;
            step = 2;
        }
        if (step == 2) {
            if (now < until) return;
            foreach(var renderer in FindObjectsOfType<FogOfWarRenderer>()) {
                Log("fog " + renderer.name + " active " + renderer.isActiveAndEnabled + " current " +
                    renderer.currentVisionCount + "/" + renderer.allVisionCount + " allVisible " + LocalFactionVision.AllVisible +
                    " sources " + FindObjectsOfType<LocalFactionVision>().Length);
                if (renderer.currentVisionCount > fog.currentVisionCount) fog=renderer;
            }
            Log("main " + main.name + " active " + main.isActiveAndEnabled + " paused " + ClockConfig.Paused);
            cameraPosition = main.transform.position;
            cameraRotation = main.transform.rotation;
            Log("camera " + cameraPosition + " angle " + cameraRotation.eulerAngles +
                " screen " + Screen.width + "x" + Screen.height + " quality " + QualitySettings.GetQualityLevel() +
                " fpsLimit " + Application.targetFrameRate + " vSync " + QualitySettings.vSyncCount +
                " timeScale " + Time.timeScale + " fog " + fog.currentVisionCount + "/" + fog.allVisionCount +
                " warmup renders " + rendered);
            Array.Sort(workers,delegate(Labor a,Labor b){
                return a.GetComponent<NetworkIdentity>().netId.Value.CompareTo(b.GetComponent<NetworkIdentity>().netId.Value);
            });
            for (int i=0; i<workers.Length; i++) {
                start[i]=workers[i].transform.position;
                int column=i%10;
                home[i]=new Vector3(594+2*column+(column>=5?6:0),144,425+2*(i/10));
            }
#if HEAP
            Snapshot("loaded");
            if(File.Exists("capture.flag")) Application.CaptureScreenshot("loaded.png");
            until=Time.realtimeSinceStartup+2;
            step=7;
            return;
        }
        if(step==7) {
            if(now<until)return;
#endif
            Begin(3);
            return;
        }
        if (step == 4) {
            if (now < until) return;
            Begin(5);
            return;
        }
        if (step != 3 && step != 5) return;
        long time = Timer.GetTimestamp();
        if(postRender>previous && postRender<=time) workTicks+=postRender-previous;
        int gc = GC.CollectionCount(0);
        samples[total++] = new Sample { phase=step==3?0:1, frame=Time.frameCount, round=round,
            ticks=time-previous, collections=gc-previousGC };
        previous = time;
        previousGC = gc;
        if (time-began < Timer.Frequency*10L) return;
#if SECTIONS
        FrameSections.Active=false;
#endif
#if MEMORY
        MatchMemory.Stop();
#endif
        int moved = 0;
        for (int i=0; i<workers.Length; i++) {
            if (!workers[i] || !workers[i].isActiveAndEnabled) throw new Exception("Missing worker");
            if ((workers[i].transform.position-start[i]).sqrMagnitude > 4f) ++moved;
        }
        Log(phases[step==3?0:1] + " frames " + (Time.frameCount-firstFrame) + " renders " +
            (rendered-firstRender) + " moved " + moved + " units " + FindObjectsOfType<Labor>().Length +
            " fog " + fog.currentVisionCount + " camera " + main.transform.position + " t=" + now +
            " updateToRenderMs=" + (1000.0*workTicks/Timer.Frequency/(Time.frameCount-firstFrame)).ToString("F3",CultureInfo.InvariantCulture));
        if (rendered-firstRender != Time.frameCount-firstFrame) throw new Exception("Missed render");
        Validate();
        // Idle workers may roam on their own or spread out around the crystal.
        if (++round<3 && step==3) {
            for(int i=0;i<workers.Length;i++) start[i]=workers[i].transform.position;
            Begin(3);
            return;
        }
        if (step==3 || round<3) {
            if (step==3) round=0;
            // Exchange the two groups across the crystal. The same 100 orders
            // are issued outside the timed interval in both versions.
            for (int i=0; i<workers.Length; i++) {
                start[i] = workers[i].transform.position;
                var p=home[i];
                float x=Mathf.Round(p.x);
                orders.CallCmdAddMoveToGoal(workers[i].gameObject, new Vector3(round==1?x:1212-x,144,Mathf.Round(p.z)),false,false);
            }
            until = now+.2f;
            step = 4;
            return;
        }
        Camera.onPostRender -= Rendered;
#if SECTIONS
        FrameSections.Save();
#endif
#if HEAP
        Snapshot("played");
        if(geometry!=null)CheckGeometry();
#endif
        for(int window=0;window<3;window++) using (var file = new StreamWriter("frames"+window+".csv")) {
            file.WriteLine("phase,frame,ms,gc,units");
            for(int i=0;i<total;i++) {
                Sample s=samples[i];
                if(s.round!=window)continue;
                file.WriteLine(phases[s.phase]+","+s.frame+","+
                    (1000.0*s.ticks/Timer.Frequency).ToString("F6",CultureInfo.InvariantCulture)+","+s.collections+","+count);
            }
        }
#if MEMORY
        MatchMemory.Save();
#endif
        Log("PASS frames " + total);
        Finish();
    }
    void Validate() {
        count=FindObjectsOfType<Labor>().Length;
        if (count!=100 || ClockConfig.Paused || Time.timeScale!=1f || QualitySettings.vSyncCount!=0 ||
            Application.targetFrameRate!=limit || !fog.isActiveAndEnabled || LocalFactionVision.AllVisible ||
            fog.currentVisionCount<100 || (main.transform.position-cameraPosition).sqrMagnitude>.01f ||
            Quaternion.Angle(cameraRotation,main.transform.rotation)>.1f)
            throw new Exception("Invalid scene, workers, fog, camera, clock or FPS cap");
    }
    void Begin(int next) {
        Validate();
        step=next;
        firstRender=rendered;
        firstFrame=Time.frameCount;
        workTicks=0;
#if MEMORY
        MatchMemory.Start((next==3 ? 0 : 3)+round);
#endif
        previousGC=GC.CollectionCount(0);
#if SECTIONS
        FrameSections.Begin(next==3?0:1);
#endif
        began=previous=Timer.GetTimestamp();
    }
}
