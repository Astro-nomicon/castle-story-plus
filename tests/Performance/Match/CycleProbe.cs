using System;
using System.IO;
using System.Reflection;
using Brix.Assets;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Network;
using Brix.Input;
using Brix.Pathfinding.Test;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

// Only injected into an offline benchmark copy. Never hold a reference across LeaveGame.
public sealed class MatchProbe : MonoBehaviour {
    static readonly string[] maps={
        "PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1",
        "Colibri_fcfb2b12-1262-4ed3-9adf-78045bee8465"
    };
    static bool booted;
    static void Log(string message){Debug.Log("[Cycle] "+message);}
    public static void Boot(){
        if(booted || !File.Exists("../match.lab") || !File.Exists("run.flag"))return;
        booted=true;
        var host=new GameObject("Scene lifetime probe");
        DontDestroyOnLoad(host);
        if(File.ReadAllText("run.flag").StartsWith("bridge "))host.AddComponent<BridgeCheck>();
        else host.AddComponent<MatchProbe>();
    }

    int cycle,step,orders;
    float at,timeout;
    Labor[] workers;
    WeakReference serverObjects;
    readonly WeakReference[][] old=new WeakReference[3][];
    bool ready;
    Vector3 Center {get {return cycle%2==0?new Vector3(608,144,435):new Vector3(438,169,679);}}
    static string Scene {get {return SceneManager.GetActiveScene().name;}}
    void Start(){
        Application.runInBackground=true;
        at=Time.realtimeSinceStartup+2;
        timeout=at+300;
    }
    void Update(){
        try{Tick();}
        catch(Exception e){Log("FAIL "+e); enabled=false; Application.Quit();}
    }
    void StartMap(float now){
        ready=false;
        orders=0;
        GameParam.Map=AssetDispensary.maps.SendCodenameQuery(maps[cycle%2]);
        GameParam.Gamemode=AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
        GameParam.Preset=AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
            null,(AssetQueryParameters)15,(AssetPlayableContext)255);
        Log("start "+(cycle+1)+" "+maps[cycle%2]);
        GameParam.StartGame(delegate{ Log("starting"); });
        timeout=now+480;
        step=1;
    }
    void Remember(){
        if(!NetworkServer.active || NetworkServer.objects.Count<workers.Length)
            throw new Exception("Missing server objects");
        serverObjects=new WeakReference(NetworkServer.objects);
        var test=TestPathfinding.Instance;
        var lod=Brix.Game.AI.Pathfinding.PathNodeRegistry.TerrainLod as TestTerrainLod;
        if(!test || lod==null || lod.pathNodes.Count==0 || !ReferenceEquals(test.TerrainNodes,lod.pathNodes))
            throw new Exception("Missing navigation index");
        object first=null;
        foreach(var n in lod.pathNodes.Values){first=n;break;}
        var refs=new WeakReference[8+workers.Length];
        refs[0]=new WeakReference(test);
        refs[1]=new WeakReference(test.pathfinding);
        refs[2]=new WeakReference(lod);
        refs[3]=new WeakReference(lod.pathNodes);
        refs[4]=new WeakReference(first);
        refs[5]=new WeakReference(FindObjectOfType<Architecte>());
        refs[6]=new WeakReference(FindObjectOfType<FogOfWarRenderer>());
        refs[7]=new WeakReference(Camera.main);
        for(int i=0;i<workers.Length;i++)refs[8+i]=new WeakReference(workers[i]);
        old[cycle]=refs;
        Log("index "+(cycle+1)+" count "+lod.pathNodes.Count);
    }
    void Snapshot(string stage){
        int active=FindObjectsOfType<Labor>().Length;
        int expected=workers==null?0:100;
        if(active!=expected || Scene!=(expected==0?"SceneMenu":"ScenePrincipale"))
            throw new Exception("Unexpected scene "+Scene+" workers "+active);
        long before=GC.GetTotalMemory(false);
        GC.Collect();
        long after=GC.GetTotalMemory(false);
        string line="snapshot "+(cycle+1)+" "+stage+" "+Scene+" workers "+active+" before "+before+" after "+after+
            " meshes "+Resources.FindObjectsOfTypeAll(typeof(Mesh)).Length+
            " materials "+Resources.FindObjectsOfTypeAll(typeof(Material)).Length+
            " objects "+Resources.FindObjectsOfTypeAll(typeof(GameObject)).Length+" orders "+orders;
        for(int j=0;j<old.Length;j++){
            var refs=old[j];
            if(refs==null)continue;
            int live=0;
            line+=" map"+(j+1)+" ";
            for(int i=0;i<8;i++)line+=refs[i].IsAlive?"1":"0";
            for(int i=8;i<refs.Length;i++)if(refs[i].IsAlive)++live;
            line+=" "+live;
        }
        Log(line+" "+Roots());
        if(stage=="settled"){
            var retired=serverObjects.Target as System.Collections.IDictionary;
            Log("retired server objects "+(retired==null?0:retired.Count));
            PoolMembers();
            var listeners=(Delegate)typeof(SceneManager).GetField("sceneLoaded",
                BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            int stale=0;
            if(listeners!=null)foreach(var callback in listeners.GetInvocationList()){
                if(callback.Target is NetworkLobbyPlayer && !(NetworkLobbyPlayer)callback.Target)++stale;
            }
            Log("stale lobby callbacks "+stale);
        }
    }
    static void PoolMembers(){
        var q=(System.Collections.Generic.Queue<SearchPathRequest>)typeof(Brix.Utils.ObjectPool<SearchPathRequest>)
            .GetField("_queue",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        int holding=0,count;
        lock(q){
            count=q.Count;
            foreach(var r in q)
                if(r.TerrainLod!=null || HasMap(r.DirectBuilder) || HasMap(r.ImproveBuilder) || HasMap(r.MaximizeBuilder) ||
                   (r.ResultPath!=null && r.ResultPath.terrainLod!=null) ||
                   (r.PathUnroller!=null && r.PathUnroller.PathLod is TestTerrainLod))++holding;
        }
        Log("free "+count+" holding "+holding);
    }
    static bool HasMap(Brix.Pathfinding.PathLodBuilder b){
        if(b==null)return false;
        if(b.pathLod is TestTerrainLod)return true;
        if(b.pathLods!=null)foreach(var x in b.pathLods)if(x is TestTerrainLod)return true;
        return false;
    }
    static string Roots(){
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        var type=typeof(Brix.Game.Network.NetworkLocator<Brix.Game.Network.NetworkSignal<Brix.Game.AI.TaskResult>>);
        var dict=(System.Collections.IDictionary)type.GetField("transactor2locator",flags).GetValue(null);
        int dead=0;
        foreach(UnityEngine.Object key in dict.Keys)if(!key)++dead;
        var it=typeof(Brix.Game.AI.Location).GetField("_branchIterator",flags).GetValue(null);
        var lod=it==null?null:it.GetType().GetField("PathLod").GetValue(it) as TestTerrainLod;
        bool current=lod!=null && ReferenceEquals(lod,Brix.Game.AI.Pathfinding.PathNodeRegistry.TerrainLod);
        return "locators "+dict.Count+" dead "+dead+" iterator "+(lod==null?0:lod.pathNodes.Count)+" current "+current;
    }
    void Move(){
        var cmd=User.LocalUser.GetComponent<UNetProjectCmd>();
        for(int i=0;i<workers.Length;i++){
            var p=Center;
            int col=i%10;
            p.x+=((orders%2==0)?1:-1)*(-12+2*col+(col>=5?6:0));
            p.z+=-10+2*(i/10);
            cmd.CallCmdAddMoveToGoal(workers[i].gameObject,p,false,false);
        }
        ++orders;
    }
    void Leave(float now){
        workers=null;
        var world=FindObjectOfType<Architecte>();
        typeof(Architecte).GetMethod("LeaveGame",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(world,null);
        at=now+8;
        step=4;
    }
    void Tick(){
        float now=Time.realtimeSinceStartup;
        if(now>timeout)throw new Exception("timeout step "+step+" scene "+Scene);
        if(now<at)return;
        if(step==0){
            if(cycle==0)Snapshot("initial");
            StartMap(now);
        }else if(step==1){
            at=now+.5f;
            if(!User.LocalUser || !Architecte.commence || !FindObjectOfType<Labor>())return;
            GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate{ready=true;},null);
            step=2;
        }else if(step==2){
            if(!ready)return;
            Application.runInBackground=true;
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=60;
            var rig=FindObjectOfType<CameraScript>();
            var angle=Quaternion.Euler(54f,45f,0f);
            if(rig){rig.enabled=false;rig.Positionner(Center-angle*Vector3.forward*36f,angle,36f);}
            workers=FindObjectsOfType<Labor>();
            Array.Sort(workers,delegate(Labor a,Labor b){
                return a.GetComponent<NetworkIdentity>().netId.Value.CompareTo(b.GetComponent<NetworkIdentity>().netId.Value);
            });
            Remember();
            step=3;
            at=now+5;
        }else if(step==3){
            if(ClockConfig.Paused || !Architecte.commence)throw new Exception("Inactive match");
            if(orders==0)Snapshot("loaded");
            if(orders==(cycle==2?30:4)){
                Snapshot("played");
                Leave(now);
                return;
            }
            if(orders>0 && orders%10==0)Snapshot("moving");
            Move();
            at=Time.realtimeSinceStartup+4;
        }else if(step==4){
            if(Scene!="SceneMenu")return;
            Snapshot("returned");
            step=5;
            at=now+6;
        }else if(step==5){
            Snapshot("settled");
            if(++cycle==old.Length){
                Log("PASS");
                enabled=false;
                Application.Quit();
            }else{
                step=0;
                at=now+1;
            }
        }
    }
}
