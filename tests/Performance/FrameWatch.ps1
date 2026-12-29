$ErrorActionPreference='Stop'
$runtime=Get-Content "$PSScriptRoot\..\..\src\UnitBars.cs" -Raw
$helper=[regex]::Match($runtime,'(?ms)^public static class PlusFrameTimings \{.*?^static class FrameWatch \{.*?^\}').Value
if(!$helper){throw 'Missing FrameWatch'}
Add-Type -TypeDefinition (@'
static class Debug {
    public static int calls;
    public static string line;
    public static void Log(string text){calls++;line=text;}
}
public class FrameProbe {
    public static void Run(){
        // First window contains two stalls. Exactly one overlaps GC.
        FrameWatch.Sample(1,1f,0,100);
        FrameWatch.Sample(2,1.25f,1,100);
        PlusFrameTimings.game=System.Diagnostics.Stopwatch.Frequency/16;
        PlusFrameTimings.network=System.Diagnostics.Stopwatch.Frequency/32;
        FrameWatch.Sample(3,1.375f,1,100);
        for(int i=1;i<=616;i++) FrameWatch.Sample(i+3,1.375f+i/64f,1,100);
        if(Debug.calls!=1 || !Debug.line.StartsWith("[PlusFrame] t=11 slow80=2 worstMs=250 slowWithGC=1 gc=1 units=100 nonGcWorstMs=125 gameMs=62 unetMs=31 monoMiB="))
            throw new System.Exception("Unexpected summary "+Debug.line);
        // A map change skips frames. Do not count it as a long game frame.
        FrameWatch.Sample(1000,50f,4,50);
        for(int i=1;i<=1280;i++) FrameWatch.Sample(1000+i,50f+i/64f,4,50);
        if(Debug.calls!=1)throw new System.Exception("Idle window or map change was logged");
        for(int i=1;i<=80;i++) FrameWatch.Sample(2280+i,70f+i/8f,4,50);
        if(Debug.calls!=2 || !Debug.line.StartsWith("[PlusFrame] t=80 slow80=80 worstMs=125 slowWithGC=0 gc=0 units=50 nonGcWorstMs=125 gameMs=0 unetMs=0 monoMiB="))
            throw new System.Exception("Not rate limited "+Debug.line);
    }
}
'@ + [Environment]::NewLine + $helper)
[FrameProbe]::Run()
'PASS frame intervals, GC coincidence, scene gap and log cadence'
