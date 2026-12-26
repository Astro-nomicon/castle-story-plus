using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.Networking;

public static class PlusSettings {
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
    static Button barsButton,fullButton,networkButton;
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
        panel=Rect(root.transform,"Settings",0,0,600,402);
        panel.AddComponent<Image>().color=new Color32(17,26,34,252);
        Label(Rect(panel.transform,"Title",0,159,560,46),"Castle Story Plus",27).color=new Color32(255,208,64,255);
        barsButton=Action(Rect(panel.transform,"Bars",0,96,548,48),"",ToggleBars);
        fullButton=Action(Rect(panel.transform,"Full",0,40,548,48),"",ToggleFull);
        networkButton=Action(Rect(panel.transform,"Online",0,-16,548,48),"",ToggleOnline);
        Label(Rect(panel.transform,"Note",0,-84,552,74),
            L("Enable on the host and all clients before connecting. Applies to the entire match. Changes are saved immediately.",
              "Включите у хоста и всех клиентов до подключения. Действует весь матч. Настройки сохраняются сразу."),17);
        Action(Rect(panel.transform,"Done",0,-154,230,46),L("Done","Готово"),TogglePanel);
        panel.SetActive(false);open.SetActive(general);
        Refresh();
    }
    public static void Enter(){general=true;Build();open.SetActive(!panel.activeSelf);}
    public static void Leave(){general=false;if(root){open.SetActive(false);panel.SetActive(false);}}
    public static void Hotkey(){
        if(frame==Time.frameCount)return;
        frame=Time.frameCount;
        if(Input.GetKeyDown(KeyCode.F10))TogglePanel();
        else if(panel && panel.activeSelf && Input.GetKeyDown(KeyCode.Escape))TogglePanel();
    }
    static void TogglePanel(){Build();panel.SetActive(!panel.activeSelf);open.SetActive(general && !panel.activeSelf);Refresh();}
}

