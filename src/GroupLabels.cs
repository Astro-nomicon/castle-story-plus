using System.Collections.Generic;
using System.Text;
using Brix.Game;
using Brix.Game.AI.Damage;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

// Separate from the HP canvas so full-health and hidden bars do not hide groups.
public sealed partial class GroupLabels : MonoBehaviour {
    sealed class Badge {
        public uint id;
        public int mask;
        public BricktronDamageReceiver hp;
        public RectTransform plate;
        public Text number;
        public Rect bounds;
        public bool visible;
        public void Show(bool value) {
            if(value==visible) return;
            visible=value;
            plate.gameObject.SetActive(value);
        }
    }

    readonly Dictionary<uint,int> masks=new Dictionary<uint,int>();
    readonly List<Badge> labels=new List<Badge>();
    Canvas canvas;
    Font font;
    Texture2D texture;
    Sprite pill;
    int count;
    float refresh;

    internal static string Digits(int mask) {
        var text=new StringBuilder(19);
        for(int i=1;i<=10;i++) {
            int digit=i%10;
            if((mask & (1<<digit))==0) continue;
            if(text.Length!=0) text.Append('\u00b7');
            text.Append((char)('0'+digit));
        }
        return text.ToString();
    }

    void Prepare() {
        canvas=new GameObject("Plus control groups",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=9;
        font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        texture=new Texture2D(18,18,TextureFormat.RGBA32,false);
        texture.wrapMode=TextureWrapMode.Clamp;
        for(int y=0;y<18;y++) for(int x=0;x<18;x++) {
            float a=Mathf.Clamp01(9f-Mathf.Sqrt((x-8.5f)*(x-8.5f)+(y-8.5f)*(y-8.5f)));
            texture.SetPixel(x,y,new Color(1,1,1,a));
        }
        texture.Apply(false,true);
        pill=Sprite.Create(texture,new Rect(0,0,18,18),new Vector2(.5f,.5f),100,0,
            SpriteMeshType.FullRect,new Vector4(8,8,8,8));
    }

    Badge Make() {
        var bg=new GameObject("Group",typeof(RectTransform),typeof(Image)).GetComponent<Image>();
        bg.raycastTarget=false;
        bg.color=new Color32(16,12,8,222);
        bg.sprite=pill;
        bg.type=Image.Type.Sliced;
        var rt=bg.rectTransform;
        rt.SetParent(canvas.transform,false);
        rt.anchorMin=rt.anchorMax=Vector2.zero;
        rt.pivot=new Vector2(.5f,0);
        var text=new GameObject("Group number",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
        text.rectTransform.SetParent(rt,false);
        text.rectTransform.anchorMin=Vector2.zero;
        text.rectTransform.anchorMax=Vector2.one;
        text.rectTransform.sizeDelta=Vector2.zero;
        text.font=font;
        text.fontStyle=FontStyle.Bold;
        text.alignment=TextAnchor.MiddleCenter;
        text.horizontalOverflow=HorizontalWrapMode.Overflow;
        text.verticalOverflow=VerticalWrapMode.Overflow;
        text.color=new Color32(255,209,38,255);
        text.raycastTarget=false;
        return new Badge{plate=rt,number=text,visible=true};
    }

    internal void Set(List<uint>[] slots) {
        masks.Clear();
        for(int d=0;d<slots.Length;d++) {
            if(slots[d]==null) continue;
            foreach(uint id in slots[d]) {
                int mask;
                masks.TryGetValue(id,out mask);
                masks[id]=mask|(1<<d);
            }
        }
        if(!canvas) Prepare();
        count=0;
        foreach(var entry in masks) {
            if(count==labels.Count) labels.Add(Make());
            var label=labels[count++];
            label.id=entry.Key;
            label.hp=null;
            if(label.mask!=entry.Value) {
                label.mask=entry.Value;
                label.number.text=Digits(entry.Value);
                label.number.fontSize=0;
            }
        }
        for(int i=count;i<labels.Count;i++) {
            labels[i].hp=null;
            labels[i].Show(false);
        }
        refresh=0;
    }

    void LateUpdate() {
        RefreshOrders();
        if(!canvas) return;
        var camera=StoryProbe.MainCamera();
        bool show=camera && User.LocalUser && !PlusSettings.IsOpen;
        if(canvas.enabled!=show) canvas.enabled=show;
        if(!show) return;
        int width=Screen.width,height=Screen.height;
        float scale=Mathf.Clamp(height/1080f,.85f,2f);
        int size=Mathf.RoundToInt(15*scale),h=size+5;
        float now=Time.realtimeSinceStartup;
        bool bind=now>=refresh;
        if(bind) refresh=now+.25f;
        float near=camera.nearClipPlane,far=camera.farClipPlane;
        for(int i=0;i<count;i++) {
            var label=labels[i];
            if(bind) {
                // A network client can receive the list just before a worker spawns.
                var obj=ClientScene.FindLocalObject(new NetworkInstanceId(label.id));
                label.hp=obj && Affiliation.BelongsToMe(obj) ? obj.GetComponent<BricktronDamageReceiver>() : null;
            }
            var hp=label.hp;
            if(!hp || !hp.isActiveAndEnabled || hp.CurrentHP<=0) { label.Show(false); continue; }
            var point=camera.WorldToScreenPoint(hp.transform.position+Vector3.up*1.95f);
            bool bar=PlusSettings.Bars && (PlusSettings.ShowFull || hp.CurrentHP<hp.MaxHP);
            int y=Mathf.RoundToInt(point.y)+3+(bar ? Mathf.RoundToInt(6*scale)+2 : 0);
            if(point.z<near || point.z>=far || point.x<0 || point.x>=width || y<0 || y+h>height) {
                label.Show(false);
                continue;
            }
            label.Show(true);
            if(label.number.fontSize!=size) {
                label.number.fontSize=size;
                label.plate.sizeDelta=new Vector2(Mathf.Max(h,Mathf.Ceil(label.number.preferredWidth)+10),h);
            }
            float w=label.plate.sizeDelta.x;
            float x=Mathf.Round(Mathf.Clamp(point.x,w*.5f,width-w*.5f));
            var box=new Rect(x-w*.5f,y,w,h);
            // Stagger close neighbours by at most two rows.
            for(int j=0;j<i && box.y<y+2*(h+1) && box.y+2*h+1<height;j++) {
                if(!labels[j].visible || !box.Overlaps(labels[j].bounds)) continue;
                box.y+=h+1;
                j=-1;
            }
            label.bounds=box;
            var pos=new Vector2(x,box.y);
            if(label.plate.anchoredPosition!=pos) label.plate.anchoredPosition=pos;
        }
        DrawOrders(camera,scale);
    }

    void OnDestroy() {
        if(canvas) Destroy(canvas.gameObject);
        if(pill) Destroy(pill);
        if(texture) Destroy(texture);
    }
}
