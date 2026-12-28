using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Brix.External.Factories;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.Legacy;
using Brix.UI.Icons;
using Button = Brix.Legacy.PieContenu.Bouton;

public sealed class BallistaUI : MonoBehaviour
{
    static bool Russian { get { return Application.systemLanguage == SystemLanguage.Russian; } }
    static string Name { get { return Russian ? "Баллиста" : "Ballista"; } }
    // BrixUpdate asks for the name every tick. Keep only the last label on
    // each rack, without retaining its operator or other scene objects.
    internal struct TagCache
    {
        string text;
        int crew, count;
        byte flags;
        bool ru;
        BoltKind loaded;
        internal string Read(BallistaRack rack,BallistaAim aim,int status)
        {
            if(text!=null && crew==status && count==rack.Count && loaded==rack.Loaded &&
               flags==aim.Flags && ru==Russian)return text;
            crew=status;count=rack.Count;loaded=rack.Loaded;flags=aim.Flags;ru=Russian;
            string operatorText=crew==2?"1/1":crew==1?Text("идёт","coming"):"0/1";
            string chamber=loaded==BoltKind.Empty?Text("пусто","empty"):Ammo(loaded);
            return text=" "+Name+" · "+Mode(aim)+" · "+operatorText+
                Text(" · Заряд "," · Loaded ")+chamber+" · "+count+"/6";
        }
    }
    public static string NameTag(CatapultOperations gun)
    {
        var rack=gun.GetComponent<BallistaRack>();
        var worker=gun.Operator;
        return rack.label.Read(rack,gun.GetComponent<BallistaAim>(),rack.AtControls(worker)?2:worker?1:0);
    }

    public static void RegisterRadius(Dictionary<Factory.AssetKey,float> radii){
        radii[new Factory.AssetKey("ObjetsDynamiques","CSP_Ballista")]=radii[ObjetsDynamiques.Catapulte];
    }

    static void Queue(RecipeInfo recipe)
    {
        if (recipe != null) typeof(Instructions).GetMethod("OrderRecipe", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[]{1, new[]{recipe}});
    }

