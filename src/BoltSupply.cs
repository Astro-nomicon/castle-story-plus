using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using Brix.Game.AI;
using TransferInstruction = Brix.Game.AI.InstructionType.LaborInstruction<UnityEngine.GameObject>;
using Key = Brix.External.Factories.Factory.AssetKey;
using Brix.Game.AI.Nodes;
using Brix.Game.Components;
using Brix.Game.Components.CatapultSpace;
using Brix.Game.Semantique;
using Motus.Behavior;
using LuaRecipe = Brix.Lua.LuaCrafting.LuaRecipe;

public sealed class BoltSupply : NetworkBehaviour
{
    const LuaRecipe Wood = (LuaRecipe)PlusRecipes.WoodBolts, IronBolts = (LuaRecipe)PlusRecipes.IronBolts;
    internal static RecipeInfo wood, iron;
    static readonly List<BoltSupply> sources = new List<BoltSupply>();
    internal static void StoredBolts(Brix.Game.Faction faction,out int wooden,out int ironCount)
    {
        wooden=ironCount=0;
        foreach(var s in sources){
            if(!s || !s.depot || !s.isActiveAndEnabled || s.count<=0)continue;
            var store=s.stock;
            if(!store || !store.affiliation || store.affiliation.faction!=faction)continue;
            // Transfers debit the source at delivery. Hide the carried bolt at pickup.
            int amount=s.OnShelf;
            if(s.kind==BoltKind.Wood)wooden+=amount;
            else if(s.kind==BoltKind.Iron)ironCount+=amount;
        }
    }
    int OnShelf {get{return Math.Max(0,count-(picked?1:0));}}
    public bool depot;
    BoltKind filter;
    GameObject display;
    bool picked,manual;
    Labor collecting;
    Interaction manualHands;
    static TransferInstruction transfer;
    static readonly Dictionary<Labor,BoltSupply> held=new Dictionary<Labor,BoltSupply>();
    static BoltSupply HeldBy(Labor worker){
        BoltSupply s;
        if(NetworkServer.active)return held.TryGetValue(worker,out s)?s:null;
        if(!worker)return null;
        var id=worker.GetComponent<NetworkIdentity>();
        if(id)foreach(var depot in sources)
            if(depot && depot.manual && depot.hauler==id.netId)return depot;
        return null;
    }
    internal static bool Holding(Labor worker){return HeldBy(worker)!=null;}
    internal bool ReadyOnBench {get{return !depot && count>0 && !picked;}}
    internal bool CanHandle(Labor w){
        if(!isActiveAndEnabled || !w || !w.isActiveAndEnabled ||
           stock.affiliation.faction!=w.affiliation.faction || !w.recepteur.IsEmpty())return false;
        var from=HeldBy(w);
        if(!depot)return ReadyOnBench && (!collecting || collecting==w) && !from && BallistaCrew.Free(w);
        if(from==this)return true;
        if(courier || picked)return false;
        if(from)return Accepts(from.kind);
        return count>0 && BallistaCrew.Free(w);
    }
    public static OrderPackage<Labor> StationOrder(CraftingStation station,Labor w){
        var s=station.GetComponent<BoltSupply>();
        if(!s || !s.ReadyOnBench)return station.GetContextualAction(w);
        if(!s.CanHandle(w))return null;
        return Order.Package.OfGameObject<Labor>(MoveInstruction(),station.gameObject,Labor.DecisionSource.User);
    }
    public static TransferInstruction TransferOrder(TransferInstruction normal,Recepteur receiver,Labor w){
        var s=receiver.GetComponent<BoltSupply>();
        if(!s || !s.depot || (!s.Reserved && !Holding(w)))return normal;
        return MoveInstruction();
    }
    static TransferInstruction MoveInstruction(){
        if(transfer==null)transfer=new TransferInstruction("CSP_MoveBolt",
            Brix.UI.Icons.IconKey.FromString("CSP_AnyBolt"),MoveBolt);
        return transfer;
    }
    static TransferInstruction loadRack;
    internal static bool CanUnload(Labor w,BallistaRack rack){
        var from=HeldBy(w);
        return from && from.manual && from.picked && from.count>0 && w.isActiveAndEnabled &&
            w.Operable==null && w.recepteur.IsEmpty() && from.stock.affiliation.faction==w.affiliation.faction &&
            rack && rack.isActiveAndEnabled && rack.FreeSlots>0 &&
            rack.GetComponent<CatapultOperations>().affiliation.faction==w.affiliation.faction;
    }
    internal static void Unload(Labor w,BallistaRack rack){
        if(!NetworkServer.active || !CanUnload(w,rack))return;
        if(loadRack==null)loadRack=new TransferInstruction("CSP_LoadRack",
            Brix.UI.Icons.IconKey.FromString("CSP_AnyBolt"),LoadRack);
        w.AssignToIdle();
        loadRack.Send(w,rack.gameObject,Labor.DecisionSource.User);
    }
    static Node LoadRack(Labor w,GameObject obj){
        var rack=obj ? obj.GetComponent<BallistaRack>() : null;
        if(!NetworkServer.active || !CanUnload(w,rack))return Node.Empty;
        var source=HeldBy(w);
        var id=rack.GetComponent<NetworkIdentity>().netId;
        return Node.Sequence
            .Do((Func<StaticNode>)(()=>NavigationNodes.RunToExactly(w,Location.LeadingTo(rack.transform.position,3,true))))
            .Do((Func<bool>)(()=>{
                // Another courier may have filled the last slot while we walked.
                // Keep the bolt in hand unless this exact rack accepts it.
                if(!w || !source || HeldBy(w)!=source || source.courier!=w ||
                   !CanUnload(w,rack) || rack.GetComponent<NetworkIdentity>().netId!=id ||
                   !rack.TryStore(source.kind))return false;
                source.count--;
                source.ReleaseManual();
                return true;
            })).ToNode;
    }
    static Node MoveBolt(Labor w,GameObject obj){
        var dest=obj ? obj.GetComponent<BoltSupply>() : null;
        if(!NetworkServer.active || !dest || !dest.CanHandle(w))return Node.Empty;
        var from=HeldBy(w);
        return Node.Sequence
            .Do((Func<bool>)(()=>{
                if(!dest || !w || !dest.CanHandle(w) || HeldBy(w)!=from)return false;
                if(!dest.depot){
                    // Supersede an automatic trip before it reaches the bench.
                    dest.collecting=w;
                    dest.courier=null;
                }
                return true;
            }))
            .Do((Func<StaticNode>)(()=>NavigationNodes.RunToExactly(w,Location.LeadingTo(dest.transform.position,2,true))))
            .Do((Func<bool>)(()=>{
                if(!dest || !w || !dest.CanHandle(w) || HeldBy(w)!=from)return false;
                if(from){
                    if(from!=dest){
                        dest.kind=from.kind;
                        dest.count++;
                        from.count--;
                        dest.Changed();
                    }
                    from.ReleaseManual();
                    return true;
                }
                var hands=w.GetComponent<Interaction>();
                var prop=Ballista.carried[(int)dest.kind-1];
                if(!hands || prop==null)return false;
                dest.courier=w;
                dest.manualHands=hands;
                dest.hauler=w.GetComponent<NetworkIdentity>().netId;
                dest.picked=dest.manual=true;
                held[w]=dest;
                cargo[hands]=prop;
                dest.Changed();
                hands.UpdateCarrying();
                return true;
            }))
            .Finally(()=>{if(dest && dest.collecting==w)dest.collecting=null;}).ToNode;
    }
    void ReleaseManual(){
        if(!manual)return;
        if(!ReferenceEquals(courier,null))held.Remove(courier);
        var hands=manualHands;
        manualHands=null;
        if(!ReferenceEquals(hands,null))cargo.Remove(hands);
        manual=picked=false;
        courier=null;
        hauler=default(NetworkInstanceId);
        if(isActiveAndEnabled){Lock();Changed();}
        if(hands && hands.isActiveAndEnabled)hands.UpdateCarrying();
    }
    NetworkInstanceId hauler;
    static readonly Dictionary<Interaction,Key> cargo=new Dictionary<Interaction,Key>();
    public static Key CarryProp(Key normal,Interaction worker){
        Key prop;
        return normal==null && cargo.TryGetValue(worker,out prop)?prop:normal;
    }
    Recepteur stock { get {return GetComponent<Recepteur>();} }
    int Capacity {get{return depot ? stock.BaseCapacity.Value(new PlankBlock()) : 1;}}
    BoltKind kind;
    int count;
    Labor courier;
    float retry;

