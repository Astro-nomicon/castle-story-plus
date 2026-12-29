using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Brix.Assets;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Bricktron;
using Brix.Game.Network;
using Brix.Input;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Injected only into match-group-save/A. The probe preserves names across the
// two scenes to check membership independently of the mod's persistence code.
public sealed class MatchProbe : MonoBehaviour {
    static int digit=-1,reads;
    static KeyCode modifier;
    static bool booted;
    static void Log(string text){Debug.Log("[Groups] "+text);}
    public static bool anyKeyDown {get {if(digit<0)return false; ++reads;return true;}}
    public static bool GetKeyDown(KeyCode key){return key==KeyCode.Alpha0+digit;}
    public static bool GetKey(KeyCode key){return key==modifier;}
    static string FullPath(string path){return System.IO.Path.GetFullPath(path).Replace('\\','/').TrimEnd('/');}
    static bool IsLab(){
#if LOOPBACK
        const string lab="/build/match-loopback/A";
#elif MENU_EXIT
        const string lab="/build/match-menu-exit/A";
#elif RTS
        const string lab="/build/match-rts-exit/A";
#else
        const string lab="/build/match-group-save/A";
#endif
        return FullPath(".").EndsWith(lab,StringComparison.OrdinalIgnoreCase) &&
            String.Equals(FullPath(Application.dataPath),FullPath("Castle Story_Data"),StringComparison.OrdinalIgnoreCase) &&
            File.Exists("../match.lab") && File.ReadAllText("../match.lab").Trim()=="Plus offline benchmark" &&
            File.Exists("run.flag");
    }
    public static void Boot(){
        if(booted || !IsLab())return;
        booted=true;
        var host=new GameObject("Group persistence probe");
        DontDestroyOnLoad(host);
        host.AddComponent<MatchProbe>();
    }

