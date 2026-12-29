using System;
using System.Reflection;
using UnityEngine;

// One clock per map. Sample in LateUpdate, after Journee.Update.
public sealed class ForestClock
{
    const BindingFlags InstanceField=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly FieldInfo dayLength=typeof(Journee).GetField("dayLengthFactor",InstanceField);
    static readonly FieldInfo nightLength=typeof(Journee).GetField("nightLengthFactor",InstanceField);
    Journee sky;
    int frame;
    float previous,phase,day,night;
    bool fixedLight;
    float resumePhase=-1;

    public void Reset(){sky=null;resumePhase=-1;}
    // With locked lighting Heure stays fixed while this private clock
    // crosses day/night boundaries. Carry its position through a save.
    public float Phase {get{return sky && fixedLight ? phase : resumePhase;}}
    public void Resume(float value){sky=null;resumePhase=value;}

    void ReadFactors()
    {
        // Lua sets these on level load. Avoid boxed field reads per frame.
        day=(float)dayLength.GetValue(sky);
        night=(float)nightLength.GetValue(sky);
    }

    float Step(float hour)
    {
        // Journee uses a non-linear solar curve, a 05:00–19:00 day and
        // the square of sunSpeed. Time.deltaTime already includes game speed.
        float factor=hour>5 && hour<19 ? day : night;
        if(factor==0)factor=.0001f;
        float span=sky.Longueur*sky.Curve.Evaluate(hour/24f);
        float hours=24f*Time.deltaTime/span*(sky.sunSpeed*sky.sunSpeed)/factor;
        return hours>0 && !float.IsInfinity(hours) ? hours : 0;
    }

    // Return elapsed game hours, never the displayed time of day.
    public double Advance()
    {
        var current=Journee.instance;
        if(!current){Reset();return 0;}
        if(current!=sky){
            sky=current;
            frame=Time.frameCount;
            previous=sky.Heure;
            fixedLight=sky.Pause;
            phase=fixedLight && resumePhase>=0 ? resumePhase : previous;
            resumePhase=-1;
            ReadFactors();
            return 0;
        }
        if(frame==Time.frameCount)return 0;
        frame=Time.frameCount;
        float start=previous;
        previous=sky.Heure;
        if(fixedLight!=sky.Pause){
            fixedLight=sky.Pause;
            phase=start;
            ReadFactors();
        }
        if(ClockConfig.Paused || Journee.PausedByWorldEditor || Time.deltaTime<=0 ||
           !sky.isActiveAndEnabled || sky.Curve==null)return 0;
        if(fixedLight){
            // Lights Out and the creative sky lock freeze lighting only.
            // Advance a private solar cycle without changing the map clock.
            float delta=Step(phase);
            phase=Mathf.Repeat(phase+delta,24f);
            return delta;
        }
        // Use the real clock, including midnight and skipped day/night
        // intervals. Reject manual sky edits, including backward jumps.
        float expected=Step(start);
        double observed=(double)previous-start;
        double elapsed=observed+24d*Math.Round((expected-observed)/24d);
        if(Math.Abs(elapsed-expected)>.0001){
            ReadFactors();
            expected=Step(start);
            elapsed=observed+24d*Math.Round((expected-observed)/24d);
        }
        return elapsed>0 && Math.Abs(elapsed-expected)<=.0001 ? elapsed : 0;
    }
}
