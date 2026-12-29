using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using Brix.Game;
using Brix.Game.AI.Damage;

public static class UnitBars {
    static readonly List<Component> units=new List<Component>(100);
    internal static IList<Component> Units { get { return units; } }
    static readonly List<Component> owned=new List<Component>(100);
    static readonly Predicate<Component> destroyed=delegate(Component hp){return !hp;};
    static readonly Type[] boxTypes={typeof(RectTransform),typeof(CanvasRenderer),typeof(Image)};
    // These controls belong only to this overlay. Keep their last values on
    // the managed side, including while a pooled bar is temporarily hidden.
    sealed class Bar {
        public GameObject root;
        public RectTransform track, life;
        public Image fill;
        public Vector2 position, size, filled;
        public int tier=-1;
    }
    static readonly List<Bar> bars=new List<Bar>(100);
    static int[] head=new int[128], links=new int[100];
    static int columns, screenHeight;
    static void ClearColumns(int width,int screenWidth,int count) {
        columns=screenWidth/width+1;
        if(head.Length<columns) head=new int[columns+16];
        if(links.Length<count) links=new int[count+32];
        Array.Clear(head,0,columns);
    }
    static bool Clash(int x,int y,int width,int h,int column) {
        for(int c=column>0?column-1:0;c<=column+1 && c<columns;c++) {
            for(int j=head[c]-1;j>=0;j=links[j]-1) {
                var prior=bars[j].position;
                if(Mathf.Abs(prior.x-x)<width && Mathf.Abs(prior.y-y)<h+1) return true;
            }
        }
        return false;
    }
    static Canvas canvas;
    static bool failed,wasVisible;
    static int frame=-1;
    static float refresh;
    static int shown;

    static UnitBars() {
        // One static callback, including when neither gameplay Update runs in the menu.
        SceneManager.sceneUnloaded+=SceneUnloaded;
    }
    static void SceneUnloaded(Scene scene) {
        StoryProbe.ReleaseView();
        RtsNetwork.Reset();
        PingNetwork.Reset();
        // The rock registry owns terrain volumes and faction data. Only drop
        // a destroyed instance, never the active map on an additive unload.
        if(!Brix.Engine.Nature.BoulderRegistry.Instance)
            Brix.Engine.Nature.BoulderRegistry.Instance=null;
        // An additive scene can unload while the match and its units remain live.
        units.RemoveAll(destroyed);
        owned.RemoveAll(destroyed);
        if(canvas) return;
        canvas=null;
        bars.Clear();
        shown=0;
        failed=false;
        refresh=0;
    }
    public static void Register(Component hp) {
        // Targeting sees the new unit immediately. Keep HUD scans on their
        // normal cadence even when units spawn on consecutive frames.
        units.Add(hp);
    }
    internal static bool Typing() {
        var chat=ChatBoxDriver.Instance;
        if(chat && chat.IsFocused) return true;
        var events=EventSystem.current;
        var obj=events ? events.currentSelectedGameObject : null;
        return obj && obj.GetComponentInParent<InputField>();
    }
    static void Gather(bool visible) {
        owned.Clear();
        // The ballista also reads this registry while HP bars are hidden.
        // Compact it in registration order so equal targets keep their priority.
        units.RemoveAll(destroyed);
        if(!visible) return;
        for(int i=units.Count-1;i>=0;i--) {
            var go=units[i].gameObject;
            if(go.activeInHierarchy && Affiliation.BelongsToMe(go)) owned.Add(units[i]);
        }
    }
    static Image Box(string name,Transform parent,Vector2 anchor) {
        var go=new GameObject(name,boxTypes);
        var image=go.GetComponent<Image>();
        image.raycastTarget=false;
        var rt=image.rectTransform;
        rt.SetParent(parent,false);
        rt.anchorMin=rt.anchorMax=anchor;
        rt.pivot=anchor;
        return image;
    }
    static void Prepare() {
        if(canvas) return;
        var root=new GameObject("StoryHP",typeof(RectTransform),typeof(Canvas));
        canvas=root.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=8;
    }
    static void Draw(int index,Vector3 position,float fraction,int width,int h) {
        if(index==bars.Count) {
            Image bg=Box("HP",canvas.transform,Vector2.zero);
            bg.color=new Color32(11,17,26,231);
            bg.rectTransform.pivot=new Vector2(.5f,0);
            Image fg=Box("Life",bg.transform,Vector2.zero);
            fg.rectTransform.anchoredPosition=Vector2.one;
            bars.Add(new Bar { root=bg.gameObject, track=bg.rectTransform, life=fg.rectTransform, fill=fg });
        } else if(index>=shown) {
            bars[index].root.SetActive(true);
        }
        var bar=bars[index];
        int x=Mathf.RoundToInt(position.x);
        int y=Mathf.RoundToInt(position.y);
        // Move only tightly overlapping bars, preserving the horizontal link to the unit.
        int column=x/width;
        for(int step=0;step<2;step++) {
            if(!Clash(x,y,width,h,column) || y+2*h+1>=screenHeight) break;
            y+=h+1;
        }
        links[index]=head[column];
        head[column]=index+1;
        var nextPosition=new Vector2(x,y);
        if(bar.position!=nextPosition) bar.track.anchoredPosition=bar.position=nextPosition;
        var size=new Vector2(width,h);
        if(bar.size!=size) bar.track.sizeDelta=bar.size=size;
        var filled=new Vector2(Mathf.Max(1,Mathf.RoundToInt((width-2)*fraction)),h-2);
        if(bar.filled!=filled) bar.life.sizeDelta=bar.filled=filled;
        int tier=fraction>.6f ? 2 : fraction>.3f ? 1 : 0;
        if(bar.tier!=tier) {
            bar.tier=tier;
            bar.fill.color=tier==2 ? new Color32(95,227,121,255) :
                           tier==1 ? new Color32(255,195,62,255) : new Color32(255,78,67,255);
        }
    }
    public static void Tick() {
        if(frame==Time.frameCount) return;
        frame=Time.frameCount;
#if CSP_FRAME_DIAGNOSTICS
        if(units.Count!=0) FrameWatch.Sample(frame,Time.realtimeSinceStartup,GC.CollectionCount(0),units.Count);
#endif
        Bars();
        RtsNetwork.Tick();
        GroupLabels.EnsureOrders();
    }
    static void RefreshUnits(bool visible) {
        float now=Time.realtimeSinceStartup;
        if(visible==wasVisible && now<refresh) return;
        wasVisible=visible;
        refresh=now+(visible ? .25f : 2f);
        Gather(visible);
    }
    static void Bars() {
        if(failed) {
            RefreshUnits(false);
            return;
        }
        try {
            if(Input.GetKeyDown(KeyCode.Z) && !Typing()) {
                PlusSettings.ToggleBars();
                refresh=0;
            }
            bool visible=PlusSettings.Bars;
            if(canvas) {
                if(canvas.enabled!=visible) canvas.enabled=visible;
            } else if(bars.Count!=0) {
                // A previous scene's Canvas may have been destroyed while hidden.
                bars.Clear(); shown=0;
            }
            RefreshUnits(visible);
            if(!visible) return;
            if(owned.Count==0 && !canvas) return;
            var cam=StoryProbe.MainCamera();
            int n=0;
            if(cam && owned.Count>0) {
                Prepare();
                screenHeight=Screen.height;
                int screenWidth=Screen.width;
                float near=cam.nearClipPlane,far=cam.farClipPlane;
                float scale=Mathf.Clamp(screenHeight/1080f,.85f,2f);
                int w=2*Mathf.RoundToInt(16*scale);
                int height=Mathf.RoundToInt(6*scale);
                ClearColumns(w,screenWidth,owned.Count);
                for(int i=0;i<owned.Count;i++) {
                    var hp=owned[i] as BricktronDamageReceiver;
                    if(!hp || !hp.gameObject.activeInHierarchy) continue;
                    float current=hp.CurrentHP, max=hp.MaxHP;
                    if(current<=0 || max<=0 || (!PlusSettings.ShowFull && current>=max)) continue;
                    var pt=cam.WorldToScreenPoint(hp.transform.position+Vector3.up*1.95f);
                    if(!(pt.z>near && pt.z<far && pt.x>=0 && pt.x<=screenWidth
                       && pt.y>=0 && pt.y<=screenHeight-height-3)) continue;
                    pt.y+=3;
                    Draw(n++,pt,Mathf.Clamp01(current/max),w,height);
                }
            }
            if(canvas) for(int i=n;i<shown;i++) bars[i].root.SetActive(false);
            shown=n;
        } catch(Exception ex) {
            failed=true;
            owned.Clear();
            if(canvas) canvas.enabled=false;
            Debug.LogWarning("[StoryHP] disabled: "+ex);
        }
    }
}

