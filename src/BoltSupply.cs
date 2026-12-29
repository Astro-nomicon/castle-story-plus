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
        foreach(var s in Stocked()){
            if(!s || !s.depot || !s.isActiveAndEnabled)continue;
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
        if(!worker)return null;
        BoltSupply source;
        if(NetworkServer.active)return held.TryGetValue(worker,out source)?source:null;
        var id=worker.GetComponent<NetworkIdentity>();
        if(id)foreach(var s in sources)
            if(s && ((s.manual && s.hauler==id.netId) ||
                (s.benchHands!=null && s.benchHands.Contains(id.netId))))return s;
        return null;
    }
    internal static bool Holding(Labor worker){return HeldBy(worker)!=null;}
    internal bool ReadyOnBench {get{return !depot && count>0 && !picked;}}
    internal bool CanHandle(Labor w){
        if(!isActiveAndEnabled || !w || !w.isActiveAndEnabled ||
           stock.affiliation.faction!=w.affiliation.faction || !w.recepteur.IsEmpty())return false;
        var from=HeldBy(w);
        if(!depot)return ReadyOnBench && (!collecting || collecting==w) && !from &&
            (BallistaCrew.Free(w) || (w.Operable is CraftingStation && w.Profession!=null &&
                (int)w.Profession.OccupationType==0));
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
        return from && (!from.depot || (from.manual && from.picked && from.count>0)) && w.isActiveAndEnabled &&
            w.Operable==null && w.recepteur.IsEmpty() && from.stock.affiliation.faction==w.affiliation.faction &&
            rack && rack.isActiveAndEnabled && rack.FreeSlots>0 &&
            rack.Operations.affiliation.faction==w.affiliation.faction;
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
                if(!w || !source || HeldBy(w)!=source ||
                   !CanUnload(w,rack) || rack.GetComponent<NetworkIdentity>().netId!=id ||
                   !rack.TryStore(source.kind))return false;
                source.Unloaded(w);
                return true;
            })).ToNode;
    }
    static Node MoveBolt(Labor w,GameObject obj){
        var dest=obj ? obj.GetComponent<BoltSupply>() : null;
        if(!NetworkServer.active || !dest || !dest.CanHandle(w))return Node.Empty;
        var from=HeldBy(w);
        Shipment claim=null;
        return Node.Sequence
            .Do((Func<bool>)(()=>{
                if(!dest || !w || !dest.CanHandle(w) || HeldBy(w)!=from)return false;
                if(!dest.depot){
                    // Supersede an automatic trip before it reaches the bench.
                    if(dest.booking!=null)dest.booking.Cancel();
                    claim=new Shipment(w);
                    dest.booking=claim;
                    dest.collecting=w;
                }
                return true;
            }))
            .Do((Func<StaticNode>)(()=>NavigationNodes.RunToExactly(w,Location.LeadingTo(dest.transform.position,2,true))))
            .Do((Func<bool>)(()=>{
                if(!dest || !w || !dest.CanHandle(w) || HeldBy(w)!=from ||
                   (!dest.depot && (claim==null || dest.booking!=claim || !claim.Valid)))return false;
                if(from){
                    if(from!=dest){
                        dest.kind=from.kind;
                        dest.count++;
                        dest.Changed();
                        from.Unloaded(w);
                    }
                    else from.ReleaseManual();
                    return true;
                }
                var hands=w.GetComponent<Interaction>();
                var prop=Ballista.carried[(int)dest.kind-1];
                if(!hands || prop==null)return false;
                if(dest.depot){
                    dest.courier=w;
                    dest.manualHands=hands;
                    dest.hauler=w.GetComponent<NetworkIdentity>().netId;
                    dest.picked=dest.manual=true;
                }else{
                    claim.hands=hands;
                    dest.TakeFromBench(claim);
                }
                held[w]=dest;
                cargo[hands]=prop;
                dest.Changed();
                hands.UpdateCarrying();
                return true;
            }))
            .Finally(()=>{if(dest && claim!=null && dest.booking==claim)dest.ClearBooking();}).ToNode;
    }
    void Unloaded(Labor worker){
        if(depot){count--;ReleaseManual();return;}
        for(int i=loads.Count-1;i>=0;i--)
            if(loads[i].worker==worker && loads[i].Manual){FinishManual(loads[i],true);return;}
    }
    void ReleaseManual(){
        bool server=NetworkServer.active;
        var hands=manualHands;
        if(server){
            if(!manual)return;
            if(!ReferenceEquals(courier,null))held.Remove(courier);
            if(!ReferenceEquals(hands,null))cargo.Remove(hands);
        }else{
            // Both maps are server-only. A trip can outlive shutdown without
            // running its Finally, so also drop any automatic cargo here.
            held.Clear();
            cargo.Clear();
        }
        manualHands=null;
        manual=picked=false;
        courier=null;
        hauler=default(NetworkInstanceId);
        if(!server)return;
        if(isActiveAndEnabled){Lock();Changed();}
        if(hands && hands.isActiveAndEnabled)hands.UpdateCarrying();
    }
    NetworkInstanceId hauler;
    static readonly Dictionary<Interaction,Key> cargo=new Dictionary<Interaction,Key>();
    public static Key CarryProp(Key normal,Interaction worker){
        Key prop;
        return normal==null && cargo.TryGetValue(worker,out prop)?prop:normal;
    }

    // A workbench has one output slot, not one courier. Once a worker leaves
    // with a bolt the next output must be independently collectible. Retain the
    // shipment at its origin only for cancellation and save/load accounting.
    sealed class Shipment {
        internal readonly Labor worker;
        readonly Brix.Game.AI.Task task;
        readonly NetworkIdentity identity;
        internal readonly NetworkInstanceId id;
        internal Interaction hands;
        internal Action cancel;
        internal Shipment(Labor w){
            worker=w;
            task=w.CurrentTask;
            identity=w.GetComponent<NetworkIdentity>();
            id=identity.netId;
        }
        internal bool Manual { get {return !ReferenceEquals(hands,null);} }
        internal bool Valid {get{
            return worker && worker.isActiveAndEnabled && identity && identity.netId==id &&
                (Manual || ReferenceEquals(task,worker.CurrentTask));
        }}
        internal void Cancel(){if(cancel!=null)cancel();}
    }
    Shipment booking;
    List<Shipment> loads;
    List<NetworkInstanceId> benchHands;
    void ClearBooking(){
        booking=null;
        collecting=courier=null;
    }
    void TakeFromBench(Shipment item){
        if(loads==null)loads=new List<Shipment>();
        loads.Add(item);
        if(item.Manual){
            if(benchHands==null)benchHands=new List<NetworkInstanceId>();
            benchHands.Add(item.id);
        }
        count--;
        ClearBooking();
    }
    void FinishManual(Shipment item,bool delivered){
        if(!loads.Remove(item))return;
        benchHands.Remove(item.id);
        held.Remove(item.worker);
        cargo.Remove(item.hands);
        if(!delivered)count++;
        if(isActiveAndEnabled)Changed();
        if(item.hands && item.hands.isActiveAndEnabled)item.hands.UpdateCarrying();
    }
    void CheckShipments(){
        if(booking!=null && !booking.Valid){
            booking.Cancel();
            ClearBooking();
        }
        if(loads==null)return;
        for(int i=loads.Count-1;i>=0;i--){
            var item=loads[i];
            if(item.Manual){
                if(!item.Valid || !item.hands || !item.worker.recepteur.IsEmpty() ||
                   item.worker.Operable!=null || item.worker.affiliation.faction!=stock.affiliation.faction)
                    FinishManual(item,false);
            }else if(!item.Valid)item.Cancel();
        }
    }
    void ClearShipments(){
        if(booking!=null){
            if(NetworkServer.active)booking.Cancel();
            ClearBooking();
        }
        if(loads!=null){
            if(NetworkServer.active)for(int i=loads.Count-1;i>=0;i--){
                var item=loads[i];
                if(item.Manual)FinishManual(item,false);else item.Cancel();
            }
            loads.Clear();
        }
        if(benchHands!=null)benchHands.Clear();
    }
    Recepteur receiver;
    Recepteur stock { get {
        if(!receiver)receiver=GetComponent<Recepteur>();
        return receiver;
    } }
    int Capacity {get{return depot ? stock.BaseCapacity.Value(typeof(PlankBlock)) : 1;}}
    BoltKind kind;
    // Only membership is cached. Rebuilding in registration order keeps the
    // tie-break for equidistant sources even when an empty bench refills.
    static readonly List<BoltSupply> stocked=new List<BoltSupply>();
    static bool stockedDirty;
    int amount;
    int count {
        get{return amount;}
        set{
            if((value>0)!=(amount>0))stockedDirty=true;
            amount=value;
        }
    }
    static List<BoltSupply> Stocked(){
        if(stockedDirty){
            stocked.Clear();
            foreach(var s in sources)if(s && s.count>0)stocked.Add(s);
            stockedDirty=false;
        }
        return stocked;
    }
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
        var source=station.GetComponent<BoltSupply>();
        Restore(station, (source ? source.count : 0) + recipe.Info.QtyCreated);
        return true;
    }

    // Old saves already count undelivered bolts in the station's balance.
    public static int Save(CraftingStation station)
    {
        var source = station.GetComponent<BoltSupply>();
        return source ? source.count+(source.loads==null ? 0 : source.loads.Count) : 0;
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
        var s=labor.GetComponentInParent<BoltSupply>();
        return s && s.ReadyOnBench;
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
    void OnEnable(){
        if(!sources.Contains(this))sources.Add(this);
        if(count>0)stockedDirty=true;
    }
    void Start(){
        if(NetworkServer.active && depot && (count>0 || filter!=BoltKind.Empty))Lock();
        // A snapshot can arrive before the pallet's renderers are ready.
        if(count>0){pileCapacity=-1;Show();}
    }
    void LateUpdate(){
        if(refreshPreview && Brix.Game.User.LocalUser){
            refreshPreview=false;
            var preview=GetComponentInChildren<RecipeDisplay>();
            if(preview)preview.FromStation(GetComponent<CraftingStation>());
        }
        if(!NetworkServer.active)return;
        CheckShipments();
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
        ClearShipments();
        ResetPreview();
        if(manual || !NetworkServer.active)ReleaseManual();
        sources.Remove(this);
        stocked.Remove(this);
        receiver=null;
        cleanup.Remove(this);
        misplaced=false;sorting=collecting=null;reviewAt=0;
        count=0;filter=kind=BoltKind.Empty;courier=null;retry=0;picked=false;
        if(display)Destroy(display);
        display=null;
    }
    public override void OnStartServer(){BallistaNetwork.EnsureHandler();}
    public override bool OnSerialize(NetworkWriter w,bool initial){
        if(!initial){w.WritePackedUInt32(syncVarDirtyBits);if(syncVarDirtyBits==0)return false;}
        // The extra IDs are needed only for explicit orders from a bench.
        // Automatic trips use the normal replicated tool for their visuals.
        int n=benchHands==null?0:benchHands.Count;
        w.Write(count);w.Write((byte)kind);w.Write((byte)filter);w.Write((byte)(n>0?3:manual?2:picked?1:0));w.Write(hauler);
        if(n>0){
            w.Write((ushort)n);
            foreach(var id in benchHands)w.Write(id);
        }
        return true;
    }
    public override void OnDeserialize(NetworkReader r,bool initial){
        if(!initial && r.ReadPackedUInt32()==0)return;
        count=r.ReadInt32();kind=(BoltKind)r.ReadByte();filter=(BoltKind)r.ReadByte();
        byte carrying=r.ReadByte();
        picked=carrying==1 || carrying==2;manual=carrying==2;hauler=r.ReadNetworkId();
        if(benchHands!=null)benchHands.Clear();
        if(carrying==3){
            int n=r.ReadUInt16();
            if(benchHands==null)benchHands=new List<NetworkInstanceId>();
            for(int i=0;i<n;i++)benchHands.Add(r.ReadNetworkId());
        }
        Show();
    }
    void Changed(){
        if(NetworkServer.active){
            if(Reserved)Lock();
            SetDirtyBit(1);
        }
        Show();
    }
    // Booking a courier alone changes no replicated field. If the trip was
    // cancelled before pickup, release the local reservation without a packet.
    void ReleaseCourier(){
        bool carried=picked;
        courier=null;
        picked=false;
        Lock();
        if(carried)Changed();
        else Show();
    }
    static BallistaRack Template(){
        var key=new Brix.External.Factories.Factory.AssetKey("ObjetsDynamiques","CSP_Ballista");
        return Brix.External.Factories.Factory.Peek(key).GetComponent<BallistaRack>();
    }
    internal Vector3? bench;
    // Mesh.vertices copies the entire bolt into a new managed array. Both
    // placements only need the lowest point of the rotated model.
    static readonly List<Vector3> boltVertices=new List<Vector3>();
    static float BoltBottom(Mesh mesh,Quaternion rotation,Vector3 center){
        mesh.GetVertices(boltVertices);
        float lowest=float.PositiveInfinity;
        for(int i=0;i<boltVertices.Count;i++)
            lowest=Mathf.Min(lowest,(rotation*(boltVertices[i]-center)).y);
        return lowest;
    }
    internal static void OnBench(Transform bolt,Mesh mesh,Vector3 surface,BoltKind type){
        bolt.localRotation=Quaternion.AngleAxis(type==BoltKind.Iron?180f:90f,Vector3.up)*Quaternion.AngleAxis(-2.3f,Vector3.forward);
        bolt.localScale=Vector3.one*.48f;
        var rotation=bolt.localRotation;
        var center=mesh.bounds.center;
        float bottom=BoltBottom(mesh,rotation,center);
        bolt.localPosition=surface-.48f*(rotation*center+Vector3.up*bottom);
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
    int pileCapacity,visible;
    BoltKind pileKind;
    float bottom;
    bool refreshPreview;
    void ResetPreview(){
        refreshPreview=false;
        if(depot)return;
        var preview=GetComponentInChildren<RecipeDisplay>(true);
        if(preview)BallistaUI.HideCraft(preview);
    }
    void Show(){
        int n=OnShelf;
        int capacity=n>0?Capacity:0;
        n=Math.Min(n,capacity);
        if(!depot && (n>0)!=(display!=null))refreshPreview=true;
        if(display && (pileKind!=kind || pileCapacity!=capacity || n<=0)){
            display.SetActive(false);
            Destroy(display);
            display=null;
        }
        if(n<=0)return;
        // A pickup and the following debit have the same visible count.
        // Keep the pile and toggle only the changed suffix of the pyramid.
        if(display){
            if(n==visible)return;
            var root=display.transform;
            int existing=root.childCount;
            for(int i=n;i<visible;i++)root.GetChild(i).gameObject.SetActive(false);
            for(int i=visible;i<n && i<existing;i++)root.GetChild(i).gameObject.SetActive(true);
            visible=n;
            if(n<=existing)return;
        }
        var rack=Template();
        var mesh=rack.variants[(int)kind-1];
        var material=rack.slots[6].GetComponent<MeshRenderer>().sharedMaterial;
        if(!display){
            display=new GameObject("Ballista bolts");
            display.transform.SetParent(transform,false);
            if(!depot){
                visible=n;pileKind=kind;pileCapacity=capacity;
                OnBench(AddBolt(display.transform,mesh,material),mesh,bench??Vector3.up*.89f,kind);
                return;
            }
        }
        var pile=display.transform;
        int first=pile.childCount;
        var bounds=mesh.bounds;
        int rows=1;
        while(rows*(rows+1)/2<capacity)rows++;
        var slope=Quaternion.AngleAxis(-2.3f,Vector3.forward);
        if(first==0){
            pileKind=kind;pileCapacity=capacity;
            var pallet=PalletDeck();
            float scale=Mathf.Min(.62f,.93f*pallet.size.x/bounds.size.x,
                .94f*pallet.size.z/(rows*bounds.size.z));
            pile.localScale=Vector3.one*scale;
            pile.localPosition=new Vector3(pallet.center.x,pallet.max.y,pallet.center.z);
            // The point is wider than the tail. Rest both ends on the pallet.
            bottom=BoltBottom(mesh,slope,bounds.center);
        }
        visible=n;
        int index=0;
        for(int layer=0;layer<rows && index<n;layer++){
            int width=rows-layer;
            for(int j=0;j<width && index<n;j++){
                if(index++<first)continue;
                // Fill each row from its centre before starting the next one.
                int column=(width-1)/2+((j&1)==0 ? -j/2 : (j+1)/2);
                var bolt=AddBolt(pile,mesh,material);
                bolt.localRotation=slope;
                // The diamond heads touch at half their height in staggered rows.
                bolt.localPosition=new Vector3(0,layer*bounds.extents.y-bottom,
                    (column-(width-1)*.5f)*bounds.size.z)-slope*bounds.center;
            }
        }
    }
    static Transform AddBolt(Transform parent,Mesh mesh,Material material){
        var bolt=new GameObject("Bolt");
        bolt.transform.SetParent(parent,false);
        bolt.AddComponent<MeshFilter>().sharedMesh=mesh;
        bolt.AddComponent<MeshRenderer>().sharedMaterial=material;
        return bolt.transform;
    }
    internal static GameObject Bundle(Transform worker, BallistaRack rack, BoltKind kind, int carried)
    {
        var bundle = new GameObject("Ballista bolts");
        bundle.transform.SetParent(worker, false);

        for (int i = 0; i < carried; i++) {
            var mesh = rack.variants[12+(int)kind-1];
            var bolt=AddBolt(bundle.transform,mesh,rack.slots[6].GetComponent<MeshRenderer>().sharedMaterial);
            bolt.localPosition = new Vector3(0,.15f*(i/4),carried==1?0f:.18f*(i%4-1.5f)) - mesh.bounds.center;
        }
        return bundle;
    }

    public static Node Fetch(CatapultOperations gun,Labor worker){return Node.Empty;}
    static Brix.Game.AI.InstructionType.LaborInstruction delivery,resupply;
    public static OrderPackage<Labor> Delivery(Labor worker,bool lowOnly=false){
        if(!NetworkServer.active || ((lowOnly || cleanup.Count==0) && Stocked().Count==0) ||
           !BallistaCrew.Free(worker) || Route(worker,false,lowOnly)==null)return null;
        if(lowOnly){
            // The rack may have been claimed since the offer. A higher-priority
            // trip must never turn into routine stock sorting or an exchange.
            if(resupply==null)resupply=new Brix.Game.AI.InstructionType.LaborInstruction("CSP_Resupply",
                Brix.UI.Icons.IconKey.FromString("CSP_WoodBolt"),
                w=>RtsMode.MayResupply(w) ? Route(w,true,true)??Node.Empty : Node.Empty);
            return Order.Package.Of<Labor>(resupply,Labor.DecisionSource.Project);
        }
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
        return Available(worker.affiliation.faction,Time.time);
    }
    bool Available(Brix.Game.Faction faction,float now){
        if(courier || collecting || retry>now || !isActiveAndEnabled)return false;
        var store=stock;
        return store && store.affiliation.faction==faction;
    }
    bool WrongBolts {get{return depot && count>0 && (stock.ExclusiveRessource!=null ||
        (filter!=BoltKind.Empty && filter!=kind));}}
    // Empty means either kind is allowed, but only on a successful check.
    bool TryDestination(out BoltKind only){
        only=count>0?kind:filter;
        if(!depot || sorting || WrongBolts || !stock.IsEmpty() || count>=Capacity)return false;
        return only!=BoltKind.Empty || !stock.HasExclusions();
    }
    bool Accepts(BoltKind k){
        BoltKind only;
        return TryDestination(out only) && (only==BoltKind.Empty || only==k);
    }
    static readonly List<BoltSupply> cleanup=new List<BoltSupply>();
    Labor sorting;
    bool misplaced;
    float reviewAt;
    Node ClearStock(Labor w,GameObject item,GameObject target){
        bool acquired=false;
        return Node.Sequence
            .Do((Func<bool>)(()=>{
                if(!this || !w || !item || sorting || !Available(w) || !WrongContents(stock) ||
                    !stock.Carries(item) || !BallistaCrew.Free(w) || !RtsMode.General(w))return false;
                sorting=w;
                acquired=true;
                return true;
            }))
            .Do((Func<StaticNode>)(()=>PickUpNode.GoPickUp(w,item.GetComponent<GameComponent>(),-1)))
            .Do((Func<Node>)(()=>target ? StoreNode.GoStoreIn(w,target.GetComponent<GameComponent>()) :
                StoreNode.GoStoreInBestStorage(w)))
            .Finally(()=>{
                if(acquired && this && sorting==w){
                    sorting=null;
                    retry=Time.time+2f;
                }
            }).ToNode;
    }
    static Node Tidy(Labor w,bool run){
        foreach(var s in cleanup){
            if(!s || s.sorting || !s.Available(w) || !s.WrongContents(s.stock) ||
                !RtsLogistics.Near(w,s.transform.position))continue;
            GameObject item;
            if(!s.stock.FirstObject(out item) || !item || !w.recepteur.HasRoomFor(item))continue;
            var dest=RtsLogistics.Storage(w,item,s);
            if(!dest || dest==s.gameObject)continue;
            var receiver=dest.GetComponent<Recepteur>();
            if(!receiver || !receiver.HasRoomFor(item))continue;
            return run?s.ClearStock(w,item,RtsMode.Radius(w)>0?dest:null):Node.Empty;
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
        public float score;
        public Vector3 start;
        public bool relocate;
        BoltKind outgoing;
        BoltSupply reuse;
        Vector3 gunPosition;
        float pickup,toGun,returnScore,toDepot;

        public void Source(BoltSupply s,Vector3 worker){
            bool wrong=s.WrongBolts;
            var p=s.transform.position;
            float distance=Vector3.Distance(worker,p);
            float rank=(wrong?2:s.depot?0:1)*DedicatedBonus-distance;
            if(rank<=score)return;
            supply=s;start=p;score=rank;pickup=distance;
            relocate=wrong || !s.depot;
        }
        public void Consider(BallistaRack rack,bool run){
            if(!supply || (!run && gun))return;
            var kind=rack.ReturnKind;
            if(kind==BoltKind.Empty)return;
            if(run){
                var p=rack.transform.position;
                float distance=Vector3.Distance(start,p);
                if(gun && distance>=toGun)return;
                gunPosition=p;toGun=distance;
            }
            gun=rack;outgoing=kind;
        }
        public bool ReturnTo(BoltSupply d,bool accepts,BoltKind only,bool run){
            if(!gun)return false;
            if(d.kind==gun.Preferred && d.CanReuseFor(outgoing)){
                reuse=d;
                return true;
            }
            if(!accepts || (only!=BoltKind.Empty && only!=outgoing))return false;
            if(!run)return true;
            float distance=Vector3.Distance(gunPosition,d.transform.position);
            float rank=(d.filter==outgoing?2:d.count>0?1:0)*DedicatedBonus-distance;
            if(!back || rank>returnScore){back=d;returnScore=rank;toDepot=distance;}
            return true;
        }
        public float Length(Vector3 worker){
            if(back)return pickup+toGun+toDepot;
            if(!reuse)return float.MaxValue;
            // Last eligible single-bolt pallet is the fallback in the original order.
            back=supply=reuse;
            var p=reuse.transform.position;
            float leg=Vector3.Distance(p,gunPosition);
            return Vector3.Distance(worker,p)+leg+leg;
        }
    }
    struct StoragePlan {
        public BoltSupply dest;
        public float score;
        public void Consider(BoltSupply s,Vector3 start,BoltSupply d,Vector3 end){
            int tier=(s.depot?3:0)+(d.filter==s.kind?2:d.count>0?1:0);
            float rank=tier*DedicatedBonus-Vector3.Distance(start,end);
            if(!dest || rank>score){score=rank;dest=d;}
        }
    }
    static Node Route(Labor w,bool run,bool lowOnly=false){
        // PackageFor only asks whether work exists. Recheck all reservations
        // when starting the order: another worker may have claimed a source.
        var stockedSources=Stocked();
        if(stockedSources.Count==0)return lowOnly ? null : Tidy(w,run);
        int radius=RtsMode.Radius(w);
        if(radius>0)return LocalRoute(w,run,radius,stockedSources,lowOnly);
        var faction=w.affiliation.faction;
        var pos=w.transform.position;
        float now=Time.time;
        var woodPlan=new ExchangePlan{score=float.MinValue};
        var ironPlan=new ExchangePlan{score=float.MinValue};
        foreach(var s in stockedSources){
            if(!s || s.sorting || !s.Available(faction,now))continue;
            if(s.kind==BoltKind.Wood)woodPlan.Source(s,pos);
            if(s.kind==BoltKind.Iron)ironPlan.Source(s,pos);
        }
        if(!woodPlan.supply && !ironPlan.supply)return lowOnly ? null : Tidy(w,run);

        BallistaRack gun=null;
        BoltSupply source=null;
        float best=float.MinValue;
        foreach(var rack in BallistaRack.All){
            if(!rack || !rack.isActiveAndEnabled || rack.Carrier)continue;
            if(lowOnly && rack.Count>2)continue;
            if(rack.FreeSlots==0 && rack.Preferred==BoltKind.Empty)continue;
            if(rack.Operations.affiliation.faction!=faction)continue;
            if(rack.FreeSlots==0){
                if(rack.Preferred==BoltKind.Wood)woodPlan.Consider(rack,run);
                if(rack.Preferred==BoltKind.Iron)ironPlan.Consider(rack,run);
                continue;
            }
            if(!run)return Node.Empty;
            bool useWood=woodPlan.score>=ironPlan.score;
            if(rack.Preferred==BoltKind.Wood && woodPlan.supply)useWood=true;
            if(rack.Preferred==BoltKind.Iron && ironPlan.supply)useWood=false;
            var candidate=useWood?woodPlan.supply:ironPlan.supply;
            var start=useWood?woodPlan.start:ironPlan.start;
            int tier=candidate.kind==rack.Preferred?2:rack.Preferred==BoltKind.Empty?1:0;
            float score=tier*DedicatedBonus-Vector3.Distance(start,rack.transform.position);
            if(score>best){best=score;source=candidate;gun=rack;}
        }
        if(lowOnly)return gun ? source.Trip(w,null,gun) : null;
        if(gun && source.kind==gun.Preferred)return source.Trip(w,null,gun);

        // A pallet can receive a displaced bolt or a direct delivery. Test
        // capacity, faction and exclusions just once for both bolt types.
        bool moveWood=!gun && woodPlan.relocate, moveIron=!gun && ironPlan.relocate;
        var woodStore=new StoragePlan();
        var ironStore=new StoragePlan();
        if(woodPlan.gun || ironPlan.gun || moveWood || moveIron){
            foreach(var d in sources){
                if(!d || !d.depot || d.sorting || !d.Available(faction,now))continue;
                BoltKind only;
                bool accepts=d.TryDestination(out only);
                bool exchange=woodPlan.ReturnTo(d,accepts,only,run);
                exchange|=ironPlan.ReturnTo(d,accepts,only,run);
                if(exchange){
                    if(!run)return Node.Empty;
                    // Any valid exchange outranks moving a bolt into storage.
                    moveWood=moveIron=false;
                }
                if(!accepts)continue;
                bool woodOK=moveWood && d!=woodPlan.supply && only!=BoltKind.Iron;
                bool ironOK=moveIron && d!=ironPlan.supply && only!=BoltKind.Wood;
                if(!woodOK && !ironOK)continue;
                if(!run)return Node.Empty;
                var end=d.transform.position;
                if(woodOK)woodStore.Consider(woodPlan.supply,woodPlan.start,d,end);
                if(ironOK)ironStore.Consider(ironPlan.supply,ironPlan.start,d,end);
            }
        }
        // Equal lengths favor the iron exchange. Equal storage scores keep
        // wood first, as when the old search completed its wood pass first.
        if(run){
            float woodDistance=woodPlan.Length(pos);
            float ironDistance=ironPlan.Length(pos);
            if(woodDistance<ironDistance)return woodPlan.supply.Trip(w,null,woodPlan.gun,woodPlan.back);
            if(ironPlan.back)return ironPlan.supply.Trip(w,null,ironPlan.gun,ironPlan.back);
            if(gun)return source.Trip(w,null,gun);
            if(woodStore.dest && (!ironStore.dest || woodStore.score>=ironStore.score))
                return woodPlan.supply.Trip(w,woodStore.dest,null);
            if(ironStore.dest)return ironPlan.supply.Trip(w,ironStore.dest,null);
        }
        return Tidy(w,run);
    }

    // A globally best source can be outside the receiving rack's district.
    // Select sources per destination while local logistics is enabled. Keep
    // the original single-pass route for the ordinary, unrestricted mode.
    static Node LocalRoute(Labor w,bool run,int radius,List<BoltSupply> stockedSources,bool lowOnly){
        var faction=w.affiliation.faction;
        var pos=w.transform.position;
        float now=Time.time;
        BallistaRack gun=null;
        BoltSupply source=null;
        float best=float.MinValue;
        var swap=new ExchangePlan();
        float shortest=float.MaxValue;
        foreach(var rack in BallistaRack.All){
            if(!rack || !rack.isActiveAndEnabled || rack.Carrier ||
                rack.Operations.affiliation.faction!=faction)continue;
            if(lowOnly && rack.Count>2)continue;
            bool full=rack.FreeSlots==0;
            if(full && rack.ReturnKind==BoltKind.Empty)continue;
            var target=rack.transform.position;
            if(!RtsLogistics.Within(pos,target,radius))continue;
            var wood=new ExchangePlan{score=float.MinValue};
            var iron=new ExchangePlan{score=float.MinValue};
            foreach(var s in stockedSources){
                if(!s || s.sorting || (full && s.kind!=rack.Preferred) || !s.Available(faction,now))continue;
                var pickup=s.transform.position;
                if(!RtsLogistics.Within(pos,pickup,radius) || !RtsLogistics.Within(target,pickup,radius))continue;
                if(!run && !full)return Node.Empty;
                if(s.kind==BoltKind.Wood)wood.Source(s,pos);
                if(s.kind==BoltKind.Iron)iron.Source(s,pos);
            }
            if(!wood.supply && !iron.supply)continue;
            bool useWood=wood.score>=iron.score;
            if(rack.Preferred==BoltKind.Wood && wood.supply)useWood=true;
            if(rack.Preferred==BoltKind.Iron && iron.supply)useWood=false;
            var plan=useWood?wood:iron;
            if(full){
                plan.Consider(rack,run);
                foreach(var d in sources){
                    if(!d || !d.depot || d.sorting || !d.Available(faction,now) ||
                        !RtsLogistics.Within(target,d.transform.position,radius))continue;
                    // A reused depot becomes both source and destination.
                    if(d.kind==rack.Preferred && !RtsLogistics.Within(pos,d.transform.position,radius))continue;
                    BoltKind only;
                    bool accepts=d.TryDestination(out only);
                    if(plan.ReturnTo(d,accepts,only,run) && !run)return Node.Empty;
                }
                float length=plan.Length(pos);
                if(length<shortest){shortest=length;swap=plan;}
                continue;
            }
            int tier=plan.supply.kind==rack.Preferred?2:rack.Preferred==BoltKind.Empty?1:0;
            float score=tier*DedicatedBonus-Vector3.Distance(plan.start,target);
            if(score>best){best=score;source=plan.supply;gun=rack;}
        }
        if(lowOnly)return gun ? source.Trip(w,null,gun) : null;
        if(gun && source.kind==gun.Preferred)return source.Trip(w,null,gun);
        if(swap.back)return swap.supply.Trip(w,null,swap.gun,swap.back);
        if(gun)return source.Trip(w,null,gun);

        var store=new StoragePlan();
        foreach(var s in stockedSources){
            if(!s || s.sorting || !s.Available(faction,now) || (s.depot && !s.WrongBolts))continue;
            var pickup=s.transform.position;
            if(!RtsLogistics.Within(pos,pickup,radius))continue;
            foreach(var d in sources){
                if(!d || d==s || !d.depot || d.sorting || !d.Available(faction,now))continue;
                var end=d.transform.position;
                if(!RtsLogistics.Within(pickup,end,radius) || !d.Accepts(s.kind))continue;
                if(!run)return Node.Empty;
                float before=store.score;
                store.Consider(s,pickup,d,end);
                if(source==null || store.score>before)source=s;
            }
        }
        return store.dest?source.Trip(w,store.dest,null):Tidy(w,run);
    }
    Node Trip(Labor w,BoltSupply dest,BallistaRack rack,BoltSupply back=null){
        bool exchange=!ReferenceEquals(back,null),returning=false,booked=false;
        var incoming=kind;
        var outgoing=exchange ? rack.ReturnKind : BoltKind.Empty;
        GameObject bundle=null;
        Interaction hands=null;
        bool delivered=false,detached=false,finished=false;
        Shipment tripOwner=null;
        Func<bool> valid=()=>!finished && tripOwner!=null && tripOwner.Valid && this && isActiveAndEnabled &&
            (detached || (booking==tripOwner && !manual && count>0 && courier==w)) &&
            stock.affiliation.faction==w.affiliation.faction &&
            ((dest && dest.booking==tripOwner && dest.courier==w && dest.stock.affiliation.faction==w.affiliation.faction) ||
             (rack && rack.isActiveAndEnabled && rack.Carrier==w && rack.Operations.affiliation.faction==w.affiliation.faction));
        Action commit=()=>{
            if(detached)loads.Remove(tripOwner);else count--;
            delivered=true;
        };
        // The task can disappear without the AI reaching Finally. All owners
        // share the same idempotent cleanup, including a rack being dismantled.
        Action finish=()=>{
            if(finished || tripOwner==null)return;
            finished=true;
            if(bundle)Destroy(bundle);
            if(booked && back && back!=this && back.booking==tripOwner){
                back.booking=null;
                back.ReleaseCourier();
            }
            bool resetHands=!ReferenceEquals(hands,null) && cargo.Remove(hands);
            if(rack && rack.CancelDelivery==tripOwner.cancel){
                rack.Carrier=null;rack.CancelDelivery=null;
                rack.GetComponent<BallistaNetwork>().Carry(null,BoltKind.Empty,0);
            }
            if(dest && dest.booking==tripOwner){dest.ClearBooking();dest.Lock();}
            if(this && detached && !delivered && loads.Remove(tripOwner)){
                count++;
                if(isActiveAndEnabled)Changed();
            }
            if(this && booking==tripOwner){
                booking=null;
                if(!delivered)retry=Time.time+5;
                ReleaseCourier();
            }
            if(resetHands && hands && hands.isActiveAndEnabled)hands.UpdateCarrying();
        };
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
                if(!this || !w || !Available(w) || count<=0 || kind!=incoming ||
                   !BallistaCrew.Free(w) || !RtsMode.General(w))return false;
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
                booking=tripOwner=new Shipment(w);
                tripOwner.cancel=finish;
                if(dest)dest.booking=tripOwner;
                if(booked)back.booking=tripOwner;
                if(rack)rack.CancelDelivery=finish;
                courier=w;
                return valid();
            }))
            .Do((Func<StaticNode>)(()=>NavigationNodes.RunToExactly(w,Location.LeadingTo(transform.position,2,true))))
            .Do((Func<bool>)(()=>{
                if(!valid())return false;
                if(!depot){TakeFromBench(tripOwner);detached=true;}
                else {picked=true;hauler=tripOwner.id;}
                Changed();
                hands=w.GetComponent<Interaction>();
                showCargo(kind);
                return true;
            }))
            .Do((Func<StaticNode>)(()=>valid()?NavigationNodes.RunToExactly(w,Location.LeadingTo(dest?dest.transform.position:rack.transform.position,rack?3:2,true)):Node.Empty))
            .Do((Func<bool>)(()=>{
                if(!valid())return false;
                if(exchange){
                    if(!rack || rack.Preferred!=incoming || kind!=incoming)return false;
                    if(rack.FreeSlots>0){
                        // The gun fired while we walked: fill the new vacancy instead.
                        if(!rack.TryStore(kind))return false;
                        commit();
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
                    commit();
                    back.kind=outgoing;
                    back.count++;
                    back.picked=true;
                    back.hauler=tripOwner.id;
                    returning=true;
                    if(back!=this && !detached){
                        picked=false;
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
                commit();
                return true;
            }));
        if(exchange)trip=trip.Do((Func<StaticNode>)(()=>returning && !finished && back && back.booking==tripOwner ?
            NavigationNodes.RunToExactly(w,Location.LeadingTo(back.transform.position,2,true)):Node.Empty));
        return trip.Finally(finish).ToNode;
    }
}
