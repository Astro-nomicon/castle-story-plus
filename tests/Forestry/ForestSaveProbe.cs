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
using Brix.Game.Rules;
using Brix.Legacy;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

// Test-only assembly. Use the actual save menu's disk contract, unload and
// reopen through the library. Do not invoke the mod's save handlers directly.
public sealed class ForestSaveProbe : MonoBehaviour
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static bool booted;
    readonly string slot="ForestProbe_"+Guid.NewGuid().ToString("N");
    readonly XYZ[] sites=new XYZ[6];
    readonly double[] saved=new double[4];
    readonly int[] treeData=new int[5];
    bool ready;
    IEnumerator steps;
    float deadline;

    static string Full(string path){return System.IO.Path.GetFullPath(path).Replace('\\','/').TrimEnd('/');}
    static bool Lab(){
        return Full(".").EndsWith("/build/forest-save-lab/player",StringComparison.OrdinalIgnoreCase) &&
            String.Equals(Full(Application.dataPath),Full("Castle Story_Data"),StringComparison.OrdinalIgnoreCase) &&
            File.Exists("forest.lab") && File.ReadAllText("forest.lab").Trim()=="Plus offline forest test" &&
            File.Exists("trial.txt");
    }
    public static void Boot(){
        if(booted || !Lab())return;
        booted=true;
        var host=new GameObject("Forest save probe");
        DontDestroyOnLoad(host);
        host.AddComponent<ForestSaveProbe>();
    }
    static void Log(string message){Debug.Log("[Forestry] "+message);}
    static void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    void Start(){
        Application.runInBackground=true;
        deadline=Time.realtimeSinceStartup+510;
        steps=Run();
    }
    void LateUpdate(){
        try{
            Require(Time.realtimeSinceStartup<deadline,"Timeout in "+SceneManager.GetActiveScene().name);
            if(steps.MoveNext())return;
            Log("PASS");
        }catch(Exception e){Log("FAIL "+e);}
        enabled=false;
        Application.Quit();
    }

    void Save(){
        var path=Full("Info/Saves");
        Require(Lab() && String.Equals(path,Full(AssetDispensary.saves.officialPath),StringComparison.OrdinalIgnoreCase) &&
            Directory.GetFileSystemEntries(path).Length==0,"Expected isolated empty save folder");
        StatsTracker.SaveStats();
        var map=Asset_Map.CreateShellFrom(GameParam.Map,Asset_Map.MapType.Save);
        map.saveType=Asset_Map.SaveType.Manualsave;
        map.playableContext=AssetPlayableContext.Singleplayer;
        map.customName=slot;
        map.Disk_WriteAsNew(AssetAuthorType.Official);
        Require(map.Disk_Exists() && String.Equals(Full(map.path),path+"/"+slot,StringComparison.OrdinalIgnoreCase),"Wrong save path");
        Log("saved "+slot);
    }
    void Load(){
        AssetDispensary.saves.RefreshCache();
        foreach(var map in AssetDispensary.saves.SendSaveQuery(Asset_Map.SaveType.Manualsave,
            (AssetQueryParameters)15,AssetPlayableContext.Singleplayer)){
            if(!String.Equals(Full(map.path),Full("Info/Saves/"+slot),StringComparison.OrdinalIgnoreCase))continue;
            Require(!map.IsNewGame(),"Missing save data");
            GameParam.Map=map;
            GameParam.Gamemode=map.GetLastPlayedGamemode();
            GameParam.Preset=Brix.UI.Builder.Menu.BaseMapLibraryMenu.GetGamemodeDefaultPreset(map,GameParam.Gamemode,AssetPlayableContext.Singleplayer);
            Log("loading "+slot);
            return;
        }
        throw new Exception("Save not found in library");
    }

    static IDictionary Plants(out double now){
        var hosts=TreeRegistry.Instance.GetComponents<ForestGrowth>();
        Require(hosts.Length==1,"Expected one growth manager, found "+hosts.Length);
        now=(double)typeof(ForestGrowth).GetField("hours",Hidden).GetValue(hosts[0]);
        return (IDictionary)typeof(ForestGrowth).GetField("growing",Hidden).GetValue(hosts[0]);
    }
    static double Age(IDictionary plants,XYZ p,double now){
        object entry=plants[p];
        Require(entry!=null,"Missing planting "+p);
        double birth=(double)entry.GetType().GetField("born").GetValue(entry);
        return double.IsNaN(birth)?0:now-birth;
    }
    static void Sow(XYZ p){
        bool stump;
        Require(ForestGrowth.TrySow(p,out stump) && !stump,"Sowing failed at "+p);
    }
    static ForestZone Order(){
        var order=Array.Find(FindObjectsOfType<HarvestProject>(),ForestOrders.IsForest);
        Require(order && order.Balise && !ForestOrders.Continuous(order),"Missing one-shot order");
        var zone=order.GetComponent<ForestZone>();
        Require(zone && zone.Order==order,"Missing restored planner");
        return zone;
    }
    static HashSet<XYZ> Sites(ForestZone zone,string field){
        return (HashSet<XYZ>)typeof(ForestZone).GetField(field,Hidden).GetValue(zone);
    }
    void Check(bool loaded){
        double now;
        var plants=Plants(out now);
        var trees=TreeRegistry.Instance;
        int[] stages={5,4,2,0};
        Log((loaded?"restored":"original")+" count="+plants.Count+" ordinary tree="+trees.GetTree(sites[4]));
        Require(plants.Count==4,"Incorrect number of plantings");
        for(int i=0;i<4;i++){
            XYZ p=sites[i];
            double age=Age(plants,p,now);
            int stage=(int)plants[p].GetType().GetField("stage").GetValue(plants[p]);
            int data=trees.GetTree(p);
            Log("site "+p+" stage="+stage+" age="+age+" data="+data);
            Require(stage==stages[i] && (int)(age/3)==stage,"Wrong growth stage");
            Require(ForestGrowth.IsYoung(p) && !ForestTree.CanPlant(p,true),"Planting lost its reservation");
            if(!loaded){saved[i]=age;treeData[i]=data;}
            // A few normal frames may elapse between loading and LevelReady.
            Require(Math.Abs(age-saved[i])<.25 && treeData[i]==data,"Changed age or native size at "+p);
            Require(i<2 ? data!=0 && (data>>4)==(i==0?4:0) && !TerrainRules.Main.CanCutTreesAt(p.ToVector3()) : data==0,
                "Incorrect native tree or cut protection at "+p);
        }
        Require(!ForestGrowth.IsYoung(sites[4]) && trees.GetTree(sites[4])==treeData[4] &&
            TerrainRules.Main.CanCutTreesAt(sites[4].ToVector3()),"Ordinary tree changed");
        Require(!ForestGrowth.IsYoung(sites[5]) && !trees.HasTree(sites[5]),"Post-save seed leaked into snapshot");
        var zone=Order();
        Require(Sites(zone,"completed").SetEquals(new[]{sites[0]}) &&
            Sites(zone,"reclaimed").SetEquals(new[]{sites[1]}),"Lost order progress");
        Log("one-shot order and reclaimed site OK");
    }

    IEnumerator Seed(){
        int found=0;
        for(int z=427;z<=432 && found<sites.Length;z+=2)for(int x=595;x<=605 && found<sites.Length;x+=2){
            var p=new XYZ(x,144,z);
            if(ForestTree.CanPlant(p) && !ForestTree.IsStump(p))sites[found++]=p;
        }
        Require(found==sites.Length,"Too few open planting sites");
        // Keep this order active without assigning idle workers during the
        // age test. Also retain a cleared stump location off the layout.
        typeof(RtsNetwork).GetMethod("Change",BindingFlags.NonPublic|BindingFlags.Static)
            .Invoke(null,new object[]{1});
        yield return null;
        var cmd=User.LocalUser.GetComponent<UNetGroupe>();
        cmd.CallCmdSpawnHarvestProject(sites[0].ToVector3(),Quaternion.identity,true,32);
        var until=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<until)yield return null;
        var zone=Order();
        var order=zone.Order;
        order.Balise.radius=5;
        if(!order.ReadyToAssignGoals())cmd.CallCmdCommit(order.gameObject);
        until=Time.realtimeSinceStartup+5;
        while(!order.ReadyToAssignGoals() && Time.realtimeSinceStartup<until)yield return null;
        Require(RtsMode.LocalEnabled() && order.ReadyToAssignGoals(),"No confirmed order");
        Sites(zone,"reclaimed").Add(sites[1]);
        zone.Fill(order.Balise,new HashSet<XYZ>());
        var sky=Journee.instance;
        float speed=sky.sunSpeed,span=sky.Longueur;
        sky.Pause=false;sky.Longueur=16;sky.sunSpeed=1;
        var trees=TreeRegistry.Instance;
        Require(trees.Add(sites[4]),"Native control tree failed");
        treeData[4]=trees.GetTree(sites[4]);
        // Offsets keep all ages well away from three-hour boundaries.
        zone.Sow(sites[0]);
        Require(ForestGrowth.IsYoung(sites[0]),"Cannot plant in one-shot order");
        double now;
        var offsets=new[]{3.25,9.375,15.5,16.625};
        float timeout=Time.realtimeSinceStartup+45;
        for(int i=0;i<offsets.Length;i++){
            do{
                Require(Time.realtimeSinceStartup<timeout,"Stalled before planting offset "+offsets[i]);
                yield return null;
            }while(Age(Plants(out now),sites[0],now)<offsets[i]);
            if(i+1<offsets.Length)Sow(sites[i+1]);
        }
        sky.sunSpeed=speed;sky.Longueur=span;
        yield return null;
        yield return null;
        Check(false);
        Save();
        Require(trees.Remove(sites[0]),"Cannot edit young tree after save");
        Sow(sites[5]);
        yield return null;
        Require(!ForestGrowth.IsYoung(sites[0]) && ForestGrowth.IsYoung(sites[5]),"Post-save edit failed");
    }
    IEnumerator Resume(){
        Check(true);
        var sky=Journee.instance;
        sky.Pause=false;sky.Longueur=16;sky.sunSpeed=1;
        double elapsed=0,previous=sky.Heure;
        int mature=0;
        float timeout=Time.realtimeSinceStartup+60;
        while(mature<4 && elapsed<26){
            Require(Time.realtimeSinceStartup<timeout,"Stalled after reload at "+elapsed+" hours");
            yield return null;
            double step=sky.Heure-previous;
            elapsed+=step<0 ? step+24 : step;
            previous=sky.Heure;
            for(int i=mature;i<4;i++){
                if(ForestGrowth.IsYoung(sites[i]))continue;
                Log("mature "+sites[i]+" age="+(saved[i]+elapsed));
                Require(i==mature && Math.Abs(saved[i]+elapsed-24)<.75,"Age reset or maturity out of order");
                int data=TreeRegistry.Instance.GetTree(sites[i]);
                Require((data>>4)==15 && TerrainRules.Main.CanCutTreesAt(sites[i].ToVector3()),"Cannot harvest");
                if(i<2)Require((data&15)==(treeData[i]&15),"Tree variant changed");
                mature++;
            }
        }
        double now;
        Require(mature==4 && Plants(out now).Count==0 && TreeRegistry.Instance.GetTree(sites[4])==treeData[4],
            "Residual planting records or changed ordinary tree");
    }
    IEnumerator Run(){
        float at=Time.realtimeSinceStartup+2;
        while(Time.realtimeSinceStartup<at)yield return null;
        var wire=new ForestLoopback().Run();
        while(wire.MoveNext())yield return null;
        for(int pass=0;pass<2;pass++){
            ready=false;
            if(pass==0){
                GameParam.Map=AssetDispensary.maps.SendCodenameQuery("PlateauMont-Royal_34885478-77e1-4597-ac79-de48e3f5f9a1");
                GameParam.Gamemode=AssetDispensary.gamemodes.SendCodenameQuery("sandbox");
                GameParam.Preset=AssetDispensary.presets.SendCodenameQuery("sandbox_default_31f05863-96bf-4cdd-b21d-186415bb4794",
                    null,(AssetQueryParameters)15,(AssetPlayableContext)255);
            }else Load();
            if(Neo.canvasScale<=.01f)Neo.canvasScale=1f;
            GameParam.StartGame(delegate{Log("starting pass "+pass);});
            while(!User.LocalUser || !Architecte.commence || !FindObjectOfType<Labor>())yield return null;
            GameSignals.LateConnectOnce(GameSignals.LevelReady,delegate{ready=true;},null);
            while(!ready)yield return null;
            at=Time.realtimeSinceStartup+2;
            while(Time.realtimeSinceStartup<at)yield return null;
            Require(NetworkServer.active && !Neo.IsMultiplayer,"Expected offline host");
            var phase=pass==0 ? Seed() : Resume();
            while(phase.MoveNext())yield return null;
            typeof(Architecte).GetMethod("LeaveGame",Hidden).Invoke(FindObjectOfType<Architecte>(),null);
            while(SceneManager.GetActiveScene().name!="SceneMenu")yield return null;
            at=Time.realtimeSinceStartup+4;
            while(Time.realtimeSinceStartup<at)yield return null;
            Require(ReferenceEquals(typeof(ForestGrowth).GetField("current",BindingFlags.Static|BindingFlags.NonPublic)
                .GetValue(null),null),"Map growth state survived unload");
            Log("released pass "+pass);
        }
    }
}
