using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Path=System.IO.Path;
using System.Reflection;
using Brix.Assets;
using Brix.Engine;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Network;
using Brix.Input;
using Brix.Legacy;
using Brix.UI;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Isolated player only. Feed both hotkey handlers without touching desktop input.
public sealed class PingProbe:MonoBehaviour
{
    const BindingFlags Hidden=BindingFlags.Static|BindingFlags.NonPublic;
    static bool booted,ready;
    IEnumerator steps;
    float deadline;
    string folder;

    public static void Boot()
    {
        if(booted || !Path.GetFullPath(".").Replace('\\','/').TrimEnd('/').EndsWith("/build/ping-lab/player") ||
           !File.Exists("forest.lab") || File.ReadAllText("forest.lab").Trim()!="Plus offline forest test" ||
           !File.Exists("trial.txt"))return;
        booted=true;
        var host=new GameObject("Local ping check");
        DontDestroyOnLoad(host);
        host.AddComponent<PingProbe>();
    }

    static void Check(bool success,string reason){if(!success)throw new Exception(reason);}
    static void Log(string message){Debug.Log("[Pings] "+message);}
    void Start()
    {
        Application.runInBackground=true;
        folder=Path.GetFullPath(File.ReadAllText("trial.txt").Trim());
        deadline=Time.realtimeSinceStartup+490;
        steps=Run();
    }
    void LateUpdate()
    {
        try{
            Check(Time.realtimeSinceStartup<deadline,"Timeout");
            if(steps.MoveNext())return;
            Log("PASS");
        }catch(Exception e){Log("FAIL "+e);}
        enabled=false;
        Application.Quit();
    }

    static KeyCode pressed,held;
    public static bool anyKeyDown {get{return pressed!=KeyCode.None;}}
    public static bool GetKeyDown(KeyCode key){return pressed==key;}
    public static bool GetKey(KeyCode key){return held==key;}
    public static Vector3 mousePosition {get;private set;}
    static void Press(KeyCode key,KeyCode modifier=KeyCode.None)
    {
        pressed=key;
        held=modifier;
        try{MapPings.Tick();BricktronGroups.Tick();}
        finally{pressed=held=KeyCode.None;}
    }
    static void Mark(Vector2 cursor)
    {
        mousePosition=cursor;
        Press(KeyCode.LeftBracket);
    }
    static void CheckSelection()
    {
        var units=new List<GameObject>();
        foreach(var worker in FindObjectsOfType<Labor>())
            if(Affiliation.BelongsToMe(worker.gameObject) && UIGameSelector.IsSelectable(worker.gameObject))
                units.Add(worker.gameObject);
        Check(units.Count>=3,"Expected multiple workers");
        UIGameSelector.UnselectEverything(null);
        UIGameSelector.Select(units[0]);
        var target=CameraScript.Target;
        Press(KeyCode.Alpha2,KeyCode.LeftControl);
        var selected=new List<GameObject>();
        foreach(var context in new[]{"Menu","Chat"}){
            ControlContext.SetContext(context,true);
            try{Press(KeyCode.F2);Mark(mousePosition);}
            finally{ControlContext.SetContext(context,false);}
        }
        Press(KeyCode.F2,KeyCode.LeftAlt);
        Press(KeyCode.F2,KeyCode.LeftControl);
        Press(KeyCode.F2,KeyCode.LeftShift);
        UIGameSelector.GetSelectedOfType(ref selected,SelectionType.Unit);
        Check(selected.Count==1 && selected[0]==units[0],"Modifier, chat or menu");
        Press(KeyCode.F2);
        selected.Clear();
        UIGameSelector.GetSelectedOfType(ref selected,SelectionType.Unit);
        Check(selected.Count==units.Count,"F2 selected "+selected.Count+" of "+units.Count);
        foreach(var unit in units)Check(selected.Contains(unit),"Missing worker");
        Press(KeyCode.F2);
        Check(CameraScript.Target==target,"F2 moved camera");
        Press(KeyCode.Alpha2);
        selected.Clear();
        UIGameSelector.GetSelectedOfType(ref selected,SelectionType.Unit);
        Check(selected.Count==1 && selected[0]==units[0],"F2 changed group 2");
        UIGameSelector.UnselectEverything(null);
        Log("F2 selected "+units.Count+" workers, camera, group 2, modifiers, chat and menu OK");
    }
    static PingIcon At(string id)
    {
        var go=GameObject.Find(id);
        Check(go,"Missing "+id);
        var icon=go.GetComponent<PingIcon>();
        Check(!icon.raycastTarget,"Icon blocks click");
        return icon;
    }