    static string Text(string ru,string en){return Russian?ru:en;}
    static string Mode(BallistaAim aim){
        return (aim.Auto?Text("Авто","Auto"):aim.Tracking?Text("Враг","Enemy"):
            aim.FixedPoint?Text("Точка","Point"):Text("Ручной","Manual"))+
            (aim.Running?Text(" · вкл"," · on"):Text(" · стоп"," · off"));
    }
    static string Ammo(BoltKind k){
        return k==BoltKind.Wood?Text("дерево","wood"):k==BoltKind.Iron?Text("железо","iron"):Text("любые","any");
    }
    static Button ActionButton(string key,IconKey icon,string label,string info,Action action){
        var sprite=icon.Get64();
        return new Button{nom="CSP_"+key,size=42,color=Color.white,sprite=sprite,titre=label,tooltip=info,accept=action};
    }
    static T Find<T>(object obj) where T:Component {
        var c=obj as Component;
        var go=c?c.gameObject:obj as GameObject;
        return go?go.GetComponentInParent<T>():null;
    }
    public static void Wheel(PieContenu.Menu menu, Dictionary<string,Button> buttons, Button hole)
    {
        var rack=Find<BallistaRack>(menu.objet);
        var depot=Find<BoltSupply>(menu.objet);
        Brix.Game.AI.Labor worker=null;
        if(menu.sujets!=null)foreach(var subject in menu.sujets){
            if(!rack)rack=Find<BallistaRack>(subject);
            if(!depot)depot=Find<BoltSupply>(subject);
            if(!worker)worker=Find<Brix.Game.AI.Labor>(subject);
        }
        Button target,assign;
        buttons.TryGetValue("CatapultSetTarget",out target);
        buttons.TryGetValue("Catapult_AssignTo",out assign);
        bool cat=false;
        for(int i=0;i<menu.boutons.Count;i++){
            var b=menu.boutons[i];
            if(b!=null && b!=hole && (b==target || b==assign || (b.nom!=null && b.nom.StartsWith("Catapult") && b.nom!="Catapult")))cat=true;
        }
        if(cat && rack && Brix.Game.Affiliation.BelongsToMe(rack.gameObject)){
            var net=rack.GetComponent<BallistaNetwork>();
            var aim=rack.GetComponent<BallistaAim>();
            var gun=rack.GetComponent<CatapultOperations>();
            var items=menu.boutons;
            var state=Mode(aim)+(aim.HasTarget?"":Text(" · нет цели"," · no target"));
            menu.titre=state;
            items.Clear();
            items.Add(ActionButton("Auto",IconKey.FromString("CSP_Auto"),Text("Авто","Automatic"),state+"\n"+Text("Цель с наибольшим HP","Highest HP target"),()=>net.Order(BallistaOrder.Auto)));
            items.Add(ActionButton("Manual",IconKeys._UI_Target,Text("Точка или враг","Point or enemy"),Text("Обстрел · 10–60 · затем Пуск","Repeat fire · 10–60 · then Start"),aim.Pick));
            items.Add(ActionButton("Start",IconKeys._UI_Play,Text("Пуск","Start"),string.Empty,delegate{
                if(!aim.HasOrder)aim.Pick();else net.Order(BallistaOrder.Begin);
            }));
            items.Add(ActionButton("Stop",IconKeys._Hold_Fire,Text("Стоп","Stop"),string.Empty,()=>net.Order(BallistaOrder.Stop)));
            items.Add(ActionButton("Priority",IconKey.FromString(rack.Preferred==BoltKind.Empty?"CSP_AnyBolt":rack.Preferred==BoltKind.Iron?"CSP_IronBolt":"CSP_WoodBolt"),
                Text("Приоритет","Priority"),rack.Preferred==BoltKind.Empty?Text("Любые болты","Any bolts"):
                    rack.Preferred==BoltKind.Wood?Text("Деревянные","Wooden bolts"):Text("Железные","Iron bolts"),()=>net.Order(BallistaOrder.Priority)));
            if(!rack.AtControls(gun.Operator))items.Add(ActionButton("Crew",IconKeys._Operator,
                worker?Text("Занять место","Operate"):gun.Operator?Text("Повторить приказ","Retry"):Text("Назначить оператора","Assign operator"),
                worker?state:Text("Позвать свободного рабочего","Call a free worker"),delegate{
                if(!worker){net.Order(BallistaOrder.Staff);return;}
                var user=Brix.Game.User.LocalUser;
                if(user && rack)user.GetComponent<Brix.Game.Network.UNetCatapult>().CallCmdAssignWorker(rack.gameObject,worker.gameObject);
            }));
            if(gun.Operator)items.Add(ActionButton("Leave",IconKeys._Recall_Workers,Text("Снять оператора","Dismiss operator"),
                Text("Освободить рабочего","Release worker"),()=>net.Order(BallistaOrder.Leave)));
            Button destroy;
            if(worker && buttons.TryGetValue("Break Object",out destroy))items.Add(destroy);
            return;
        }
        Extend(menu.boutons, buttons, hole,depot);
    }
    static Button Storage(BoltSupply depot,BoltKind k){
        return ActionButton("Store"+k,IconKey.FromString(k==BoltKind.Wood?"CSP_WoodBolt":"CSP_IronBolt"),
            (depot && depot.Selected(k)?"✓ ":"")+Text("Болты · ","Bolts · ")+Ammo(k),
            Text("Повторный выбор снимает фильтр","Select again to reset"),()=>BallistaNetwork.StoreOrder(depot,k));
    }
    static void Extend(Classeur<Button> items, Dictionary<string,Button> buttons, Button hole,BoltSupply depot)
    {
        Button cat, ward, trap;
        buttons.TryGetValue("Catapult",out cat);
        buttons.TryGetValue("Queue Vision Ward",out ward);
        buttons.TryGetValue("Queue Bear Trap",out trap);
        for (int i=0; i<items.Count; i++) {
            var item=items[i];
            if (item==null || item==hole) continue;
            if (item.submenu!=null) Extend(item.submenu,buttons,hole,depot);
            Button plank;
            if(buttons.TryGetValue("ExclusionPlank",out plank) && item==plank){
                for(int n=0;n<items.Count;n++)if(items[n]!=null && items[n].nom=="CSP_StoreWood")return;
                int added=0;
                for(int j=0;j<items.Count && added<2;j++)if(items[j]==hole){
                    items.RemoveAt(j);items.Insert(j,Storage(depot,++added==1?BoltKind.Wood:BoltKind.Iron));
                }
                while(added<2)items.Add(Storage(depot,++added==1?BoltKind.Wood:BoltKind.Iron));
                continue;
            }
            if (item!=cat && item!=ward && item!=trap) continue;
            bool build=item==cat, wood=item==ward;
            var key=build ? "CSP_Ballista" : wood ? "CSP_WoodBolt" : "CSP_IronBolt";
            if (i+1<items.Count && items[i+1]!=null && items[i+1].nom==key) continue;
            var icon=IconKey.FromString(key).Get64();
            var add=new Button { nom=key, size=item.size, color=item.color, sprite=icon, icone=icon.texture,
                titre=build ? Name : wood ? (Russian?"Деревянный болт":"Wooden bolt") : (Russian?"Железный болт":"Iron bolt"),
                tooltip=build ? (Russian?"Баллиста для стрельбы болтами":"Bolt-firing ballista") :
                    wood ? (Russian?"3 доски":"3 planks") : (Russian?"2 доски и 1 железный слиток":"2 planks and 1 iron ingot") };
            if (build) add.accept=delegate { Brix.Input.InputModeController.PlaceBlueprint(new Factory.AssetKey("Blueprints",key)); };
            else add.accept=delegate { Queue(wood ? BoltSupply.wood : BoltSupply.iron); };
            if (!build) for(int j=i+1;j<items.Count;j++) if(items[j]==hole){items.RemoveAt(j);break;}
            items.Insert(++i,add);
        }
    }