    // Lua inspects an existing prefab for recipe previews. Only the output step
    // is intercepted, after Recipe.Finish has consumed the actual ingredients.
    static RecipeInfo SingleBolt(RecipeInfo preview, bool metal)
    {
        var icon = Brix.UI.Icons.IconKey.FromString(metal ? "CSP_IronBolt" : "CSP_WoodBolt");
        var maker = new RecipeMaker { Creates = preview.Creates, Work = preview.work,
            Icon = icon, Drawing = icon, QteCreated = 1, DropOnCompletion = true };
        maker.With(new PlankBlock(), metal ? 2 : 3);
        if (metal) maker.With(new Iron(), 1);
        return maker.Make();
    }

    public static void Register(ref Dictionary<LuaRecipe,List<RecipeInfo>> forward,
        ref Dictionary<RecipeInfo,LuaRecipe> reverse)
    {
        if (wood == null) wood = SingleBolt(CookBook.Bow, false);
        if (iron == null) iron = SingleBolt(CookBook.CrossbowWeapon, true);
        forward[Wood] = new List<RecipeInfo> { wood };
        forward[IronBolts] = new List<RecipeInfo> { iron };
        reverse[wood] = Wood;
        reverse[iron] = IronBolts;
    }

    public static string Menu(string code, string path)
    {
        if (path.EndsWith("/LUI/Meta/Meta_Operable.lua", StringComparison.OrdinalIgnoreCase))
            return code.Replace("Recipe.LanternWard }", "Recipe.LanternWard, Recipe.WoodBolts }")
                .Replace("Recipe.BearTrap }", "Recipe.BearTrap, Recipe.IronBolts }");
        if (path.EndsWith("/LUI/Data/Data_Recipe.lua", StringComparison.OrdinalIgnoreCase))
            return code.Replace("local info = Crafting.GetRecipeInfo(recipe)",
                "local info = Crafting.GetRecipeInfo(recipe)\nif recipe == Recipe.WoodBolts or recipe == Recipe.IronBolts then info.output = {} end");
        if (!path.EndsWith("/LUI/Meta/Meta_Recipe.lua", StringComparison.OrdinalIgnoreCase)) return code;
        bool ru = Application.systemLanguage == SystemLanguage.Russian;
        string label = ru ? "Деревянный болт" : "Wooden bolt";
        string metal = ru ? "Железный болт" : "Iron bolt";
        string info = ru ? "Бриктрон заберёт болты для баллисты из мастерской." : "A Bricktron collects the bolts here for the ballista.";
        return code.Replace("return _t",
            "_t:Add(Recipe.WoodBolts, {Name = ||\"" + label + "\", Info = ||\"" + info + "\", Icon = ||IconKeys.CSP_WoodBolt:Get64()})\n" +
            "_t:Add(Recipe.IronBolts, {Name = ||\"" + metal + "\", Info = ||\"" + info + "\", Icon = ||IconKeys.CSP_IronBolt:Get64()})\nreturn _t");
    }

