using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Brix.Assets;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Network;
using Brix.Input;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

// Injected only by prepare.ps1 -Groups into an offline player. Real game
// Update, selector, network objects and camera. Each key lasts one frame.
public sealed class MatchProbe : MonoBehaviour {
    static int digit=-1,reads;
    static KeyCode modifier;
    static bool booted;
    static void Log(string text){Debug.Log("[Groups] "+text);}
    public static bool anyKeyDown {get {if(digit<0)return false; ++reads;return true;}}
    public static bool GetKeyDown(KeyCode key){return key==KeyCode.Alpha0+digit;}
    public static bool GetKey(KeyCode key){return key==modifier;}
    public static void Boot(){
        if(booted || !File.Exists("../match.lab") || !File.Exists("run.flag"))return;
        booted=true;
        var host=new GameObject("Control group probe");
        DontDestroyOnLoad(host);
        host.AddComponent<MatchProbe>();
    }

    IEnumerator actions;
    bool ready;
    float timeout;
    Labor[] workers;
    void Start(){
        Application.runInBackground=true;
        timeout=Time.realtimeSinceStartup+480;
        actions=Run();
    }
    void LateUpdate(){
        try{
            if(Time.realtimeSinceStartup>timeout)throw new Exception("Test timeout");
            if(digit>=0 && reads!=1)throw new Exception("Update count "+reads+" on "+digit);
            digit=-1;
            if(actions.MoveNext())return;
            Log("PASS");
        }catch(Exception e){Log("FAIL "+e);}
        enabled=false;
        Application.Quit();
    }
    static void Press(int number,KeyCode key=KeyCode.None){
        digit=number;
        modifier=key;
        reads=0;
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
        if(units.Count!=indices.Length)throw new Exception("Wanted "+indices.Length+", selected "+units.Count);
        foreach(int i in indices)if(!units.Contains(workers[i].gameObject))throw new Exception("Missing "+i);
    }
    IEnumerator Run(){
        float at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        GameParam.Map=AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
        GameParam.Gamemode=AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
        GameParam.Preset=AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
            null,(AssetQueryParameters)15,(AssetPlayableContext)255);
        GameParam.StartGame(delegate{Log("starting");});
        while(!User.LocalUser || !Architecte.commence || !FindObjectOfType<Labor>())yield return null;
        GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate{ready=true;},null);
        while(!ready)yield return null;
        at=Time.realtimeSinceStartup+3;
        while(Time.realtimeSinceStartup<at)yield return null;
        var rig=CameraScript.Instance;
        workers=FindObjectsOfType<Labor>();
        Array.Sort(workers,delegate(Labor a,Labor b){
            return a.GetComponent<NetworkIdentity>().netId.Value.CompareTo(b.GetComponent<NetworkIdentity>().netId.Value);
        });
        Log("workers "+workers.Length+" mode "+InputModeController.GetCurrentMode()+" default "+InputModeController.DefaultMode+
            " chat "+ControlContext.ContextIsActive("Chat")+" menu "+ControlContext.ContextIsActive("Menu")+" camera "+rig);
        if(workers.Length!=100)throw new Exception("Wrong map");
        Select(51);
        Press(0); yield return null;
        Expect(51);
        for(int i=0;i<10;i++){
            Select(i);
            Press(i,i%2==0?KeyCode.LeftControl:KeyCode.RightControl);yield return null;
            Expect(i);
        }
        for(int i=0;i<10;i++){
            Select();
            Press(i,KeyCode.LeftControl);yield return null;
            Press(i);yield return null;
            Expect(i);
        }
        Log("all ten slots and empty slot OK");
        Select(0,5,50);
        Press(0,KeyCode.LeftShift);yield return null;
        Press(0,KeyCode.RightShift);yield return null;
        Expect(0,5,50);
        Select(99);
        Press(0);yield return null;
        Expect(0,5,50);
        Press(5);yield return null;
        Expect(5);
        Select(10,99);
        Press(0,KeyCode.RightControl);yield return null;
        Select(55);
        Press(0,KeyCode.LeftAlt);yield return null;
        Expect(55);
        ControlContext.SetContext("Chat",true);
        Press(0);yield return null;
        Expect(55);
        ControlContext.SetContext("Chat",false);
        ControlContext.SetContext("Menu",true);
        Press(0,KeyCode.LeftControl);yield return null;
        ControlContext.SetContext("Menu",false);
        Press(0);yield return null;
        Expect(10,99);
        Log("append, duplicate, overlap, replace, Alt, chat, menu OK");
        var all=new int[100];for(int i=0;i<100;i++)all[i]=i;
        Select(all);Press(8,KeyCode.LeftControl);yield return null;
        Select();Press(8);yield return null;
        Expect(all);
        Log("100 selected OK");
        int selectedEvents=0;
        UIGameSelector.AddOnSelectedListener(SelectionType.Unit,delegate(UISelectable u){selectedEvents++;},null);
        Vector3 center=(workers[10].transform.position+workers[99].transform.position)*.5f;
        rig.LookAt(center+Vector3.right*24);
        Press(0);yield return null;
        Expect(10,99);
        if(Vector3.Distance(CameraScript.Target,center)<12)throw new Exception("Camera moved on first tap");
        at=Time.realtimeSinceStartup+.48f;
        while(Time.realtimeSinceStartup<at)yield return null;
        Press(0);yield return null;
        if(Vector3.Distance(CameraScript.Target,center)<12)throw new Exception("Slow tap moved camera");
        float distance=rig.Distance;
        var rotation=rig.transform.rotation;
        if(selectedEvents<2)throw new Exception("Missing selection events");
        selectedEvents=0;
        yield return null;
        Press(0);yield return null;
        Expect(10,99);
        center=(workers[10].transform.position+workers[99].transform.position)*.5f;
        Log("camera target "+CameraScript.Target+" group "+center+" zoom "+distance+" -> "+rig.Distance+" reselections "+selectedEvents);
        if(selectedEvents!=0)throw new Exception("Duplicate selection on double tap");
        if(Vector3.Distance(CameraScript.Target,center)>1.5f || Quaternion.Angle(rotation,rig.transform.rotation)>1 ||
           Mathf.Abs(rig.Distance-distance)>.5f)throw new Exception("Camera focus");
        workers=null;
        rig=null;
        typeof(Architecte).GetMethod("LeaveGame",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(FindObjectOfType<Architecte>(),null);
        while(SceneManager.GetActiveScene().name!="SceneMenu")yield return null;
        if(UIGameSelector.instance)throw new Exception("Selection controller survived map unload");
        Log("selector unloaded");
        at=Time.realtimeSinceStartup+5;
        while(Time.realtimeSinceStartup<at)yield return null;
    }
}
