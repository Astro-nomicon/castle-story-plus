using System.Collections.Generic;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.UI;

public static partial class PlusSettings {
    public static string CrewTerm(string key){
        if((key=="##task_idle" || key=="##task_idle_info") && RtsMode.LocalEnabled())
            return key=="##task_idle" ? L("General workers","Разнорабочие") :
                L("Right-click to return selected workers to production, hauling, cleanup and repair.",
                  "ПКМ возвращает выбранных рабочих к производству, перевозкам, уборке и ремонту.");
        return Brix.Utils.I2Helper.TryGet(key);
    }
    static GameObject ordersPage;
    static Button economy,localStock,less,more;
    static Text distanceLabel,help;
    static int displayed;
    static void OpenOrders(){ordersPage.SetActive(true);displayed=-2;RefreshOrders();}
    static void BuildOrders(){
        ordersPage=Rect(panel.transform,"Orders page",0,0,660,554);
        ordersPage.AddComponent<Image>().color=new Color32(17,26,34,255);
        var parent=ordersPage.transform;
        Label(Rect(parent,"Title",0,232,600,46),L("Faction orders","Управление фракцией"),26).color=new Color32(255,208,64,255);
        economy=Action(Rect(parent,"RTS",0,164,580,46),"",()=>ChangeRule(1));
        localStock=Action(Rect(parent,"Local",0,102,580,46),"",()=>ChangeRule(2));
        less=Action(Rect(parent,"Less",-248,39,84,44),"−",()=>ChangeRule(-16));
        more=Action(Rect(parent,"More",248,39,84,44),"+",()=>ChangeRule(16));
        distanceLabel=Label(Rect(parent,"Distance",0,39,396,46),"",20);
        Label(Rect(parent,"Block size",0,-9,596,36),
            L("One standard stone block is 2 units long.","Длина стандартного каменного блока — 2 единицы."),16)
            .color=new Color32(178,198,207,255);
        help=Label(Rect(parent,"Help",0,-114,602,154),"",17);
        Action(Rect(parent,"Return",0,-229,262,46),L("Back","Назад"),()=>ordersPage.SetActive(false));
        ordersPage.SetActive(false);
    }
    static void ChangeRule(int key){
        RtsNetwork.Change(key);
        RefreshOrders();
    }
    static void RefreshOrders(){
        var faction=RtsMode.Local;
        int value=faction?RtsMode.Rules(faction):-1;
        if(displayed==value)return;
        displayed=value;
        int bits=faction?value:0;
        bool active=(bits&1)!=0, local=(bits&2)!=0;
        economy.interactable=localStock.interactable=faction!=null;
        Row(economy,L("Manual work assignments (RTS)","Ручное назначение рабочих (RTS)"),active);
        Row(localStock,L("Local logistics","Локальная логистика"),local);
        int distance=(bits>>4)*10;
        if(distance==0)distance=40;
        less.interactable=local && distance>10;
        more.interactable=local && distance<120;
        distanceLabel.text=L("Range  ·  ","Дальность  ·  ")+distance+L(" units ("," ед. (")+
            (distance/2)+L(" blocks)"," блоков)");
        distanceLabel.color=local?Color.white:Color.gray;
        help.text=!faction ?
            L("Start a match to change your faction's orders. Spectators cannot edit them.",
              "Управление доступно в матче после выбора фракции. Наблюдатели не могут изменить эти правила.") :
            L("Shared with your faction and saved with this map.\n",
              "Общие правила для твоей фракции. Сохраняются на карте.\n")+
            (active ? L("Shift + RMB queues orders. F + RMB attacks on the way.\nRight-click General workers to return units to general duties.\n",
                        "Shift + ПКМ добавляет приказ. F + ПКМ — движение с атакой.\nПКМ по группе «Разнорабочие» возвращает рабочих в неё.\n") :
                      L("Workers choose their projects automatically.\n","Рабочие самостоятельно выбирают проекты.\n"))+
            (local ? L("Automatic pickups and deliveries stay within range of the worksite.",
                       "Рабочие ищут материалы и сдают добычу в радиусе от места работы.") :
                     L("Automatic deliveries have no distance limit.","Ограничение дальности для перевозок выключено."));
    }
}