    GameObject model;
    public static void HideCraft(RecipeDisplay display)
    {
        var ui=display.GetComponent<BallistaUI>();
        if (ui && ui.model) ui.model.SetActive(false);
    }

    public static void Craft(RecipeDisplay display, RecipeInfo recipe, GameObject bow, GameObject crossbow)
    {
        if (recipe==null || (recipe!=BoltSupply.wood && recipe!=BoltSupply.iron)) return;
        var mount=recipe==BoltSupply.wood ? bow : crossbow;
        if (!mount || !mount.activeSelf) return;
        if(BoltSupply.Blocked(display)){mount.SetActive(false);return;}
        var rack=Factory.Peek(new Factory.AssetKey("ObjetsDynamiques","CSP_Ballista")).GetComponent<BallistaRack>();
        var ui=display.GetComponent<BallistaUI>() ?? display.gameObject.AddComponent<BallistaUI>();
        var mesh=rack.variants[recipe==BoltSupply.wood ? 0 : 1];
        if (!ui.model) {
            ui.model=new GameObject("Bolt display",typeof(MeshFilter),typeof(MeshRenderer));
            ui.model.layer=mount.layer;
        }
        var anchor=mount.GetComponentInChildren<Renderer>();
        if(!anchor || !anchor.sharedMaterial)return;
        var preview=ui.model.GetComponent<MeshRenderer>();
        preview.sharedMaterial=anchor.sharedMaterial;
        preview.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        ui.model.layer=anchor.gameObject.layer;
        var center=anchor ? anchor.bounds.center : mount.transform.position;
        if(anchor)center.y=anchor.bounds.min.y;
        mount.SetActive(false);
        var t=ui.model.transform;
        var station=display.GetComponentInParent<BoltSupply>();
        var root=station ? station.transform : mount.transform.parent;
        t.SetParent(root,false);
        if(station)station.bench=root.InverseTransformPoint(center);
        BoltSupply.OnBench(t,mesh,root.InverseTransformPoint(center),recipe==BoltSupply.iron?BoltKind.Iron:BoltKind.Wood);
        ui.model.GetComponent<MeshFilter>().sharedMesh=mesh;
        ui.model.SetActive(true);
    }
}