    public static bool Produce(Recipe recipe, Recepteur output)
    {
        if (wood == null || (recipe.Info != wood && recipe.Info != iron)) return false;
        var station = output.GetComponent<CraftingStation>();
        var preview=station.GetComponentInChildren<RecipeDisplay>();
        if(preview)BallistaUI.HideCraft(preview);
        Restore(station, Save(station) + recipe.Info.QtyCreated);
        return true;
    }

    // A trip reserves stock but only unloading debits it. Saves during a trip
    // therefore keep the entire shipment at the station exactly once.
    public static int Save(CraftingStation station)
    {
        var source = station.GetComponent<BoltSupply>();
        return source ? source.count : 0;
    }

    public static void Restore(CraftingStation station, int amount)
    {
        var source = station.GetComponent<BoltSupply>();
        if (!source && amount <= 0) return;
        if (!source) source = station.gameObject.AddComponent<BoltSupply>();
        source.kind = station.GetType().Name == "MachineShop" ? BoltKind.Iron : BoltKind.Wood;
        source.count = Math.Max(0,amount);
        source.Changed();
    }
    public static bool Blocked(Component labor){
        var s=labor.GetComponent<BoltSupply>();
        return s && s.count>(s.picked?1:0);
    }
    public static string SaveDepot(Recepteur obj){
        var s=obj.GetComponent<BoltSupply>();
        return s && s.depot ? (int)s.kind+","+s.count+","+(int)s.filter : null;
    }
    public static void RestoreDepot(Recepteur obj,string data){
        if(string.IsNullOrEmpty(data))return;
        var s=obj.GetComponent<BoltSupply>();
        if(!s || !s.depot)return;
        var a=data.Split(',');
        int k,c,f;
        if(a.Length!=3 || !int.TryParse(a[0],out k)|| !int.TryParse(a[1],out c)|| !int.TryParse(a[2],out f)
            || k<0||k>2||c<0||f<0||f>2||(c>0&&k==0))return;
        s.kind=(BoltKind)k;s.filter=(BoltKind)f;s.count=c;s.Changed();
    }
    internal bool Selected(BoltKind k){return filter==k;}
    internal void Filter(BoltKind k){
        if(!depot || courier || sorting)return;
        filter=filter==k?BoltKind.Empty:k;
        if(filter!=BoltKind.Empty && stock.ExclusiveRessource!=null)stock.DoExcludeAll();
        Lock();
        Changed();
    }
    bool Reserved {get{return depot && (filter!=BoltKind.Empty || count>0 || courier);}}
    public static void ReserveCapacity(Recepteur receiver){
        var s=receiver.GetComponent<BoltSupply>();
        if(!s || !s.Reserved)return;
        receiver.CurrentCapacity.Clear();
        receiver.BaseCapacityWithExclusions.Clear();
    }
    void Lock(){
        if(!depot)return;
        if(Reserved){
            if(!stock.ExcludeAll && stock.ExclusiveRessource==null)stock.DoExcludeAll();
            ReserveCapacity(stock);
        }
        else if(stock.ExclusiveRessource!=null)stock.ResetDescriptions();
        else stock.ClearExclusions();
    }
    void OnEnable(){if(!sources.Contains(this))sources.Add(this);}
    void Start(){
        if(NetworkServer.active && depot && (count>0 || filter!=BoltKind.Empty))Lock();
        if(count>0)Show();
    }
    void LateUpdate(){
        if(!NetworkServer.active)return;
        if(manual && (!courier || !courier.isActiveAndEnabled || !manualHands ||
           courier.GetComponent<NetworkIdentity>().netId!=hauler ||
           !courier.recepteur.IsEmpty() || courier.Operable!=null ||
           courier.affiliation.faction!=stock.affiliation.faction))ReleaseManual();
        if(Reserved && !stock.ExcludeAll){
            // Selecting a native type on a bolt pile supersedes its old bolt filter.
            if(stock.ExclusiveRessource!=null){
                if(filter!=BoltKind.Empty){filter=BoltKind.Empty;Changed();if(!Reserved)Lock();}
            }else Lock();
        }
        if(depot && Time.time>=reviewAt){
            reviewAt=Time.time+1f;
            bool wrong=WrongContents(stock);
            if(wrong!=misplaced){
                misplaced=wrong;
                if(wrong)cleanup.Add(this);else cleanup.Remove(this);
            }
        }
    }
    void OnDisable(){
        if(manual && NetworkServer.active)ReleaseManual();
        manual=false;
        sources.Remove(this);
        cleanup.Remove(this);
        misplaced=false;sorting=collecting=null;reviewAt=0;
        count=0;filter=kind=BoltKind.Empty;courier=null;retry=0;picked=false;
        if(display)Destroy(display);
    }
    public override void OnStartServer(){BallistaNetwork.EnsureHandler();}
    public override bool OnSerialize(NetworkWriter w,bool initial){
        if(!initial){w.WritePackedUInt32(syncVarDirtyBits);if(syncVarDirtyBits==0)return false;}
        w.Write(count);w.Write((byte)kind);w.Write((byte)filter);w.Write((byte)(manual?2:picked?1:0));w.Write(hauler);
        return true;
    }
    public override void OnDeserialize(NetworkReader r,bool initial){
        if(!initial && r.ReadPackedUInt32()==0)return;
        count=r.ReadInt32();kind=(BoltKind)r.ReadByte();filter=(BoltKind)r.ReadByte();byte carrying=r.ReadByte();picked=carrying!=0;manual=carrying==2;hauler=r.ReadNetworkId();
        Show();
    }
    void Changed(){
        if(NetworkServer.active){
            if(Reserved)Lock();
            SetDirtyBit(1);
        }
        Show();
    }
    static BallistaRack Template(){
        var key=new Brix.External.Factories.Factory.AssetKey("ObjetsDynamiques","CSP_Ballista");
        return Brix.External.Factories.Factory.Peek(key).GetComponent<BallistaRack>();
    }
    internal Vector3? bench;
    internal static void OnBench(Transform bolt,Mesh mesh,Vector3 surface,BoltKind type){
        bolt.localRotation=Quaternion.AngleAxis(type==BoltKind.Iron?180f:90f,Vector3.up)*Quaternion.AngleAxis(-2.3f,Vector3.forward);
        bolt.localScale=Vector3.one*.48f;
        float bottom=float.PositiveInfinity;
        foreach(var v in mesh.vertices)bottom=Mathf.Min(bottom,(bolt.localRotation*(v-mesh.bounds.center)).y);
        bolt.localPosition=surface-.48f*(bolt.localRotation*mesh.bounds.center+Vector3.up*bottom);
    }
    Bounds PalletDeck(){
        var deck=new Bounds(Vector3.zero,new Vector3(2,0,2));
        float best=0;
        foreach(var f in GetComponentsInChildren<MeshFilter>(true)){
            if(!f.sharedMesh || f.name=="Bolt" || f.GetComponentInParent<Recepteur>()!=stock)continue;
            var b=f.sharedMesh.bounds;
            var toLocal=transform.worldToLocalMatrix*f.transform.localToWorldMatrix;
            var local=new Bounds(toLocal.MultiplyPoint3x4(b.center),Vector3.zero);
            for(int i=0;i<8;i++)local.Encapsulate(toLocal.MultiplyPoint3x4(new Vector3(
                (i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z)));
            float area=local.size.x*local.size.z;
            if(area<1 || area>5 || local.size.y<.01f || local.size.y>.6f || area<=best)continue;
            best=area;
            deck=local;
        }
        return deck;
    }
    void Show(){
        if(display)Destroy(display);
        int n=OnShelf;
        if(n<=0)return;
        display=Bundle(transform,Template(),kind,Math.Min(n,depot?Capacity:1));
        if(!depot){
            var item=display.transform.GetChild(0);
            var flat=Template().variants[(int)kind-1];
            item.GetComponent<MeshFilter>().sharedMesh=flat;
            OnBench(item,flat,bench??Vector3.up*.89f,kind);
            return;
        }
        var pallet=PalletDeck();
        var mesh=Template().variants[(int)kind-1];
        var bounds=mesh.bounds;
        int rows=1;
        while(rows*(rows+1)/2<Math.Max(1,Capacity))rows++;
        float scale=Mathf.Min(.62f,.93f*pallet.size.x/bounds.size.x,
            .94f*pallet.size.z/(rows*bounds.size.z));
        var pile=display.transform;
        pile.localScale=Vector3.one*scale;
        pile.localPosition=new Vector3(pallet.center.x,pallet.max.y,pallet.center.z);
        // The point is wider than the tail. Rest both ends on the pallet.
        var slope=Quaternion.AngleAxis(-2.3f,Vector3.forward);
        float bottom=float.PositiveInfinity;
        foreach(var v in mesh.vertices)bottom=Mathf.Min(bottom,(slope*(v-bounds.center)).y);
        int index=0;
        for(int layer=0;layer<rows && index<pile.childCount;layer++){
            int width=rows-layer;
            for(int j=0;j<width && index<pile.childCount;j++){
                // Fill each row from its centre before starting the next one.
                int column=(width-1)/2+((j&1)==0 ? -j/2 : (j+1)/2);
                var bolt=pile.GetChild(index++);
                bolt.GetComponent<MeshFilter>().sharedMesh=mesh;
                bolt.localRotation=slope;
                // The diamond heads touch at half their height in staggered rows.
                bolt.localPosition=new Vector3(0,layer*bounds.extents.y-bottom,
                    (column-(width-1)*.5f)*bounds.size.z)-slope*bounds.center;
            }
        }
    }
    internal static GameObject Bundle(Transform worker, BallistaRack rack, BoltKind kind, int carried)
    {
        var bundle = new GameObject("Ballista bolts");
        bundle.transform.SetParent(worker, false);

        for (int i = 0; i < carried; i++) {
            var bolt = new GameObject("Bolt");
            bolt.transform.SetParent(bundle.transform, false);
            var mesh = rack.variants[12+(int)kind-1];
            bolt.AddComponent<MeshFilter>().sharedMesh = mesh;
            bolt.AddComponent<MeshRenderer>().sharedMaterial = rack.slots[6].GetComponent<MeshRenderer>().sharedMaterial;
            bolt.transform.localPosition = new Vector3(0,.15f*(i/4),carried==1?0f:.18f*(i%4-1.5f)) - mesh.bounds.center;
        }
        return bundle;
    }

    public static Node Fetch(CatapultOperations gun,Labor worker){return Node.Empty;}
    static Brix.Game.AI.InstructionType.LaborInstruction delivery;
    public static OrderPackage<Labor> Delivery(Labor worker){
        if(!NetworkServer.active || !BallistaCrew.Free(worker) || Route(worker,false)==null)return null;
        if(delivery==null)delivery=new Brix.Game.AI.InstructionType.LaborInstruction("CSP_Bolts",
            Brix.UI.Icons.IconKey.FromString("CSP_WoodBolt"),w=>Route(w,true)??Node.Empty);
        return Order.Package.Of<Labor>(delivery,Labor.DecisionSource.Project);
    }
    // The score is subtracted from the ordinary travel distance. Keep all
    // vanilla bonuses within a tier, including the preference for partial stacks.
    const float DedicatedBonus=16384f;
    public static float StorageBonus(Recepteur receiver,Ressource item){
        float score=receiver.StoreDistanceBonusFor(item);
        var only=receiver.ExclusiveRessource;
        if(only!=null && item!=null && only.GetType()==item.GetType() && !receiver.IsExcluding(item)){
            var s=receiver.GetComponent<BoltSupply>();
            if(s && s.depot)score+=DedicatedBonus;
        }
        return score;
    }
    public static float PickupBonus(Recepteur receiver){
        float score=receiver.PickupDistanceBonus();
        if(receiver.ExclusiveRessource!=null || receiver.ExcludeAll){
            var s=receiver.GetComponent<BoltSupply>();
            if(s && s.WrongContents(receiver))score+=DedicatedBonus;
        }
        return score;
    }
    bool WrongContents(Recepteur receiver){
        if(!depot || receiver.IsEmpty())return false;
        if(filter!=BoltKind.Empty || count>0)return true;
        var only=receiver.ExclusiveRessource;
        if(only==null)return false;
        var item=receiver.FirstResource();
        return item!=null && only.GetType()!=item.GetType() && receiver.IsExcluding(item);
    }
    bool Available(Labor worker){
        return isActiveAndEnabled && !courier && !collecting && retry<=Time.time && stock && stock.affiliation.faction==worker.affiliation.faction;
    }
    bool WrongBolts {get{return depot && count>0 && (stock.ExclusiveRessource!=null ||
        (filter!=BoltKind.Empty && filter!=kind));}}
    bool Accepts(BoltKind k){
        return depot && !sorting && !WrongBolts && count<Capacity && stock.IsEmpty() && (count>0?kind==k:
            filter!=BoltKind.Empty?filter==k:!stock.HasExclusions() && !stock.ExcludeAll);
    }
    static readonly List<BoltSupply> cleanup=new List<BoltSupply>();
    Labor sorting;
    bool misplaced;
    float reviewAt;
    Node ClearStock(Labor w,GameObject item){
        bool acquired=false;
        return Node.Sequence
            .Do((Func<bool>)(()=>{
                if(!this || !w || !item || sorting || !Available(w) || !WrongContents(stock) ||
                    !stock.Carries(item) || !BallistaCrew.Free(w))return false;
                sorting=w;
                acquired=true;
                return true;
            }))
            .Do((Func<StaticNode>)(()=>PickUpNode.GoPickUp(w,item.GetComponent<GameComponent>(),-1)))
            .Do((Func<StaticNode>)(()=>StoreNode.GoStoreInBestStorage(w)))
            .Finally(()=>{
                if(acquired && this && sorting==w){
                    sorting=null;
                    retry=Time.time+2f;
                }
            }).ToNode;
    }
    static Node Tidy(Labor w,bool run){
        foreach(var s in cleanup){
            if(!s || s.sorting || !s.Available(w) || !s.WrongContents(s.stock))continue;
            GameObject item;
            if(!s.stock.FirstObject(out item) || !item || !w.recepteur.HasRoomFor(item))continue;
            var dest=w.BestRecepteurToStore(item);
            if(!dest || dest==s.gameObject)continue;
            var receiver=dest.GetComponent<Recepteur>();
            if(!receiver || !receiver.HasRoomFor(item))continue;
            return run?s.ClearStock(w,item):Node.Empty;
        }
        return null;
    }
    bool CanReuseFor(BoltKind outgoing){
        return depot && count==1 && kind!=outgoing && stock.IsEmpty() &&
            stock.ExclusiveRessource==null && (filter==BoltKind.Empty || filter==outgoing);
    }
    struct ExchangePlan {
        public BoltSupply supply,back;
        public BallistaRack gun;
        public void Consider(BallistaRack rack){
            if(!supply || rack.ReturnKind==BoltKind.Empty)return;
            if(!gun || Vector3.Distance(supply.transform.position,rack.transform.position) <
                       Vector3.Distance(supply.transform.position,gun.transform.position))gun=rack;
        }
        public float PlanReturn(Labor w){
            if(!gun)return float.MaxValue;
            var outgoing=gun.ReturnKind;
            float best=float.MinValue;
            BoltSupply reuse=null;
            foreach(var d in sources){
                if(!d || !d.depot || !d.Available(w) || d.sorting)continue;
                if(d.kind==gun.Preferred && d.CanReuseFor(outgoing))reuse=d;
                if(!d.Accepts(outgoing))continue;
                int tier=d.filter==outgoing?2:d.count>0?1:0;
                float rank=tier*DedicatedBonus-Vector3.Distance(gun.transform.position,d.transform.position);
                if(rank>best){best=rank;back=d;}
            }
            if(!back && reuse)back=supply=reuse;
            if(!back)return float.MaxValue;
            return Vector3.Distance(w.transform.position,supply.transform.position)+
                Vector3.Distance(supply.transform.position,gun.transform.position)+
                Vector3.Distance(gun.transform.position,back.transform.position);
        }
    }
    static Node Route(Labor w,bool run){
        // Keep one available source per type, so the search is linear in the
        // number of depots and guns. Empty a misplaced stack or unblock a bench first.
        BoltSupply woodSource=null,ironSource=null;
        float woodScore=float.MinValue,ironScore=float.MinValue;
        var pos=w.transform.position;
        foreach(var s in sources){
            if(!s || s.count<=0 || s.sorting || !s.Available(w))continue;
            float score=(s.WrongBolts?2:s.depot?0:1)*DedicatedBonus-Vector3.Distance(pos,s.transform.position);
            if(s.kind==BoltKind.Wood && score>woodScore){woodScore=score;woodSource=s;}
            if(s.kind==BoltKind.Iron && score>ironScore){ironScore=score;ironSource=s;}
        }
        if(!woodSource && !ironSource)return Tidy(w,run);
        // Full racks use the same finished bolts as normal deliveries.
        // PlanReturn still reserves a pallet for the displaced bolt.
        var woodPlan=new ExchangePlan{ supply=woodSource };
        var ironPlan=new ExchangePlan{ supply=ironSource };
        BallistaRack gun=null;
        BoltSupply source=null,dest=null;
        float best=float.MinValue;
        foreach(var rack in BallistaRack.All){
            if(!rack || !rack.isActiveAndEnabled || rack.Carrier ||
                rack.GetComponent<CatapultOperations>().affiliation.faction!=w.affiliation.faction)continue;
            if(rack.FreeSlots==0){
                if(rack.Preferred==BoltKind.Wood)woodPlan.Consider(rack);
                if(rack.Preferred==BoltKind.Iron)ironPlan.Consider(rack);
                continue;
            }
            var candidate=rack.Preferred==BoltKind.Wood && woodSource ? woodSource :
                rack.Preferred==BoltKind.Iron && ironSource ? ironSource :
                woodScore>=ironScore ? woodSource : ironSource;
            int tier=candidate.kind==rack.Preferred?2:rack.Preferred==BoltKind.Empty?1:0;
            float score=tier*DedicatedBonus-Vector3.Distance(candidate.transform.position,rack.transform.position);
            if(score>best){best=score;source=candidate;gun=rack;}
        }
        // Consider both directions independently: one return depot may be full.
        if(!gun || source.kind!=gun.Preferred){
            float woodDistance=woodPlan.PlanReturn(w);
            float ironDistance=ironPlan.PlanReturn(w);
            var plan=woodDistance<ironDistance?woodPlan:ironPlan;
            if(plan.back)return run?plan.supply.Trip(w,null,plan.gun,plan.back):Node.Empty;
        }
        if(gun)return run?source.Trip(w,null,gun):Node.Empty;
        // Never bounce ordinary stock between two unfiltered pallets.
        for(int i=0;i<2;i++){
            var s=i==0?woodSource:ironSource;
            if(!s || (s.depot && !s.WrongBolts))continue;
            foreach(var d in sources){
                if(!d || d==s || !d.depot || !d.Available(w) || !d.Accepts(s.kind))continue;
                int tier=(s.depot?3:0)+(d.filter==s.kind?2:d.count>0?1:0);
                float score=tier*DedicatedBonus-Vector3.Distance(s.transform.position,d.transform.position);
                if(score>best){best=score;source=s;dest=d;}
            }
        }
        if(dest)return run?source.Trip(w,dest,null):Node.Empty;
        return Tidy(w,run);
    }
    Node Trip(Labor w,BoltSupply dest,BallistaRack rack,BoltSupply back=null){
        bool exchange=!ReferenceEquals(back,null),returning=false,booked=false;
        var incoming=kind;
        var outgoing=exchange ? rack.ReturnKind : BoltKind.Empty;
        GameObject bundle=null;
        Interaction hands=null;
        bool delivered=false;
        Func<bool> valid=()=>this && w && !manual && isActiveAndEnabled && count>0 && courier==w &&
            stock.affiliation.faction==w.affiliation.faction &&
            ((dest && dest.courier==w && dest.stock.affiliation.faction==w.affiliation.faction) ||
             (rack && rack.Carrier==w && rack.GetComponent<CatapultOperations>().affiliation.faction==w.affiliation.faction));
        Action<BoltKind> showCargo=k=>{
            if(bundle)Destroy(bundle);
            var prop=Ballista.carried[(int)k-1];
            if(hands && prop!=null){
                cargo[hands]=prop;
                hands.UpdateCarrying();
            }else{
                bundle=Bundle(w.transform,Template(),k,1);
                bundle.transform.localPosition=new Vector3(0,.72f,.53f);
                bundle.transform.localRotation=Quaternion.AngleAxis(90f,Vector3.up);
                bundle.transform.localScale=Vector3.one*.46f;
            }
            if(rack)rack.GetComponent<BallistaNetwork>().Carry(w.gameObject,k,1);
        };
        var trip=Node.Sequence
            .Do((Func<bool>)(()=>{
                if(!this || !w || !Available(w) || count<=0)return false;
                if(exchange){
                    if(!rack || rack.Carrier || rack.ReturnKind!=outgoing || outgoing==BoltKind.Empty ||
                       (!depot && !ReadyOnBench) || kind!=incoming || rack.Preferred!=incoming ||
                       !back || !back.Available(w) || (back==this ? !CanReuseFor(outgoing) : !back.Accepts(outgoing)))return false;
                    rack.Carrier=w;
                    back.courier=w;
                    booked=true;
                    back.Lock();
                }
                else if(dest && dest.Available(w) && dest.Accepts(kind)){dest.courier=w;dest.Lock();}
                else if(rack && !rack.Carrier && rack.FreeSlots>0)rack.Carrier=w;
                else return false;
                courier=w;
                return valid();
            }))
            .Do((Func<StaticNode>)(()=>NavigationNodes.RunToExactly(w,Location.LeadingTo(transform.position,2,true))))
            .Do((Func<bool>)(()=>{
                if(!valid())return false;
                picked=true;hauler=w.GetComponent<NetworkIdentity>().netId;Changed();
                hands=w.GetComponent<Interaction>();
                showCargo(kind);
                return true;
            }))
            .Do((Func<StaticNode>)(()=>NavigationNodes.RunToExactly(w,Location.LeadingTo(dest?dest.transform.position:rack.transform.position,rack?3:2,true))))
            .Do((Func<bool>)(()=>{
                if(!valid())return false;
                if(exchange){
                    if(!rack || rack.Preferred!=incoming || kind!=incoming)return false;
                    if(rack.FreeSlots>0){
                        // The gun fired while we walked: fill the new vacancy instead.
                        if(!rack.TryStore(kind))return false;
                        count--;delivered=true;
                        return true;
                    }
                    if(!back || !back.isActiveAndEnabled || back.courier!=w ||
                       back.stock.affiliation.faction!=w.affiliation.faction || !back.stock.IsEmpty() ||
                       back.stock.ExclusiveRessource!=null || (back.filter!=BoltKind.Empty && back.filter!=outgoing) ||
                       (back==this ? !CanReuseFor(outgoing) : back.count>=back.Capacity ||
                        (back.count>0 && back.kind!=outgoing)))return false;
                    if(!rack.Exchange(incoming,outgoing))return false;
                    // Commit both sides together. While the worker walks back, the
                    // returned bolt is saved at its destination but hidden from the pile.
                    count--;
                    back.kind=outgoing;
                    back.count++;
                    back.picked=true;
                    back.hauler=hauler;
                    returning=delivered=true;
                    if(back!=this){
                        picked=false;
                        if(!depot)courier=null;
                        Changed();
                    }
                    back.Changed();
                    showCargo(outgoing);
                    return true;
                }
                if(dest && dest.count<dest.Capacity && dest.stock.IsEmpty() && !dest.WrongBolts &&
                   dest.stock.ExclusiveRessource==null && (dest.filter==BoltKind.Empty || dest.filter==kind)){
                    dest.kind=kind;dest.count++;dest.Changed();
                }else if(!rack || !rack.TryStore(kind))return false;
                count--;delivered=true;
                return true;
            }));
        if(exchange)trip=trip.Do((Func<StaticNode>)(()=>returning && back && back.courier==w ?
            NavigationNodes.RunToExactly(w,Location.LeadingTo(back.transform.position,2,true)):Node.Empty));
        return trip.Finally(()=>{
                if(bundle)Destroy(bundle);
                if(booked && back && back!=this && back.courier==w){
                    back.courier=null;
                    back.picked=false;
                    back.Lock();back.Changed();
                }
                bool resetHands=!ReferenceEquals(hands,null) && cargo.Remove(hands);
                if(rack && rack.Carrier==w){rack.Carrier=null;rack.GetComponent<BallistaNetwork>().Carry(null,BoltKind.Empty,0);}
                if(dest && dest.courier==w){dest.courier=null;dest.Lock();}
                if(this && !manual && courier==w){
                    courier=null;picked=false;
                    if(!delivered)retry=Time.time+5;
                    Lock();Changed();
                }
                if(resetHands && hands && hands.isActiveAndEnabled)hands.UpdateCarrying();
            }).ToNode;
    }
}