public sealed partial class GroupLabels {
    static readonly string[] russian={"","Ждёт приказа","Разнорабочий","Строительство","Ремонт","Уборка","Сбор ресурсов","Карьер","Туннель","Ландшафт","Производство","Баллиста","Катапульта","Задание","Прямой приказ","Посадка леса","Вывоз брёвен"};
    static readonly string[] english={"","Awaiting orders","General worker","Construction","Repair","Cleanup","Harvest","Quarry","Tunnel","Landscaping","Production","Ballista","Catapult","Project","Direct order","Planting trees","Hauling logs"};
    static readonly string[] ruReason={"","Нет материалов","Нет пути","Нет места на складе","Цели заняты","Нет снарядов","Ожидание цели","Идёт обработка","Нет рецептов","Заняты руки","Нет доступных целей","В бою","Правка задания","Путь перекрыт","Выполняет приказ","Доставка","Ждёт места для посадки","Ждёт вывоза брёвен"};
    static readonly string[] enReason={"","Needs supplies","No path","No storage space","Targets busy","Out of ammo","Awaiting target","Processing","No recipes","Hands full","No available targets","In combat","Editing","Blocked path","Working","Hauling","Waiting for planting space","Waiting for logs to be moved"};
    List<GameObject> selection=new List<GameObject>();
    readonly List<Badge> orders=new List<Badge>();
    int used;
    float orderTime;
    static float checkTime;
    internal static void EnsureOrders(){
        if(Time.realtimeSinceStartup<checkTime)return;
        checkTime=Time.realtimeSinceStartup+.3f;
        if(!RtsMode.LocalEnabled())return;
        var s=UIGameSelector.instance;
        if(s && !s.GetComponent<GroupLabels>())s.gameObject.AddComponent<GroupLabels>();
    }
    void RefreshOrders(){
        if(Time.realtimeSinceStartup<orderTime)return;
        orderTime=Time.realtimeSinceStartup+.20f;
        used=0;
        // GetSelectedOfType appends to the supplied list.
        selection.Clear();
        if(RtsMode.LocalEnabled() && UIGameSelector.instance){
            UIGameSelector.GetSelectedOfType(ref selection,SelectionType.Unit);
            bool ru=Application.systemLanguage==SystemLanguage.Russian;
            foreach(var go in selection){
                if(!go || !Affiliation.BelongsToMe(go))continue;
                var w=go.GetComponent<Labor>();
                if(!w)continue;
                int value=RtsNetwork.Read(w);
                if(value==0)continue;
                var hp=go.GetComponent<BricktronDamageReceiver>();
                if(!hp)continue;
                if(!canvas)Prepare();
                if(used==orders.Count){
                    var badge=Make();
                    badge.number.gameObject.name="RTS assignment";
                    orders.Add(badge);
                }
                var label=orders[used++];
                label.hp=hp;
                if(label.mask==value)continue;
                label.mask=value;
                int job=value&255, reason=value>>8;
                var jobs=ru?russian:english;
                var states=ru?ruReason:enReason;
                label.number.text=jobs[job]+(reason==0?"":"\n"+states[reason]);
                bool waiting=reason>0 && reason!=RtsMode.Working && reason!=RtsMode.Deliver;
                label.number.color=waiting ? new Color32(255,196,98,255) : new Color32(255,232,155,255);
                label.number.fontSize=0;
            }
        }
        for(int i=used;i<orders.Count;i++){orders[i].hp=null;orders[i].Show(false);}
    }
    void DrawOrders(Camera cam,float scale){
        int size=Mathf.RoundToInt(14*scale);
        for(int i=0;i<used;i++){
            var item=orders[i];
            if(!item.hp || item.hp.CurrentHP<=0){item.Show(false);continue;}
            var pt=cam.WorldToScreenPoint(item.hp.transform.position+Vector3.up*1.95f);
            if(pt.z<cam.nearClipPlane || pt.z>=cam.farClipPlane || pt.x<0 || pt.x>Screen.width || pt.y<0 || pt.y>Screen.height){
                item.Show(false);continue;
            }
            item.Show(true);
            if(item.number.fontSize!=size){
                item.number.fontSize=size;
                item.plate.sizeDelta=new Vector2(Mathf.Ceil(item.number.preferredWidth)+16,
                    (item.mask>255 ? 2 : 1)*(size+3)+6);
            }
            var dim=item.plate.sizeDelta;
            float x=Mathf.Clamp(pt.x,dim.x*.5f,Screen.width-dim.x*.5f);
            // Leave room for the native nameplate below both lines.
            float offset=34*scale+(item.mask>255 ? size+3 : 0);
            var box=new Rect(x-dim.x*.5f,pt.y+Mathf.Round(offset),dim.x,dim.y);
            int steps=0;
            for(int j=0;j<i && steps<4;j++){
                if(!orders[j].visible || !box.Overlaps(orders[j].bounds))continue;
                box.y=orders[j].bounds.yMax+2;
                j=-1;steps++;
            }
            box.y=Mathf.Min(box.y,Screen.height-dim.y);
            item.bounds=box;
            item.plate.anchoredPosition=new Vector2(Mathf.Round(x),Mathf.Round(box.y));
        }
    }
}
