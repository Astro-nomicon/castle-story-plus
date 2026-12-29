using System.Collections.Generic;
using Brix.Engine;
using Brix.Game;
using Brix.Input;
using Brix.UI;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The selector, and therefore its pings, belong to a single match.
public sealed class MapPings:MonoBehaviour
{
    const float Lifetime=7f;
    const int Capacity=12,PerPlayer=3;
    const int Layers=(1<<(int)UnityLayer.Terrain)|(1<<(int)UnityLayer.UnitPhysics)|
        (1<<(int)UnityLayer.FreeBlocks)|(1<<(int)UnityLayer.DynamicObjects)|
        (1<<(int)UnityLayer.Nature)|(1<<(int)UnityLayer.Crystaux)|(1<<(int)UnityLayer.UnitsPicking);

    sealed class Mark
    {
        internal User user;
        internal Vector3 point;
        internal float start;
        internal PingIcon world,mini;
        internal Text name;
        internal void Hide(){
            user=null;
            world.gameObject.SetActive(false);
            if(mini)mini.gameObject.SetActive(false);
        }
    }

    readonly List<Mark> marks=new List<Mark>(Capacity);
    Canvas canvas;
    Font font;
    float nextSound;

    public static void Tick()
    {
        if(Input.GetKeyDown(KeyCode.LeftBracket))At(Input.mousePosition);
    }

    static void At(Vector2 mouse)
    {
        if(!User.LocalUser || !UIGameSelector.instance ||
           UnitBars.Typing() || PlusSettings.IsOpen || ControlContext.ContextIsActive("Menu") ||
           ControlContext.ContextIsActive("Chat") || !Architecte.commence)return;
        var rig=CameraScript.Instance;
        if(!rig || !rig.isActiveAndEnabled || rig.editorCamera || rig.FPSmode || rig.timelapseActivated)return;
        var mode=InputModeController.GetCurrentMode();
        if(mode!=InputMode.command && mode!=InputMode.planning && mode!=InputMode.blueprint && mode!=InputMode.storage)return;
        if(Brix.Shell.GameShell.AllowKeyboardActivation){
            var shell=FindObjectOfType<Brix.Shell.GameShell>();
            if(shell && shell.visible)return;
        }
        Vector3 point;
        if(TryPick(mouse,out point))PingNetwork.Send(point);
    }

    static bool TryPick(Vector2 mouse,out Vector3 point)
    {
        point=Vector3.zero;
        if(mouse.x<0 || mouse.y<0 || mouse.x>=Screen.width || mouse.y>=Screen.height)return false;
        // The mini-map is a UI control. Respect its own pointer events
        // before rejecting clicks over the rest of the interface.
        var events=EventSystem.current;
        if(events){
            var hits=new List<RaycastResult>();
            events.RaycastAll(new PointerEventData(events){position=mouse},hits);
            if(hits.Count!=0 && hits[0].module is GraphicRaycaster)
                return FromMap(hits[0].gameObject.GetComponentInParent<MiniMap>(),mouse,out point);
        }
        var cam=StoryProbe.MainCamera();
        // UILocked also includes the previous frame's physical cursor and
        // window focus. The raycast above checked UI at this exact position.
        if(!cam || !Picking.Instance)return false;
        RaycastHit hit;
        // The crystal's invisible FirefliesNestCollider extends far over
        // neighbouring grass. Only a physical surface can anchor a ping.
        if(!Physics.Raycast(cam.ScreenPointToRay(mouse),out hit,cam.farClipPlane,Layers,QueryTriggerInteraction.Ignore))return false;
        point=hit.point;
        return PingNetwork.Valid(point);
    }

