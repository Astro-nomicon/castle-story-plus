using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Brix.Game;
using Brix.Game.AI.Damage;

public static class UnitBars {
    static readonly List<Component> units=new List<Component>(64);
    internal static IList<Component> Units { get { return units; } }
    static readonly List<Component> owned=new List<Component>(32);
    static readonly List<Image> tracks=new List<Image>(32);
    static readonly List<Image> fills=new List<Image>(32);
    static readonly List<Vector2> positions=new List<Vector2>(32);
    static int[] head=new int[128], links=new int[64];
    static int columns, screenHeight;
    static long comparisons, possible;
    static void ClearColumns(int width,int screenWidth,int count) {
        columns=screenWidth/width+1;
        if(head.Length<columns) head=new int[columns+16];
        if(links.Length<count) links=new int[count+32];
        Array.Clear(head,0,columns);
    }
    static bool Clash(int x,int y,int width,int h,int column) {
        for(int c=column>0?column-1:0;c<=column+1 && c<columns;c++) {
            for(int j=head[c]-1;j>=0;j=links[j]-1) {
                var prior=positions[j];
                comparisons++;
                if(Mathf.Abs(prior.x-x)<width && Mathf.Abs(prior.y-y)<h+1) return true;
            }
        }
        return false;
    }
    static Canvas canvas;
    static bool failed;
    static int frame=-1;
    static float refresh;
    static int shown, lastCount=-1;

    public static void Register(Component hp) {
        units.Add(hp);
        refresh=0;
    }
    static bool Typing() {
        var chat=ChatBoxDriver.Instance;
        if(chat && chat.IsFocused) return true;
        var events=EventSystem.current;
        var obj=events ? events.currentSelectedGameObject : null;
        return obj && obj.GetComponent<InputField>();
    }
    static void Gather() {
        owned.Clear();
        for(int i=units.Count-1;i>=0;i--) {
            Component unit=units[i];
            if(!unit) { units.RemoveAt(i); continue; }
            if(!unit.gameObject.activeInHierarchy) continue;
            if(Affiliation.BelongsToMe(unit.gameObject)) owned.Add(unit);
        }
        if(lastCount!=owned.Count) {
            lastCount=owned.Count;
            Debug.Log("[StoryHP] own bricktrons="+lastCount+" tracked="+units.Count);
        }
    }
    static Image Box(string name,Transform parent,Vector2 anchor) {
        var go=new GameObject(name,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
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
        tracks.Clear(); fills.Clear(); positions.Clear(); shown=0;
        var root=new GameObject("StoryHP",typeof(RectTransform),typeof(Canvas));
        canvas=root.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=8;
    }
    static void Draw(int index,Vector3 position,float fraction,int width,int h) {
        if(index==tracks.Count) {
            Image bg=Box("HP",canvas.transform,Vector2.zero);
            bg.color=new Color32(11,17,26,231);
            bg.rectTransform.pivot=new Vector2(.5f,0);
            Image fg=Box("Life",bg.transform,Vector2.zero);
            fg.rectTransform.anchoredPosition=Vector2.one;
            tracks.Add(bg); fills.Add(fg); positions.Add(Vector2.zero);
        }
        var track=tracks[index];
        var fill=fills[index];
        if(!track.gameObject.activeSelf) track.gameObject.SetActive(true);
        int x=Mathf.RoundToInt(position.x);
        int y=Mathf.RoundToInt(position.y);
        // Move only tightly overlapping bars, preserving the horizontal link to the unit.
        int column=x/width;
        for(int step=0;step<2;step++) {
            possible+=index;
            if(!Clash(x,y,width,h,column) || y+2*h+1>=screenHeight) break;
            y+=h+1;
        }
        links[index]=head[column];
        head[column]=index+1;
        var rt=track.rectTransform;
        var nextPosition=new Vector2(x,y);
        if(positions[index]!=nextPosition) {
            positions[index]=nextPosition;
            rt.anchoredPosition=nextPosition;
        }
        var size=new Vector2(width,h);
        if(rt.sizeDelta!=size) rt.sizeDelta=size;
        var filled=new Vector2(Mathf.Max(1,Mathf.RoundToInt((width-2)*fraction)),h-2);
        if(fill.rectTransform.sizeDelta!=filled) fill.rectTransform.sizeDelta=filled;
        fill.color=fraction>.6f ? new Color32(95,227,121,255) :
                   fraction>.3f ? new Color32(255,195,62,255) : new Color32(255,78,67,255);
    }
    public static void Tick() {
        if(frame==Time.frameCount) return;
        frame=Time.frameCount;
        Bars();
    }
    static void Bars() {
        if(failed) return;
        try {
            if(Input.GetKeyDown(KeyCode.Z) && !Typing()) {
                PlusSettings.ToggleBars();
                refresh=0;
            }
            if(canvas) canvas.enabled=PlusSettings.Bars;
            if(!PlusSettings.Bars) return;
            float now=Time.realtimeSinceStartup;
            if(now>=refresh) {refresh=now+.25f; Gather();}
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
                    if(!hp || !hp.gameObject.activeInHierarchy || hp.CurrentHP<=0 || hp.MaxHP<=0) continue;
                    if(!PlusSettings.ShowFull && hp.CurrentHP>=hp.MaxHP) continue;
                    var pt=cam.WorldToScreenPoint(hp.transform.position+Vector3.up*1.95f);
                    if(!(pt.z>near && pt.z<far && pt.x>=0 && pt.x<=screenWidth
                       && pt.y>=0 && pt.y<=screenHeight-height-3)) continue;
                    pt.y+=3;
                    Draw(n++,pt,Mathf.Clamp01(hp.CurrentHP/hp.MaxHP),w,height);
                }
            }
            if(canvas) for(int i=n;i<shown;i++) tracks[i].gameObject.SetActive(false);
            shown=n;
        } catch(Exception ex) {
            failed=true;
            if(canvas) canvas.enabled=false;
            Debug.LogWarning("[StoryHP] disabled: "+ex);
        }
    }
}