    IEnumerator Run()
    {
        float at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        var wire=new PingLoopback().Run();
        while(wire.MoveNext())yield return null;
        GameParam.Map=AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
        GameParam.Gamemode=AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
        GameParam.Preset=AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
            null,(AssetQueryParameters)15,(AssetPlayableContext)255);
        if(Neo.canvasScale<=.01f)Neo.canvasScale=1f;
        GameParam.StartGame(delegate{Log("starting sandbox");});
        while(!User.LocalUser || !Architecte.commence || !FindObjectOfType<Labor>())yield return null;
        GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate{ready=true;},null);
        while(!ready)yield return null;
        if(Neo.canvasScale<=.01f)Neo.canvasScale=1f;
        foreach(var scaler in FindObjectsOfType<CanvasScaler>())
            if(scaler.scaleFactor<=.01f)scaler.scaleFactor=Neo.canvasScale;
        at=Time.realtimeSinceStartup+4;
        while(Time.realtimeSinceStartup<at)yield return null;
        var map=FindObjectOfType<MiniMap>();
        Check(map,"No mini-map");
        var rt=map.GetComponent<RectTransform>();
        var canvas=map.mapImage.canvas;
        var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
        Log("mode="+InputModeController.GetCurrentMode()+" map="+rt.rect+" bounds="+map.mapBounds+
            " target="+CameraScript.Target+" locked="+Picking.Instance.UILocked+" ready="+User.LocalUser.LevelReady);
        var cursor=new Vector2(Screen.width*.60f,Screen.height*.54f);
        mousePosition=cursor;
        Press(KeyCode.F3);
        Press(KeyCode.P);
        CheckSelection();
        Check(!FindObjectOfType<MapPings>(),"Unexpected ping before left bracket");
        var args=new object[]{cursor,null};
        Log("pick="+typeof(MapPings).GetMethod("TryPick",Hidden).Invoke(null,args)+" point="+args[1]+
            " menu="+ControlContext.ContextIsActive("Menu")+" chat="+ControlContext.ContextIsActive("Chat"));
        Vector3 hit=(Vector3)args[1];
        var view=Camera.main;
        RaycastHit terrain;
        Check(Physics.Raycast(view.ScreenPointToRay(cursor),out terrain,view.farClipPlane,
            1<<(int)UnityLayer.Terrain,QueryTriggerInteraction.Ignore) &&
            Vector3.Distance(terrain.point,hit)<.1f,"Point above the field near the crystal");
        Check(Vector2.Distance(view.WorldToScreenPoint(hit),cursor)<1,"Incorrect world ray");
        Mark(cursor);
        Mark(cursor+Vector2.right*150);
        at=Time.realtimeSinceStartup+1.15f;
        while(Time.realtimeSinceStartup<at)yield return null;
        Application.CaptureScreenshot(Path.Combine(folder,"world.png"));
        yield return null;
        yield return null;
        var large=At("Map ping");
        var small=At("Mini ping");
        Check(FindObjectsOfType<PingIcon>().Length==2,"Throttle or duplicate");
        // The camera is still easing to the spawn location after loading.
        Check(Vector2.Distance(large.rectTransform.anchoredPosition,view.WorldToScreenPoint(hit))<2,
            "Position "+large.rectTransform.anchoredPosition+" projected="+view.WorldToScreenPoint(hit));
        var caption=large.GetComponentInChildren<Text>();
        Check(caption && !caption.supportRichText && !caption.raycastTarget && caption.text.Length>0,"Caption");
        var center=RectTransformUtility.WorldToScreenPoint(camera,small.rectTransform.position);
        var off=hit-map.mapBounds.center;
        var projected=rt.TransformPoint(new Vector3(rt.rect.width*off.x/map.mapBounds.size.x,
            rt.rect.height*off.z/map.mapBounds.size.z,0));
        Check(Vector2.Distance(center,RectTransformUtility.WorldToScreenPoint(camera,projected))<1,"World to mini-map");
        Log("world="+large.rectTransform.anchoredPosition+" mini="+center+" player label OK");
        var pixel=RectTransformUtility.WorldToScreenPoint(camera,rt.TransformPoint(
            new Vector3(rt.rect.width*.16f,-rt.rect.height*.18f,0)));
        var target=CameraScript.Target;
        Mark(pixel);
        at=Time.realtimeSinceStartup+.45f;
        while(Time.realtimeSinceStartup<at)yield return null;
        Application.CaptureScreenshot(Path.Combine(folder,"both.png"));
        yield return null;
        yield return null;
        bool found=false;
        foreach(var icon in FindObjectsOfType<PingIcon>()){
            if(icon==small || icon.name!="Mini ping")continue;
            var actual=RectTransformUtility.WorldToScreenPoint(camera,icon.rectTransform.position);
            Log("mini-map request="+pixel+" displayed="+actual);
            found=Vector2.Distance(actual,pixel)<3;
        }
        Check(found,"Mini-map position");
        Check(Vector3.Distance(target,CameraScript.Target)<.2f,"Camera moved to "+CameraScript.Target);
        at=Time.realtimeSinceStartup+7.5f;
        while(Time.realtimeSinceStartup<at)yield return null;
        Check(FindObjectsOfType<PingIcon>().Length==0,"Marker failed to expire");
        Log("expiry OK");
        Mark(cursor);
        yield return null;
        yield return null;
        Check(At("Map ping") && Resources.FindObjectsOfTypeAll<PingIcon>().Length==4,"Pool did not reuse icons");
        PingAudience.Check();
        typeof(Architecte).GetMethod("LeaveGame",BindingFlags.NonPublic|BindingFlags.Instance)
            .Invoke(FindObjectOfType<Architecte>(),null);
        while(SceneManager.GetActiveScene().name!="SceneMenu")yield return null;
        at=Time.realtimeSinceStartup+4;
        while(Time.realtimeSinceStartup<at)yield return null;
        Check(!FindObjectOfType<MapPings>() && !GameObject.Find("Plus pings"),"Lingering scene state");
        Log("unload OK");
    }
}