    static bool FromMap(MiniMap map,Vector2 mouse,out Vector3 point)
    {
        point=Vector3.zero;
        if(!map || !map.isActiveAndEnabled || !map.mapImage)return false;
        var rt=map.GetComponent<RectTransform>();
        var ui=map.mapImage.canvas;
        var camera=ui && ui.renderMode!=RenderMode.ScreenSpaceOverlay ? ui.worldCamera : null;
        Vector2 p;
        if(!rt || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rt,mouse,camera,out p) ||
           !rt.rect.Contains(p))return false;
        var b=map.mapBounds;
        if(b.size.x<=0 || b.size.z<=0)return false;
        float x=b.center.x+p.x/rt.rect.width*b.size.x;
        float z=b.center.z+p.y/rt.rect.height*b.size.z;
        var target=new Vector3(x,CameraScript.Target.y,z);
        if(!PingNetwork.Valid(target))return false;
        point=Architecte.SurfaceRaycast(target,50,false);
        return PingNetwork.Valid(point);
    }

    internal static void Show(User user,Vector3 point)
    {
        var selector=UIGameSelector.instance;
        if(!selector || !user)return;
        var view=selector.GetComponent<MapPings>();
        if(!view)view=selector.gameObject.AddComponent<MapPings>();
        view.Place(user,point);
    }

    static PingIcon Icon(Transform parent,bool small)
    {
        var icon=new GameObject(small?"Mini ping":"Map ping",typeof(RectTransform),
            typeof(CanvasRenderer),typeof(PingIcon)).GetComponent<PingIcon>();
        icon.small=small;
        icon.raycastTarget=false;
        var rt=icon.rectTransform;
        rt.SetParent(parent,false);
        rt.anchorMin=rt.anchorMax=Vector2.zero;
        rt.sizeDelta=Vector2.one*(small?36:140);
        return icon;
    }

    Mark Create()
    {
        if(!canvas){
            canvas=new GameObject("Plus pings",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=10;
            font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        }
        var world=Icon(canvas.transform,false);
        var label=new GameObject("Player",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
        label.rectTransform.SetParent(world.rectTransform,false);
        label.rectTransform.anchoredPosition=new Vector2(0,51);
        label.rectTransform.sizeDelta=new Vector2(180,20);
        label.raycastTarget=false;
        label.supportRichText=false;
        label.alignment=TextAnchor.MiddleCenter;
        label.font=font;
        label.fontSize=14;
        label.fontStyle=FontStyle.Bold;
        label.horizontalOverflow=HorizontalWrapMode.Overflow;
        label.verticalOverflow=VerticalWrapMode.Overflow;
        var mark=new Mark{world=world,name=label};
        marks.Add(mark);
        return mark;
    }

    Mark Slot(User user,Vector3 point)
    {
        Mark oldest=null,mine=null,free=null;
        int count=0;
        foreach(var mark in marks){
            if(!mark.user){free=mark;continue;}
            if(oldest==null || mark.start<oldest.start)oldest=mark;
            if(mark.user!=user)continue;
            if((point-mark.point).sqrMagnitude<4)return mark;
            if(mine==null || mark.start<mine.start)mine=mark;
            count++;
        }
        if(count>=PerPlayer)return mine;
        return free ?? (marks.Count<Capacity ? Create() : oldest);
    }

    static string Caption(string name)
    {
        if(string.IsNullOrEmpty(name))return "!";
        name=name.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ').Trim();
        if(name.Length<=16)return name;
        return name.Substring(0,char.IsHighSurrogate(name[14]) ? 14 : 15)+"…";
    }

    void Place(User user,Vector3 point)
    {
        var mark=Slot(user,point);
        mark.user=user;
        mark.start=Time.realtimeSinceStartup;
        mark.point=point;
        mark.name.text=Caption(user.ScreenName);
        mark.world.halfWidth=Mathf.Ceil(mark.name.preferredWidth/2)+8;
        mark.world.rectTransform.SetAsLastSibling();
        var map=FindObjectOfType<MiniMap>();
        if(mark.mini)mark.mini.gameObject.SetActive(false);
        if(map && map.mapBounds.size.x>0 && map.mapBounds.size.z>0){
            var b=map.mapBounds;
            var uv=new Vector2((point.x-b.min.x)/b.size.x,(point.z-b.min.z)/b.size.z);
            if(!mark.mini)mark.mini=Icon(map.transform,true);
            var rt=mark.mini.rectTransform;
            rt.anchorMin=rt.anchorMax=uv;
            rt.anchoredPosition=Vector2.zero;
            rt.SetAsLastSibling();
        }else if(mark.mini){Destroy(mark.mini.gameObject);mark.mini=null;}
        enabled=true;
        if(user!=User.LocalUser && mark.start>=nextSound){
            nextSound=mark.start+.5f;
            Brix.Audio.SoundEngine.Play("Pie_Menu_Confirm");
        }
    }

    void LateUpdate()
    {
        var camera=StoryProbe.MainCamera();
        var local=User.LocalUser;
        bool show=camera && !PlusSettings.IsOpen && !ControlContext.ContextIsActive("Menu");
        bool alive=false;
        float now=Time.realtimeSinceStartup,scale=Mathf.Clamp(Screen.height/900f,.9f,2f);
        foreach(var mark in marks){
            if(ReferenceEquals(mark.user,null))continue;
            float age=now-mark.start;
            if(age>=Lifetime || !local || !mark.user || !PingNetwork.Allies(mark.user.faction,local.faction)){
                mark.Hide();
                continue;
            }
            alive=true;
            float alpha=Mathf.Clamp01((Lifetime-age)*2);
            if(mark.mini)mark.mini.Draw(show,age,alpha);
            var p=show ? camera.WorldToScreenPoint(mark.point) : Vector3.zero;
            bool visible=show && p.z>camera.nearClipPlane && p.x>=0 && p.x<=Screen.width && p.y>=0 && p.y<=Screen.height;
            mark.world.Draw(visible,age,alpha);
            if(!visible)continue;
            var rt=mark.world.rectTransform;
            rt.anchoredPosition=new Vector2(Mathf.Round(p.x),Mathf.Round(p.y));
            rt.localScale=Vector3.one*scale;
            mark.name.color=new Color(1,.84f,.14f,alpha);
        }
        if(!alive)enabled=false;
    }

    void OnDestroy()
    {
        foreach(var mark in marks)if(mark.mini)Destroy(mark.mini.gameObject);
        if(canvas)Destroy(canvas.gameObject);
    }
}