#if CSP_FRAME_DIAGNOSTICS
// Measured regions are only part of the frame. Include multiple physics
// steps in one sample. Never infer GPU time from the unmeasured remainder.
public static class PlusFrameTimings {
    internal static long game,network;
    public static long Start(){return System.Diagnostics.Stopwatch.GetTimestamp();}
    public static void Stop(long stamp,bool net){
        long ticks=Start()-stamp;
        if(net)network+=ticks;
        else game+=ticks;
    }
    internal static long Ms(long ticks){return ticks*1000/System.Diagnostics.Stopwatch.Frequency;}
}

// Test packages only. Sample once per rendered frame. Never force a GC
// or emit a message per frame, even during a prolonged slowdown.
static class FrameWatch {
    static int previousFrame=-1,previousGC,slow,withGC,collections;
    static float previous,until,worst;
    static float worstOther;
    static long game,network;
    internal static void Sample(int frame,float now,int gc,int units) {
        bool continuous=previousFrame>=0 && frame==previousFrame+1 && now>=previous;
        if(continuous) {
            float elapsed=now-previous;
            if(gc>previousGC)collections+=gc-previousGC;
            if(elapsed>=.080f) {
                slow++;
                if(gc>previousGC)withGC++;
                else if(elapsed>worstOther){
                    worstOther=elapsed;
                    game=PlusFrameTimings.game;
                    network=PlusFrameTimings.network;
                }
                if(elapsed>worst)worst=elapsed;
            }
        }
        if(!continuous || now>=until) {
            if(continuous && slow>0)
                Debug.Log("[PlusFrame] t="+(int)now+" slow80="+slow+" worstMs="+(int)(worst*1000f+.5f)+
                    " slowWithGC="+withGC+" gc="+collections+" units="+units+
                    " nonGcWorstMs="+(int)(worstOther*1000f+.5f)+" gameMs="+PlusFrameTimings.Ms(game)+
                    " unetMs="+PlusFrameTimings.Ms(network)+" monoMiB="+(System.GC.GetTotalMemory(false)>>20));
            until=now+10f;
            worst=0f;
            worstOther=0f;
            game=network=0;
            slow=withGC=collections=0;
        }
        previousFrame=frame;
        PlusFrameTimings.game=PlusFrameTimings.network=0;
        previous=now;
        previousGC=gc;
    }
}
#endif