    IEnumerator actions;
    bool ready,frameGroup;
    float timeout;
    string[] names=new string[6];
    Labor[] workers;
    readonly string slot="GroupProbe_"+Guid.NewGuid().ToString("N");
    void Start(){
        Application.runInBackground=true;
        timeout=Time.realtimeSinceStartup+840;
        actions=Run();
    }
    void LateUpdate(){
        try{
            if(Time.realtimeSinceStartup>timeout)throw new Exception("Test timeout in "+SceneManager.GetActiveScene().name);
            if(digit>=0 && reads!=1)throw new Exception("Update count "+reads+" on "+digit);
            digit=-1;
            if(frameGroup)FrameGroup();
            if(actions.MoveNext())return;
            Log("PASS");
#if MENU_EXIT
            enabled=false;
            typeof(GameParam).Assembly.GetType("ContainerGenericPopulator",true)
                .GetMethod("<OnItemClick>m__1",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            return;
#endif
        }catch(Exception e){Log("FAIL "+e);}
        enabled=false;
        Application.Quit();
    }
#if MENU_EXIT
    public static bool CloseHiddenWindow(System.Diagnostics.Process player){
        Log("menu teardown finished");
        Application.Quit();
        return true;
    }
#endif
    static void Press(int number,KeyCode key=KeyCode.None){
        digit=number;
        modifier=key;
        reads=0;
    }
    static string WorkerName(Labor worker){
        var nom=worker.GetComponent<Nom>();
        return nom ? nom.GetNom() : worker.gameObject.name;
    }
    void FindWorkers(bool loaded){
        var all=FindObjectsOfType<Labor>();
        if(all.Length!=100)throw new Exception("Wrong worker count "+all.Length);
        var byName=new Dictionary<string,Labor>();
        foreach(var worker in all){
            string key=WorkerName(worker);
            if(!String.IsNullOrEmpty(key))byName[key]=byName.ContainsKey(key)?null:worker;
        }
        if(!loaded){
            Vector3 center=new Vector3(599,144,435);
            Array.Sort(all,delegate(Labor a,Labor b){
                return (a.transform.position-center).sqrMagnitude.CompareTo((b.transform.position-center).sqrMagnitude);
            });
            int n=0;
            foreach(var worker in all){
                string key=WorkerName(worker);
                if(String.IsNullOrEmpty(key) || !byName[key] || !Affiliation.BelongsToMe(worker.gameObject))continue;
                names[n++]=key;
                if(n==names.Length)break;
            }
            if(n!=names.Length)throw new Exception("Too few unique worker names");
        }
        workers=new Labor[names.Length];
        string line=loaded?"restored":"original";
        for(int i=0;i<names.Length;i++){
            if(!byName.TryGetValue(names[i],out workers[i]) || !workers[i])throw new Exception("Missing worker "+names[i]);
            line+=" "+names[i]+"#"+workers[i].GetComponent<NetworkIdentity>().netId.Value;
        }
        Log(line);
    }
    void Select(params int[] indices){
        UIGameSelector.UnselectEverything(null);
        var units=new List<GameObject>();
        foreach(int i in indices)units.Add(workers[i].gameObject);
        if(units.Count!=0)UIGameSelector.Select(units);
        Expect(indices);
    }
    void Expect(params int[] indices){
        var units=new List<GameObject>();
        UIGameSelector.GetSelectedOfType(ref units,SelectionType.Unit);
        if(units.Count!=indices.Length)throw new Exception("Expected "+indices.Length+" units, selected "+units.Count);
        foreach(int i in indices)if(!units.Contains(workers[i].gameObject))throw new Exception("Missing selection "+names[i]);
    }
    void FrameGroup(){
        Vector3 center=Vector3.zero;
        for(int i=0;i<5;i++)center+=workers[i].transform.position;
        center=center/5+Vector3.up;
        var angle=Quaternion.Euler(54f,35f,0f);
        float distance=18f;
        for(int i=0;i<5;i++){
            float radius=(workers[i].transform.position-center).magnitude;
            distance=Mathf.Max(distance,radius*2.7f+2f);
        }
        CameraScript.Instance.Positionner(center-angle*Vector3.forward*distance,angle,distance);
    }
    static void CheckPanels(string stage){
        var counts=new Dictionary<string,int>();
        foreach(var item in FindObjectsOfType<Graphic>()){
            if(!item.isActiveAndEnabled || !item.canvas)continue;
            var size=item.rectTransform.rect.size;
            if(size.x<55 || size.y<55 || item.color.a<.02f)continue;
            string path=item.name;
            var t=item.transform.parent;
            while(t && t.parent){path=t.name+"/"+path;t=t.parent;}
            var image=item as Image;
            string key=path+" "+size+" "+item.color+" "+(image && image.sprite?image.sprite.name:"-");
            int n;counts.TryGetValue(key,out n);counts[key]=n+1;
        }
        foreach(var pair in counts)if(pair.Value>3)Log(stage+" panel "+pair.Value+" "+pair.Key);
    }
    static bool Capture(string stage){
        var tags=new List<string>();
        foreach(var label in FindObjectsOfType<Text>()){
            if(label.gameObject.name=="Group number" && label.isActiveAndEnabled)tags.Add(label.text);
        }
        tags.Sort();
        Log(stage+" labels "+String.Join(", ",tags.ToArray()));
        string file="groups-"+stage+".png";
        if(File.Exists(System.IO.Path.Combine(Application.dataPath,file)))throw new Exception("Existing capture "+file);
        Application.CaptureScreenshot(file);
        return tags.Count==5 && tags.Contains("0") && tags.Contains("1") && tags.Contains("5") &&
            tags.Contains("1\u00b75") && tags.IndexOf("1")!=tags.LastIndexOf("1");
    }
#if RTS
    // Test a real project reference, independent of the worker's temporary task.
    // The test plateau may be empty, so inspect it before the idle grace period.
    void CheckAssignment(bool restored){
        var target=FindObjectOfType<HarvestProject>();
        if(!target)throw new Exception("Test harvest project missing");
        var w=workers[3];
        if(!restored)Brix.UI.UIGameActor.AssignCharacterToProject(target,w);
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        var where=typeof(Labor).GetField("CSP_Post",fields).GetValue(w) as GameObject;
        int duty=(int)typeof(Labor).GetField("CSP_Duty",fields).GetValue(w);
        Log("RTS project "+(restored?"restored":"assigned")+" "+WorkerName(w)+" duty "+duty+
            " post "+(where==target.gameObject)+" member "+(w.Project==target)+" goals "+target.GoalCounts());
        if(duty!=2 || where!=target.gameObject || (!restored && w.Project!=target))
            throw new Exception("Harvest assignment did not survive");
    }
#endif
    void Save(){
        string saves=FullPath("Info/Saves");
        if(!IsLab() || !String.Equals(saves,FullPath(AssetDispensary.saves.officialPath),StringComparison.OrdinalIgnoreCase) ||
           !Directory.Exists(saves) || Directory.GetFileSystemEntries(saves).Length!=0)
            throw new Exception("Expected empty, isolated save directory");
        StatsTracker.SaveStats();
        var map=Asset_Map.CreateShellFrom(GameParam.Map,Asset_Map.MapType.Save);
        map.saveType=Asset_Map.SaveType.Manualsave;
        map.playableContext=AssetPlayableContext.Singleplayer;
        map.customName=slot;
        map.Disk_WriteAsNew(AssetAuthorType.Official);
        if(!map.Disk_Exists() || !String.Equals(FullPath(map.path),saves+"/"+slot,StringComparison.OrdinalIgnoreCase))
            throw new Exception("Missing save "+slot);
        Log("saved "+slot);
    }
    void Load(){
        AssetDispensary.saves.RefreshCache();
        foreach(var map in AssetDispensary.saves.SendSaveQuery(Asset_Map.SaveType.Manualsave,
            (AssetQueryParameters)15,AssetPlayableContext.Singleplayer)){
            if(!String.Equals(FullPath(map.path),FullPath("Info/Saves/"+slot),StringComparison.OrdinalIgnoreCase))continue;
            if(map.IsNewGame())throw new Exception("Expected a saved game");
            GameParam.Map=map;
            GameParam.Gamemode=map.GetLastPlayedGamemode();
            if(GameParam.Gamemode==null)throw new Exception("Missing saved game mode");
            GameParam.Preset=Brix.UI.Builder.Menu.BaseMapLibraryMenu.GetGamemodeDefaultPreset(map,GameParam.Gamemode,AssetPlayableContext.Singleplayer);
            if(GameParam.Preset==null)throw new Exception("Missing saved game preset");
            Log("loading "+map.customName+" mode "+GameParam.Gamemode.codename+" preset "+GameParam.Preset.codename);
            return;
        }
        throw new Exception("No matching save in refreshed library");
    }
    IEnumerator Run(){
        float at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
#if LOOPBACK || RTS
        var wire=new Loopback().Run();
        while(wire.MoveNext())yield return null;
        Log("UNet loopback OK");
#endif
        bool labelsOK=true;
        for(int pass=0;pass<2;pass++){
            ready=false;
            if(pass==0){
                GameParam.Map=AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
                GameParam.Gamemode=AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
                GameParam.Preset=AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
                    null,(AssetQueryParameters)15,(AssetPlayableContext)255);
            }else Load();
            // This copy has no launcher profile. Its missing HUD setting
            // can otherwise be clamped to 0.01 by CanvasScaler.
            if(Neo.canvasScale<=.01f) Neo.canvasScale=1f;
            GameParam.StartGame(delegate{Log("starting");});
            while(!User.LocalUser || !Architecte.commence || !FindObjectOfType<Labor>())yield return null;
            GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate{ready=true;},null);
            while(!ready)yield return null;
            Screen.SetResolution(1280,720,false);
            if(Neo.canvasScale<=.01f) Neo.canvasScale=1f;
            foreach(var scaler in FindObjectsOfType<CanvasScaler>())
                if(scaler.scaleFactor<=.01f)scaler.scaleFactor=Neo.canvasScale;
            // In-memory flags only, without modifying PlayerPrefs.
            var settings=Type.GetType("PlusSettings, CastleStoryPlus",true);
            settings.GetField("Bars").SetValue(null,pass==0);
            settings.GetField("ShowFull").SetValue(null,true);
#if RTS
            if(pass==1){
                FindWorkers(true);
                CheckAssignment(true);
                // A Lua-created beacon starts as a draft. Confirm the empty
                // order after the load so the worker may return to the crew.
                var draft=FindObjectOfType<HarvestProject>();
                draft.Commit();
                if(!draft.ReadyToAssignGoals() || draft.HasGoals())throw new Exception("Expected empty, committed harvest order");
            }
#endif
            at=Time.realtimeSinceStartup+3;
            while(Time.realtimeSinceStartup<at)yield return null;
            FindWorkers(pass==1);
#if RTS
            var flags=BindingFlags.NonPublic|BindingFlags.Static;
            var apply=typeof(RtsNetwork).GetMethod("Change",flags);
            if(pass==0){
                if(RtsMode.LocalEnabled())throw new Exception("New map inherited RTS");
                apply.Invoke(null,new object[]{1});
                apply.Invoke(null,new object[]{2});
                var cmd=User.LocalUser.GetComponent<UNetContextualCmd>();
                cmd.CallCmdBatchedContextualActionVector(new[]{workers[0].gameObject},
                    workers[0].transform.position+Vector3.right,Brix.Input.ContextualOrders.ActionType.Primary);
                cmd.CallCmdBatchedContextualActionVector(new[]{workers[0].gameObject},
                    workers[0].transform.position+Vector3.forward,(Brix.Input.ContextualOrders.ActionType)4);
            }
            Select(0,1);frameGroup=true;
            at=Time.realtimeSinceStartup+6;
            while(Time.realtimeSinceStartup<at)yield return null;
            Log("RTS pass "+pass+" mode "+RtsMode.LocalEnabled()+" range "+RtsMode.Radius(workers[0])+
                " general "+RtsMode.General(workers[0])+" / "+RtsMode.General(workers[1]));
            if(!RtsMode.LocalEnabled() || RtsMode.Radius(workers[0])!=40 ||
               RtsMode.General(workers[0]) || !RtsMode.General(workers[1]))throw new Exception("RTS roles or settings");
            int rtsLabels=0;
            foreach(var text in FindObjectsOfType<Text>())if(text.gameObject.name=="RTS assignment" && text.isActiveAndEnabled){
                Log("RTS label "+text.text);rtsLabels++;
            }
            if(rtsLabels!=2)throw new Exception("Expected two selected roles, got "+rtsLabels);
            Application.CaptureScreenshot("rts-"+pass+".png");yield return null;
            if(pass==0){
                settings.GetMethod("TogglePanel",flags).Invoke(null,null);
                settings.GetMethod("OpenOrders",flags).Invoke(null,null);
                yield return null;
                var label=(Text)settings.GetField("distanceLabel",flags).GetValue(null);
                if(!label.text.Contains("40 ") || !label.text.Contains("(20 ") ||
                   label.transform.parent.Find("Defense"))throw new Exception("Invalid faction controls");
                Log("RTS menu "+label.text);
                Application.CaptureScreenshot("rts-settings.png");yield return null;
                settings.GetMethod("TogglePanel",flags).Invoke(null,null);
            }else{
                if(!RtsMode.General(workers[3]))throw new Exception("Empty harvest project kept its worker");
                Log("RTS completed project returned worker");
                Select(0);
                Brix.UI.UIGameActor.MakeSelectionFreeAgents();yield return null;
                if(!RtsMode.General(workers[0]))throw new Exception("Idle crew did not release worker");
                apply.Invoke(null,new object[]{1});
                if(RtsMode.LocalEnabled())throw new Exception("RTS disable failed");
            }
            Select();
#endif
            if(pass==0){
                frameGroup=true;
                yield return null;
                Application.CaptureScreenshot("groups-baseline.png");
                at=Time.realtimeSinceStartup+1;
                while(Time.realtimeSinceStartup<at)yield return null;
                Select(0,1);Press(1,KeyCode.LeftControl);yield return null;
                Select(2);Press(1,KeyCode.RightShift);yield return null;
                Select(2,3);Press(5,KeyCode.RightControl);yield return null;
                Select(4);Press(0,KeyCode.LeftControl);yield return null;
            }
            // After loading, labels must appear before the first numeric key.
            Select();
            frameGroup=true;
            at=Time.realtimeSinceStartup+1.5f;
            while(Time.realtimeSinceStartup<at)yield return null;
            if(pass==1) {
                CheckPanels("early");
                Application.CaptureScreenshot("groups-early.png");
                at=Time.realtimeSinceStartup+6;
                while(Time.realtimeSinceStartup<at)yield return null;
                CheckPanels("settled");
            }
            labelsOK&=Capture(pass==0?"before":"after");
            at=Time.realtimeSinceStartup+1;
            while(Time.realtimeSinceStartup<at)yield return null;
            // Keep a second frame isolated from unrelated game overlays for
            // inspecting the two Plus canvases. Restore them before saving.
            var hidden=new List<Canvas>();
            foreach(var canvas in FindObjectsOfType<Canvas>()) {
                if(!canvas.isRootCanvas || !canvas.enabled || canvas.name=="Plus control groups" || canvas.name=="StoryHP") continue;
                Log("native canvas "+canvas.name+" "+canvas.pixelRect+" scale "+canvas.scaleFactor);
                hidden.Add(canvas);
                canvas.enabled=false;
            }
            Application.CaptureScreenshot(pass==0?"groups-with-hp.png":"groups-without-hp.png");
            yield return null;
            foreach(var canvas in hidden)if(canvas)canvas.enabled=true;
            at=Time.realtimeSinceStartup+1;
            while(Time.realtimeSinceStartup<at)yield return null;
            frameGroup=false;
            Press(1);yield return null;Expect(0,1,2);
            Press(5);yield return null;Expect(2,3);
            Press(0);yield return null;Expect(4);
            Select(5);Press(9);yield return null;Expect(5);
            Log("groups 1, 5, 0, overlap and empty 9 OK pass "+pass);
            if(pass==0){
#if RTS
                CheckAssignment(false);
#endif
                Save();
                // Later edits must not leak into the earlier snapshot.
                Select(5);Press(1,KeyCode.LeftControl);yield return null;
                Select(4);Press(9,KeyCode.LeftControl);yield return null;
                Press(1);yield return null;Expect(5);
                Press(9);yield return null;Expect(4);
                Log("post-save edits OK");
            }
            workers=null;
#if MENU_EXIT
            // Return to the menu normally on pass 0, quit from the loaded map on pass 1.
            if(pass==1)break;
#endif
            typeof(Architecte).GetMethod("LeaveGame",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(FindObjectOfType<Architecte>(),null);
            while(SceneManager.GetActiveScene().name!="SceneMenu")yield return null;
            at=Time.realtimeSinceStartup+5;
            while(Time.realtimeSinceStartup<at)yield return null;
            if(UIGameSelector.instance)throw new Exception("Selection controller survived map unload");
        }
        if(!labelsOK)throw new Exception("Unexpected group labels before or after loading");
    }
}
