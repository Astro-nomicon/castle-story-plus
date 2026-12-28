# Exercise the display code without loading the Unity player.
$ErrorActionPreference='Stop'
function Get-DisplayCode([string]$File,[string]$From,[string]$To) {
    $src=Get-Content "$PSScriptRoot\..\..\src\$File.cs" -Raw
    $a=$src.IndexOf($From)
    $b=$src.IndexOf($To,$a)
    if ($a -lt 0 -or $b -le $a) {throw $From}
    $src.Substring($a,$b-$a)
}
$camera=(Get-DisplayCode StoryProbe '    static int cameraFrame' '    public static void Failed').Replace('static float retryAfter;', '')
$gear=Get-DisplayCode 'MaceKit\Runtime' ' public static void SlotActive' ' public static void RackChanged'
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
public class DisplayTest {
    class ObjectStub {
        public static implicit operator bool(ObjectStub o) {return o!=null;}
    }
    struct Vector3 {
        public float x;
        public float sqrMagnitude {get{return x*x;}}
        public static Vector3 operator -(Vector3 a,Vector3 b) {return new Vector3{x=a.x-b.x};}
        public static float Distance(Vector3 a,Vector3 b) {return Math.Abs(a.x-b.x);}
    }
    class Transform:ObjectStub {
        public float x;
        public int reads;
        public Vector3 position {get{reads++;return new Vector3{x=x};}}
    }
    static class Time {public static int frameCount;}
    static class Screen {
        public static int h=1000, reads;
        public static int height {get{reads++;return h;}}
    }
    class Camera:ObjectStub {
        public static int searches;
        public static Camera current;
        public static Camera main {get{searches++;return current;}}
        public bool isActiveAndEnabled=true;
        public Transform transform=new Transform();
    }
    class Canvas:ObjectStub {
        int order;
        public int writes;
        public int sortingOrder {get{return order;}set{order=value;writes++;}}
    }
    class Renderer:ObjectStub {public bool enabled=true;}
    class GameObject {
        public bool activeSelf;
        public int changes;
        public void SetActive(bool active){activeSelf=active;changes++;}
    }
    class Recepteur {public int marks;}
    static void RackChanged(Recepteur r){r.marks++;}
    static class Probe {
        $camera
        $gear
        public static void Check() {
            var cam=Camera.current=new Camera();
            var pivot=new Transform{x=199.9f};
            var label=new Canvas();
            for(int i=0;i<100;i++)Require(CloseEnough(pivot,false),"near");
            pivot.x=200;
            Require(!CloseEnough(pivot,true),"cutoff");
            cam.transform.x=20.25f;
            for(int i=0;i<100;i++)SortLabel(label,pivot);
            Require(label.sortingOrder==-179 && label.writes==1,"sort order");
            Require(Camera.searches==1 && cam.transform.reads==2 && Screen.reads==1,"view cache");
            Time.frameCount++;
            Screen.h=500;
            Require(!CloseEnough(pivot,true),"resolution");
            cam.isActiveAndEnabled=false;
            Camera.current=new Camera();
            Camera.current.transform.x=201;
            Require(CloseEnough(pivot,false),"replacement");
            SortLabel(label,pivot);
            Require(label.sortingOrder==-1,"new camera sort");
            Time.frameCount++;
            Camera.current=null;
            SortLabel(label,pivot);
            Require(CloseEnough(pivot,true) && !CloseEnough(pivot,false) && label.writes==2,"no camera");
            Camera.current=cam;
            cam.isActiveAndEnabled=true;
            cam.transform.x=201;
            Require(CloseEnough(pivot,false),"camera restored");
            var rack=new Recepteur();
            var slot=new GameObject();
            for(int i=0;i<600;i++)SlotActive(slot,i>=100 && i<300,rack);
            Require(rack.marks==2 && slot.changes==2,"slot transitions");
            var r=new Renderer();
            var other=new Renderer();
            var hidden=new List<Renderer>{r};
            Require(HideGear(r) && !HideGear(r) && !r.enabled,"replace once");
            SetGearVisibility(r,false);
            RestoreGear(hidden);
            Require(!r.enabled && hidden.Count==0,"unequip in fog");
            Require(HideGear(r),"reuse");
            hidden.Add(r);
            SetGearVisibility(r,true);
            SetGearVisibility(other,false);
            Require(!r.enabled && !other.enabled,"replaced and ordinary gear");
            RestoreGear(hidden);
            Require(r.enabled && replaced.Count==0,"unequip in sight");
        }
    }
    static void Require(bool ok,string name){if(!ok)throw new Exception(name);}
    public static void Run(){Probe.Check();}
}
"@
[DisplayTest]::Run()
'PASS camera reads, label sorting, slot transitions, gear visibility and reuse'
