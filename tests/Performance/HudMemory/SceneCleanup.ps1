# PowerShell 7. Use the actual registry, error handler and preview cleanup.
$ErrorActionPreference='Stop'
$src="$PSScriptRoot\..\..\..\src"
$bars=Get-Content -Raw "$src\UnitBars.cs"
$kit=Get-Content -Raw "$src\MaceKit\Runtime.cs"
$preview=$kit.Substring($kit.IndexOf('public class MacePreview'))
function Get-ScenePart([string]$text,[string]$from,[string]$to){
    $a=$text.IndexOf($from)
    if($a -lt 0){throw $from}
    $b=$text.IndexOf($to,$a)
    if($b -lt 0){throw $to}
    $text.Substring($a,$b-$a)
}
$registry=(Get-ScenePart $bars '    static readonly List<Component> units' '    static readonly Type[] boxTypes')+
          (Get-ScenePart $bars '    static Canvas canvas' '    internal static bool Typing()')+
          (Get-ScenePart $bars '    static void Gather(' '    static Image Box(')
# Omit only the drawing loop. Inject an error while gathering friendly units.
$tick=(Get-ScenePart $bars '    public static void Tick()' '            if(owned.Count==0')+
      (Get-ScenePart $bars '        } catch(Exception ex)' "`n}")
$hide=(Get-ScenePart $preview ' public void Clear()' ' static void Project(')+
      (Get-ScenePart $preview ' void HideOriginal()' ' public void Show(')
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
public class SceneCleanup {
    class Component {
        public bool dead,activeInHierarchy=true,enabled=true;
        public Component gameObject {get{return this;}}
        public static implicit operator bool(Component c){return c!=null && !c.dead;}
    }
    class UnitBars {
        class Canvas:Component {}
        static class StoryProbe {public static void ReleaseView(){}}
        static class PingNetwork {
            public static int resets;
            public static void Reset(){resets++;}
        }
        static class RtsNetwork {
            public static int resets;
            public static void Reset(){resets++;}
            public static void Tick(){}
        }
        static class GroupLabels {public static void EnsureOrders(){}}
        static class Brix {public static class Engine {public static class Nature {
            public static class BoulderRegistry {public static Component Instance;}
        }}}
        struct Scene {}
        static class SceneManager {public static Action<Scene> sceneUnloaded;}
        static class Time {public static int frameCount;public static float realtimeSinceStartup;}
        static class Affiliation {
            public static Component broken;
            public static bool BelongsToMe(Component c){if(c==broken)throw new Exception();return true;}
        }
        static class Debug {public static int errors;public static void LogWarning(string message){errors++;}}
        static class PlusSettings {public static bool Bars=true;public static void ToggleBars(){}}
        enum KeyCode {Z}
        static class Input {public static bool GetKeyDown(KeyCode k){return false;}}
        static bool Typing(){return false;}
        static List<int> bars=new List<int>();
        $registry
        $tick
        public static void Run(){
            var live=new Component(); var pooled=new Component{activeInHierarchy=false};
            canvas=new Canvas(); bars.Add(1); shown=1;
            Register(Affiliation.broken=new Component());Register(pooled);Register(live);
            Tick();
            if(!failed || owned.Count!=0 || Debug.errors!=1 || canvas.enabled)throw new Exception("HUD failure");
            Affiliation.broken.dead=true;
            for(int i=1;i<=1000;i++){
                Register(new Component{dead=true});
                Time.frameCount=i;Time.realtimeSinceStartup=i*.01f;Tick();
                if(Units.Count>205 || (i==90 && Units.Count<80))throw new Exception("Cleanup frequency");
            }
            Brix.Engine.Nature.BoulderRegistry.Instance=new Component();
            SceneManager.sceneUnloaded(new Scene());
            if(Brix.Engine.Nature.BoulderRegistry.Instance==null)throw new Exception("Lost current terrain");
            if(Units.Count!=2 || Units[0]!=pooled || Units[1]!=live || bars.Count!=1 || shown!=1)
                throw new Exception("Additive unload touched live data");
            Brix.Engine.Nature.BoulderRegistry.Instance.dead=true;
            canvas.dead=true;SceneManager.sceneUnloaded(new Scene());
            if(RtsNetwork.resets!=2)throw new Exception("Stale RTS state after scene change");
            if(PingNetwork.resets!=2)throw new Exception("Stale ping cooldown after scene change");
            if(Brix.Engine.Nature.BoulderRegistry.Instance!=null)throw new Exception("Held old terrain");
            Time.frameCount++;Tick();
            if(failed || owned.Count!=1 || owned[0]!=live || canvas!=null || bars.Count!=0 || shown!=0)
                throw new Exception("Overlay recovery");
        }
    }
    class GameObject:Component {
        public GameObject transform {get{return this;}}
        public bool IsChildOf(GameObject parent){return this==parent;}
        public void SetActive(bool active){}
        public List<Renderer> children=new List<Renderer>();
        public void GetComponentsInChildren<T>(bool inactive,List<Renderer> target){target.Clear();target.AddRange(children);}
    }
    class Renderer:GameObject {public string name="Original";}
    class MeshRenderer:Renderer {}
    class SkinnedMeshRenderer:Renderer {}
    class SpriteRenderer:Renderer {}
    GameObject source=new GameObject(),overlay=new GameObject();
    int current=0;
    List<Renderer> hidden=new List<Renderer>(),renderers=new List<Renderer>();
    void Destroy(GameObject go){}
    $hide
    public void Run(){
        UnitBars.Run();
        var old=new MeshRenderer();source.children.Add(old);
        for(int i=0;i<10000;i++){old.enabled=true;HideOriginal();}
        if(hidden.Count!=1 || old.enabled || renderers.Count!=0)throw new Exception("Duplicate renderer");
        var next=new MeshRenderer();source.children[0]=next;HideOriginal();
        if(!old.enabled || next.enabled || hidden.Count!=1)throw new Exception("Detached renderer");
        next.dead=true;source.children[0]=old;HideOriginal();OnDisable();
        if(!old.enabled || next.enabled || hidden.Count!=0 || source!=null || current!=-1)throw new Exception("Preview cleanup");
    }
}
"@
[SceneCleanup]::new().Run()
'PASS failed HUD, 1000 spawns, additive unload, scene recovery and 10000 repeated recipe previews'
