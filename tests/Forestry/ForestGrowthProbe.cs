using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Brix.Engine;
using Brix.Game.Rules;
using Brix.Legacy;
using UnityEngine;

public sealed partial class ForestProbe
{
    float cameraDistance=20,focusHeight=4;
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int PlantedStage(XYZ p,out double age)
    {
        var host=TreeRegistry.Instance.GetComponent<ForestGrowth>();
        var roots=(IDictionary)typeof(ForestGrowth).GetField("growing",Hidden).GetValue(host);
        object entry=roots[p];
        if(entry==null){
            age=0;
            return (TreeRegistry.Instance.GetTree(p)>>4)==15 ? 8 : -1;
        }
        age=(double)typeof(ForestGrowth).GetField("hours",Hidden).GetValue(host)-
            (double)entry.GetType().GetField("born").GetValue(entry);
        if(double.IsNaN(age))age=0;
        return (int)entry.GetType().GetField("stage").GetValue(entry);
    }

    // Keep daylight for the gallery. The map clock also runs with actual
    // sun movement when the workers replant below. No growth calls here.
    IEnumerator GrowthCycle()
    {
        var sky=Journee.instance;
        var trees=TreeRegistry.Instance;
        float speed=sky.sunSpeed,span=sky.Longueur,display=sky.Heure;
        bool fixedSky=sky.Pause,uproot;
        Log("sky start="+display+" span="+span+" speed="+speed+" fixed="+fixedSky);
        float day=(float)typeof(Journee).GetField("dayLengthFactor",Hidden).GetValue(sky);
        float night=(float)typeof(Journee).GetField("nightLengthFactor",Hidden).GetValue(sky);
        double seconds=0;
        const int samples=2400;
        for(int i=0;i<samples;i++){
            float hour=(i+.5f)*24/samples;
            seconds+=span*sky.Curve.Evaluate(hour/24f)*(hour>5 && hour<19 ? day : night)/(samples*speed*speed);
        }
        Log("daylight="+day+" night="+night+" seconds for 24h at 1x="+Math.Round(seconds,2));
        sky.Heure=12;
        sky.Pause=true;
        sky.sunSpeed=1;
        // Keep enough real frames per three-hour interval for the collider
        // and path graph to refresh before capturing each stage.
        sky.Longueur=32;
        cameraDistance=8;focusHeight=1;
        yield return null;
        Require(ForestGrowth.TrySow(root,out uproot) && !uproot,"Seed failed");
        Require(!ForestGrowth.TrySow(root,out uproot) && !ForestTree.CanPlant(root,true),"Duplicate seed");
        yield return null;
        yield return null;
        ClockConfig.Paused=true;
        yield return null;
        yield return null;
        double prior=0,age;
        Require(ClockConfig.Paused && PlantedStage(root,out prior)==0,"Cannot pause seed");
        float until=Time.realtimeSinceStartup+.65f;
        while(Time.realtimeSinceStartup<until)yield return null;
        PlantedStage(root,out age);
        Require(age==prior,"Age changed while paused");
        ClockConfig.Paused=false;
        Log("growth pause OK");
        yield return null;
        int variant=-1;
        int[] sizes={-1,-1,-1,-1,0,4,8,12,15};
        var trial=new HashSet<XYZ>();
        double lastAge=0;
        for(int i=0;i<9;i++){
            int boundary=i*3;
            float timeout=Time.realtimeSinceStartup+16;
            int stage;
            while((stage=PlantedStage(root,out age))<i && Time.realtimeSinceStartup<timeout){
                Require(stage==i-1 && age<boundary+.001,"Missed step "+i+" at "+age+" stage "+stage);
                lastAge=age;
                yield return null;
            }
            Log("age step="+stage+" previous="+lastAge+" data="+trees.GetTree(root)+" sky="+sky.Heure);
            Require(stage==i && (i==8 || (age>=boundary && age<boundary+.5)),"Unexpected stage "+i);
            Require(i==0 || (lastAge<boundary && lastAge>boundary-.5),"Stage transition too early "+i);
            Require(ForestGrowth.IsYoung(root)==(i<8),"Wrong harvesting protection");
            Require(ForestGuard.YoungAt(root.ToVector3())==(i<8),"Wrong direct cut protection");
            if(i>=4)Require(TerrainRules.Main.CanCutTreesAt(root.ToVector3())==(i==8),"Wrong cut rule "+i);
            trial.Clear();
            trial.Add(root);trial.Add(root+XYZ.right);
            ForestGuard.Filter(trial);
            Require(trial.Contains(root+XYZ.right) && trial.Contains(root)==(i==8),"Wrong area cut protection");
            if(i>=2){cameraDistance=17;focusHeight=3.5f;}
            if(i<4){
                Require(!trees.HasTree(root),"Trunk spawned too early");
                RouteProbe.Check(root,false);
            }else{
                if(i==4)variant=trees.GetTree(root)&15;
                Require(variant>0 && trees.GetTree(root)==((sizes[i]<<4)|variant),"Wrong native appearance");
                timeout=Time.realtimeSinceStartup+2;
                while((!RouteProbe.Ready(root,true) || !Region(root).TreePositions.Contains(root)) &&
                    Time.realtimeSinceStartup<timeout)yield return null;
                RouteProbe.Check(root,true);
            }
            until=Time.realtimeSinceStartup+.32f;
            while(Time.realtimeSinceStartup<until)yield return null;
            if(i>=4)Height(root,trees.GetTree(root));
            Capture("growth-"+boundary);
            yield return null;
            yield return null;
        }
        Require(sky.Heure==12,"Growth changed fixed sunlight");
        Require(trees.Remove(root),"Mature tree did not release");
        cameraDistance=20;focusHeight=4;
        sky.Pause=false;
        sky.Heure=23.95f;
        sky.Longueur=18;
        sky.sunSpeed=2;
        yield return null;
        Require(ForestGrowth.TrySow(root,out uproot),"Cannot sow after cut");
        until=Time.realtimeSinceStartup+12;
        while(!trees.HasTree(root) && Time.realtimeSinceStartup<until)yield return null;
        Require(trees.HasTree(root) && ForestGrowth.IsYoung(root),"Missing young native tree");
        Require(trees.Remove(root) && !ForestGrowth.IsYoung(root),"Removed tree still protected");
        Require(trees.Add(root),"Cannot replace removed tree");
        var replacement=trees.GetTree(root);
        until=Time.realtimeSinceStartup+6;
        while(Time.realtimeSinceStartup<until)yield return null;
        Require(trees.GetTree(root)==replacement && !ForestGrowth.IsYoung(root),"Growth leaked to replacement");
        trees.Remove(root);
        sky.Pause=fixedSky;sky.Heure=display;sky.sunSpeed=speed;sky.Longueur=span;
        until=Time.realtimeSinceStartup+4;
        while(!RouteProbe.Ready(root,false) && Time.realtimeSinceStartup<until)yield return null;
        RouteProbe.Check(root,false);
        Log("all 9 stages, harvesting guards and replacement OK");
    }

