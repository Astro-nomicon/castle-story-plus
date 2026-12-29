using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.Networking;

public static partial class PlusSettings {
    const string Key="CastleStoryPlus.";
    public static bool Bars=Read("Bars",true);
    public static bool ShowFull=Read("Full",true);
    static bool online=Read("Online",true);
    static bool ru {get{return Application.systemLanguage==SystemLanguage.Russian;}}
    static bool Read(string name,bool value){return PlayerPrefs.GetInt(Key+name,value?1:0)!=0;}
    static void Save(string key,bool value){
        PlayerPrefs.SetInt(Key+key,value?1:0);
        PlayerPrefs.Save();
        Refresh();
    }
    public static void ToggleBars(){Bars=!Bars;Save("Bars",Bars);}
    static void ToggleFull(){if(Bars){ShowFull=!ShowFull;Save("Full",ShowFull);}}
    static void ToggleOnline(){online=!online;Save("Online",online);}
    public static void Network(ConnectionConfig config){
        if(!online || config==null)return;
        config.DisconnectTimeout=12000;
        Debug.Log("[CastleStoryPlus] DisconnectTimeout=12000 ms");
    }

    static GameObject root, panel, open;
    internal static bool IsOpen {get{return panel && panel.activeInHierarchy;}}
    static Button barsButton,fullButton,networkButton;
    static GameObject hudPage;
    static Button hudButton,positionButton;
    static readonly Button[] resources=new Button[ResourceHUD.names.Length];
    static readonly string[] english={"Logs","Planks","Stone","Bricks","Iron ore","Iron ingots","Fabric","Rope","Plants","Glass","Gears","Orange crystals","Sentinel ward","Healing ward","Capture ward","Pylon ward","Wooden bolts","Iron bolts"};
    static void RefreshHud(){
        Row(hudButton,L("Resource panel","Панель ресурсов"),ResourceHUD.visible);
        positionButton.GetComponentInChildren<Text>(true).text=L("Row ","Ряд ")+(ResourceHUD.row+1)+" / 4";
        for(int i=0;i<resources.Length;i++){
            int bit=1<<i;
            resources[i].interactable=ResourceHUD.mask!=bit;
            Row(resources[i],L(english[i],ResourceHUD.names[i]),(ResourceHUD.mask&bit)!=0);
        }
    }
    static void SaveHud(){ResourceHUD.SaveSettings();RefreshHud();}
    static void BuildHud(){
        ResourceHUD.LoadSettings();
        hudButton=Action(Rect(panel.transform,"HUD", -102,-44,344,48),"",()=>{
            ResourceHUD.visible=!ResourceHUD.visible;SaveHud();
        });
        Action(Rect(panel.transform,"Configure",176,-44,196,48),L("Configure","Настроить"),()=>hudPage.SetActive(true));
        hudPage=Rect(panel.transform,"Resources",0,0,660,536);
        hudPage.AddComponent<Image>().color=new Color32(17,26,34,255);
        Label(Rect(hudPage.transform,"Title",0,229,610,44),L("Resource panel","Панель ресурсов"),26).color=new Color32(255,208,64,255);
        for(int i=0;i<resources.Length;i++){
            int bit=1<<i;
            var button=Action(Rect(hudPage.transform,"Item"+i,i%2==0?-155:155,180-42*(i/2),302,38),"",()=>{
                if(ResourceHUD.mask!=bit){ResourceHUD.mask^=bit;SaveHud();}
            });
            button.GetComponentInChildren<Text>().fontSize=18;
            resources[i]=button;
        }
        positionButton=Action(Rect(hudPage.transform,"Position",-155,-215,302,46),"",()=>{
            ResourceHUD.row=(ResourceHUD.row+1)%4;SaveHud();
        });
        Action(Rect(hudPage.transform,"Back",155,-215,302,46),L("Back","Назад"),()=>hudPage.SetActive(false));
        RefreshHud();
        hudPage.SetActive(false);
    }
    static Font font;
    static int frame=-1;
    static bool general;
    static string L(string english,string russian){return ru?russian:english;}
    static GameObject Rect(Transform parent,string name,float x,float y,float width,float height){
        var go=new GameObject(name,typeof(RectTransform));
        var r=(RectTransform)go.transform;
        r.SetParent(parent,false);
        r.anchorMin=r.anchorMax=r.pivot=new Vector2(.5f,.5f);
        r.anchoredPosition=new Vector2(x,y);
        r.sizeDelta=new Vector2(width,height);
        return go;
    }
    static Text Label(GameObject go,string message,int size){
        var child=Rect(go.transform,"Label",0,0,0,0);
        var r=(RectTransform)child.transform;
        r.anchorMin=Vector2.zero; r.anchorMax=Vector2.one;
        r.offsetMin=new Vector2(10,0);r.offsetMax=new Vector2(-10,0);
        var text=child.AddComponent<Text>();
        text.font=font;text.fontSize=size;text.text=message;
        text.alignment=TextAnchor.MiddleCenter;text.raycastTarget=false;
        text.color=Color.white;
        return text;
    }
    static Button Action(GameObject go,string title,UnityAction click){
        var img=go.AddComponent<Image>();img.color=new Color32(54,73,88,255);
        var b=go.AddComponent<Button>();b.targetGraphic=img;
        b.onClick.AddListener(click);
        Label(go,title,20);
        return b;
    }
    static void Row(Button b,string title,bool value){
        var label=b.GetComponentInChildren<Text>(true);
        label.text=(value?"[X]   ":"[  ]   ")+title;
        label.alignment=TextAnchor.MiddleLeft;
        label.color=!b.interactable?Color.gray:value?(Color)new Color32(255,208,64,255):Color.white;
    }
    static void Refresh(){
        if(!root)return;
        fullButton.interactable=Bars;
        Row(barsButton,L("Health bars for my Bricktrons","Полоски здоровья своих бриктронов"),Bars);
        Row(fullButton,L("Show bars at full health","Показывать при полном здоровье"),ShowFull);
        Row(networkButton,L("Online saves: 12 s disconnect timeout","Сетевые сохранения: тайм-аут 12 секунд"),online);
    }
    static void Build(){
        if(root)return;
        font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        root=new GameObject("Castle Story Plus",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        var c=root.GetComponent<Canvas>();c.renderMode=RenderMode.ScreenSpaceOverlay;c.sortingOrder=31000;
        var scaler=root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1280,720);
        scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
        open=Rect(root.transform,"Plus",0,0,245,44);
        var pos=(RectTransform)open.transform;pos.anchorMin=pos.anchorMax=pos.pivot=new Vector2(1,0);
        pos.anchoredPosition=new Vector2(-24,82);
        Action(open,"Castle Story Plus   [F10]",TogglePanel);
        panel=Rect(root.transform,"Settings",0,0,600,458);
        panel.AddComponent<Image>().color=new Color32(17,26,34,252);
        Label(Rect(panel.transform,"Title",0,187,560,46),"Castle Story Plus",27).color=new Color32(255,208,64,255);
        barsButton=Action(Rect(panel.transform,"Bars",0,124,548,48),"",ToggleBars);
        fullButton=Action(Rect(panel.transform,"Full",0,68,548,48),"",ToggleFull);
        networkButton=Action(Rect(panel.transform,"Online",0,12,548,48),"",ToggleOnline);
        Label(Rect(panel.transform,"Note",0,-112,552,74),
            L("Enable the timeout on host and clients before connecting. Display settings are local and saved immediately.",
              "Включите тайм-аут у хоста и клиентов до подключения. Настройки интерфейса сохраняются сразу у каждого игрока."),17);
        Action(Rect(panel.transform,"Done",148,-182,252,46),L("Done","Готово"),TogglePanel);
        Action(Rect(panel.transform,"Orders",-129,-182,290,46),L("Faction orders","Управление фракцией"),OpenOrders);
        BuildHud();
        BuildOrders();
        panel.SetActive(false);open.SetActive(general);
        Refresh();
    }
    public static void Enter(){general=true;Build();open.SetActive(!panel.activeSelf);}
    public static void Leave(){general=false;if(root){open.SetActive(false);panel.SetActive(false);}}
    public static void Hotkey(){
        if(frame==Time.frameCount)return;
        frame=Time.frameCount;
        if(ordersPage && ordersPage.activeInHierarchy)RefreshOrders();
        if(Input.GetKeyDown(KeyCode.F10))TogglePanel();
        else if(panel && panel.activeSelf && Input.GetKeyDown(KeyCode.Escape))TogglePanel();
    }
    static void TogglePanel(){Build();hudPage.SetActive(false);ordersPage.SetActive(false);panel.SetActive(!panel.activeSelf);open.SetActive(general && !panel.activeSelf);Refresh();}
}

// The host can unspawn a projectile before the local client drains its
// queued impact event. Leave the first warning intact for each connection.
public static class HostProjectileLog {
    static System.WeakReference owner;
    static float next;
    static int repeats;

    public static bool Allow(object localConnection,uint netId){
        if(localConnection==null || !NetworkServer.active)return true;
        float now=Time.realtimeSinceStartup;
        if(owner==null || !object.ReferenceEquals(owner.Target,localConnection)){
            owner=new System.WeakReference(localConnection);
            repeats=0;
            next=now+10f;
            return true;
        }
        repeats++;
        if(now>=next){
            Debug.LogWarning("[CastleStoryPlus] Missing local KinematicProjectile.EventHitTarget repeats="+
                repeats+" last netId="+netId);
            repeats=0;
            next=now+10f;
        }
        return false;
    }
}

