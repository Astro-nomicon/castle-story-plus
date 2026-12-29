$ErrorActionPreference='Stop'
$file=Join-Path $PSScriptRoot '..\..\src\ForestClock.cs'
Add-Type -TypeDefinition ((Get-Content $file -Raw)+@'

namespace UnityEngine {
    public static class Time {
        public static int frameCount;
        public static float deltaTime=1;
    }
    public static class Mathf {
        public static float Repeat(float v,float n){return v-(float)Math.Floor(v/n)*n;}
    }
}
public static class ClockConfig {public static bool Paused;}
public class Journee {
    public static Journee instance;
    public static bool PausedByWorldEditor;
    public static implicit operator bool(Journee v){return v!=null;}
    public bool Pause,isActiveAndEnabled=true;
    public float Heure,Longueur=24,sunSpeed=1;
    float dayLengthFactor,nightLengthFactor;
    public class Shape {public float Evaluate(float hour){return hour<.5f ? 1 : 2;}}
    public Shape Curve=new Shape();
    public Journee(float day,float night){dayLengthFactor=day;nightLengthFactor=night;}
}
public static class TestForestClock {
    static void Check(ForestClock clock, float hour, double expected){
        Time.frameCount++;
        Journee.instance.Heure=hour;
        double delta=clock.Advance();
        if(Math.Abs(delta-expected)>.00001 || clock.Advance()!=0)
            throw new Exception("Hour "+hour+", expected "+expected+", got "+delta);
    }
    public static string Run(){
        var clock=new ForestClock();
        var sky=Journee.instance=new Journee(2,1);
        Check(clock,23.75f,0);
        Check(clock,.25f,.5);
        Check(clock,1.25f,1);
        Check(clock,10,0); // manual jump
        Check(clock,10.5f,.5);
        Check(clock,6,0);
        sky.sunSpeed=2;
        Check(clock,8,2);
        sky.Pause=true;
        Check(clock,8,2);
        Check(clock,8,2);
        Check(clock,8,1); // curve changes at noon even in constant light
        var restored=new ForestClock();
        restored.Resume(clock.Phase);
        Check(restored,8,0);
        Check(restored,8,1);
        if(restored.Phase!=14)throw new Exception("Lighting phase lost on load");
        ClockConfig.Paused=true;
        Check(clock,8,0);
        ClockConfig.Paused=false;
        Journee.PausedByWorldEditor=true;
        Check(clock,8,0);
        Journee.PausedByWorldEditor=false;
        Time.deltaTime=0;
        Check(clock,8,0);
        Time.deltaTime=1;
        sky.Pause=false;
        Check(clock,10,2);
        Journee.instance=new Journee(1,1);
        Check(clock,10,0);
        Check(clock,11,1);
        clock.Reset();
        Check(clock,12,0);
        return "PASS forest clock, midnight, jumps, speed, fixed light, pause, map change";
    }
}
'@)
[TestForestClock]::Run()