    IEnumerator MatureInDaylight(XYZ p)
    {
        var sky=Journee.instance;
        float speed=sky.sunSpeed,span=sky.Longueur;
        bool fixedSky=sky.Pause;
        sky.Pause=false;
        sky.Longueur=20;sky.sunSpeed=2;
        float deadline=Time.realtimeSinceStartup+17;
        double elapsed=0,previous=sky.Heure,startAge,matureAt=0;
        int start=PlantedStage(p,out startAge);
        Require(start>=0 && start<4,"Expected seed or seedling "+p);
        while(Time.realtimeSinceStartup<deadline){
            yield return null;
            double change=sky.Heure-previous;
            elapsed+=change<0?change+24:change;
            previous=sky.Heure;
            if(!ForestGrowth.IsYoung(p)){
                Require(startAge+elapsed>=23.75,"Mature before 24 hours "+(startAge+elapsed));
                if(matureAt==0)matureAt=startAge+elapsed;
                if(elapsed>=26)break;
            }
        }
        Log("natural daylight at "+p+" maturity="+matureAt+" elapsed="+elapsed+" initial age="+startAge+" data="+TreeRegistry.Instance.GetTree(p));
        Require(!ForestGrowth.IsYoung(p) && (TreeRegistry.Instance.GetTree(p)>>4)==15,"Did not mature "+p);
        sky.Pause=fixedSky;sky.Longueur=span;sky.sunSpeed=speed;
    }
}
