using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.Game.Network;
using Brix.Input.ContextualOrders;
using Brix.UI.Icons;
using UnityEngine;
using UnityEngine.Networking;

// Keep per-player command objects and per-unit queues distinct, just as on
// the server. Use the actual generated UNet writers, dispatcher, readers and
// OwnerSyncList. Only scene bindings, sockets and post-dispatch AI are absent.
public static class SharedOrders {
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    const ActionType Append=(ActionType)4;
    static T Empty<T>() {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static int checks, delivered;
    static void Check(bool ok,string why) {
        checks++;
        if(!ok)throw new Exception(why+" at check "+checks);
    }

    static readonly List<Instance> objects=new List<Instance>();
    sealed class Instance {
        public readonly GameObject go=Empty<GameObject>();
        public readonly NetworkIdentity identity=Empty<NetworkIdentity>();
        public User user;
        public UNetContextualCmd command;
        public UNetProjectCmd assignments;
        public Labor labor;
        public AffiliationComponent banner;
        public Faction faction;
        public Project project,job;
        public CraftingStation station,workplace;
        public Labor operatorUnit;
        public AutonomyStatus autonomy;
        public int capacity=1;
        public bool active=true;
        public readonly Queue<IOrderPackage> orders=new Queue<IOrderPackage>();
        public readonly Queue<IconKey> icons=new Queue<IconKey>();
        public readonly List<int> clicks=new List<int>();
        public Instance() {objects.Add(this); SetId((uint)objects.Count);}
        public void SetId(uint id) {
            typeof(NetworkIdentity).GetField("m_NetId",Hidden).SetValue(identity,new NetworkInstanceId(id));
        }
        public static Instance Player(Faction team) {
            var x=new Instance{command=Empty<UNetContextualCmd>(),assignments=Empty<UNetProjectCmd>(),user=Empty<User>(),faction=team};
            Owners(team).Add(x.go);
            return x;
        }
        public static Instance Unit(Faction team) {
            var x=new Instance{labor=Empty<Labor>(),banner=Empty<AffiliationComponent>(),faction=team};
            typeof(BaseLabor).GetField("InstructionQueue",Hidden).SetValue(x.labor,x.orders);
            typeof(BaseLabor).GetField("IconQueue",Hidden).SetValue(x.labor,x.icons);
            x.labor.PendingTask=Empty<Task>();
            return x;
        }
        public void Next() {
            Check(orders.Count>0 && orders.Count==icons.Count,"mismatched queues");
            foreach(var suffix in new[]{"7","9"})
                typeof(BaseLabor).GetMethod("<ProcessCurrentWorkSequence>m__"+suffix,
                    BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{labor});
        }
        public void Expect(int count,string sequence){
            Check(orders.Count==count && icons.Count==count,"queue count");
            Check(string.Join(",",clicks.ToArray())==sequence,"unexpected commands "+string.Join(",",clicks.ToArray()));
        }
    }
    static readonly Faction blue=CreateFaction(),red=CreateFaction();
    static readonly Instance host=Instance.Player(blue),guest=Instance.Player(blue),
        partner=Instance.Player(blue),rival=Instance.Player(red);
    static readonly Instance a=Instance.Unit(blue),b=Instance.Unit(blue),enemy=Instance.Unit(red),target=new Instance();
    static readonly Instance build=new Instance{project=Empty<BuildProject>(),faction=blue};
    static readonly Instance harvest=new Instance{project=Empty<HarvestProject>(),faction=blue};
    static readonly Instance idle=new Instance{project=Empty<IdleProject>(),faction=blue};
    static readonly Instance bench=new Instance{station=(CraftingStation)FormatterServices.GetUninitializedObject(
        typeof(Labor).Assembly.GetType("Brix.Game.Components.Workbench",true)),banner=Empty<AffiliationComponent>(),faction=blue};
    static Faction CreateFaction(){
        var f=Empty<Faction>();
        f.OwnerSyncList=new Faction.SyncListGameObject();
        typeof(Faction).GetField("CSP_Rules",Hidden).SetValue(f,1);
        return f;
    }
    static List<GameObject> Owners(Faction f) {
        return (List<GameObject>)typeof(SyncList<GameObject>).GetField("m_Objects",Hidden).GetValue(f.OwnerSyncList);
    }
    static Instance Find(object value){
        if(value!=null)foreach(var x in objects)
            if(Same(value,x.go)||Same(value,x.command)||Same(value,x.user)||Same(value,x.labor)||Same(value,x.banner)||
               Same(value,x.assignments)||Same(value,x.project)||Same(value,x.station))return x;
        throw new Exception("missing test scene binding");
    }
    public static bool Running(){return true;}
    public static bool Host(object sender){return Same(Find(sender),host);}
    public static bool Present(object obj){return obj!=null;}
    public static bool Same(object l,object r){return ReferenceEquals(l,r);}
    public static bool Different(object l,object r){return !Same(l,r);}
    public static bool Active(object value){return Find(value).active;}
    public static NetworkIdentity Identity(object value){return Find(value).identity;}
    public static Labor Worker(object value){return Find(value).labor;}
    public static Faction Team(object value){return Find(value).faction;}
    public static GameObject Entity(object value){return Find(value).go;}
    public static AffiliationComponent Banner(object value){return Find(value).banner;}
    public static User Player(object value){return Find(value).user;}
    public static Project ProjectAt(object value){return Find(value).project;}
    public static CraftingStation BenchAt(object value){return Find(value).station;}
    public static RaidProject RaidAt(object value){return null;}
    public static bool Released(object value){return value==null || !Find(value).active;}
    public static bool Person(Labor w){return !Same(w,null);}
    public static AutonomyStatus Autonomy(Labor w){return Find(w).autonomy;}
    public static void SetAutonomy(Labor w,AutonomyStatus mode){Find(w).autonomy=mode;}
    public static Project Current(Labor w){return Find(w).job;}
    public static IOperable<Labor> Operable(Labor w){return Find(w).workplace;}
    public static Labor Operator(CraftingStation s){return Find(s).operatorUnit;}
    public static int Capacity(Project p){return Find(p).capacity;}
    public static void Resize(Project p,int n){Find(p).capacity=n;}
    public static bool Full(Project p){return objects.FindAll(x=>Same(x.job,p)).Count>=Capacity(p);}
    public static void Reserve(Labor w){Find(w).job=idle.project;}
    public static void Leave(Labor w){
        var x=Find(w);
        if(!Same(x.workplace,null))Find(x.workplace).operatorUnit=null;
        x.workplace=null;
    }
    // In the real game ordinary station.Hire evicts an existing operator.
    // The policy must reject a second assignment before this mutation.
    public static bool Hire(object destination,Labor w){
        var x=Find(w);
        Leave(w);
        var y=Find(destination);
        if(!Same(y.station,null)){
            if(!Same(y.operatorUnit,null))Leave(y.operatorUnit);
            Reserve(w);
            y.operatorUnit=w;
            x.workplace=y.station;
        }else x.job=y.project;
        return true;
    }
    public static GameObject Lookup(NetworkInstanceId id){
        foreach(var x in objects)if(x.identity.netId.Value==id.Value && x.active)return x.go;
        return null;
    }
    public static ContextualAction Dispatch(GameObject subject,ContextualActionGroupData group,
                                            object destination,ActionType kind,bool queued) {
        var receiver=Find(subject);
        Check(group.SubjectsUnderSameOrder.Contains(subject),"unit lost from selection");
        Check(!queued && (kind==ActionType.Primary || kind==ActionType.Ternary),"wrong contextual command");
        Check(destination!=null,"missing target should not dispatch");
        int n=destination is Vector3?(int)((Vector3)destination).x:-1;
        receiver.clicks.Add(kind==ActionType.Ternary?-n:n);
        receiver.labor.SendOrder(null,Labor.DecisionSource.User);
        return null;
    }
    public static void Resolve(object value) {}

    sealed class Frame {
        public NetworkBehaviour sender;
        public byte[] bytes;
    }
    static readonly Queue<Frame> packets=new Queue<Frame>();
    public static void QueueFrame(NetworkBehaviour sender,NetworkWriter writer,int channel,string command) {
        Check(channel==0 && !Host(sender),"expected ordered remote command");
        writer.FinishMessage();
        packets.Enqueue(new Frame{sender=sender,bytes=writer.ToArray()});
    }
    static void Deliver(){
        var frame=packets.Dequeue();
        var reader=new NetworkReader(frame.bytes);
        Check(reader.ReadUInt16()==frame.bytes.Length-4 && reader.ReadInt16()==5,"UNet command frame");
        int hash=unchecked((int)reader.ReadPackedUInt32());
        var player=Find(Lookup(reader.ReadNetworkId()));
        Check(Same(Find(frame.sender),player),"incorrect sending peer");
        Check(frame.sender.InvokeCommand(hash,reader),"unrecognized command");
        Check(reader.Position==frame.bytes.Length,"trailing bytes");
        delivered++;
    }
    static void Move(Instance sender,Instance unit,int x,ActionType kind) {
        sender.command.CallCmdBatchedContextualActionVector(new[]{unit.go},new Vector3(x,0,0),kind);
        if(sender!=host)Deliver();
    }
    static void Interact(Instance sender,Instance unit,ActionType kind) {
        sender.command.CallCmdBatchedContextualActionGameObject(new[]{unit.go},target.go,kind);
        if(sender!=host)Deliver();
    }
    static void CheckPost(Instance unit,Instance destination){
        var t=typeof(Labor);
        int duty=(int)t.GetField("CSP_Duty",Hidden).GetValue(unit.labor);
        object post=t.GetField("CSP_Post",Hidden).GetValue(unit.labor);
        Check(duty==(destination==null?0:2),"incorrect assignment");
        Check(Same(post,destination==null?null:destination.go),"incorrect saved reference");
    }
    static void Projects(){
        // Two owners click before either sees the updated crew count.
        Move(guest,a,18,Append);
        guest.assignments.CallCmdChangeProject(a.go,build.go);
        partner.assignments.CallCmdChangeProject(a.go,build.go);
        Deliver(); Deliver();
        CheckPost(a,build);
        Check(a.orders.Count==0 && build.capacity==1,"repeated hire expanded crew or retained prior queue");
        // A co-owner deletes the destination while the assignment is in
        // flight. The reader now resolves it to null, not the idle crew.
        Move(guest,a,19,Append);
        partner.assignments.CallCmdChangeProject(a.go,harvest.go);
        harvest.active=false;
        Deliver();
        harvest.active=true;
        CheckPost(a,build);
        Check(Same(a.job,build.project) && a.orders.Count==1 && a.icons.Count==1,
              "missing project replaced an existing assignment or queue");
        host.assignments.CallCmdChangeProject(b.go,build.go);
        CheckPost(b,build);
        Check(build.capacity==2,"legitimate second assignment did not expand crew");
        rival.assignments.CallCmdChangeProject(a.go,harvest.go);
        Deliver(); CheckPost(a,build);
        guest.assignments.CallCmdChangeProject(a.go,harvest.go);
        Deliver(); CheckPost(a,harvest);
        Check(a.orders.Count==0 && a.icons.Count==0,"a valid replacement did not supersede the queue");
        partner.assignments.CallCmdChangeProject(a.go,idle.go);
        Deliver(); CheckPost(a,null);

        guest.assignments.CallCmdCraftingAssignWorker(bench.go,a.go);
        partner.assignments.CallCmdCraftingAssignWorker(bench.go,b.go);
        Deliver(); Deliver();
        CheckPost(a,bench); CheckPost(b,build);
        Check(Same(bench.operatorUnit,a.labor),"second owner stole occupied bench");
        host.assignments.CallCmdChangeProject(a.go,idle.go);
        CheckPost(a,null);
        Check(Same(bench.operatorUnit,null),"idle did not clear station");
        guest.assignments.CallCmdCraftingAssignWorker(bench.go,enemy.go);
        Deliver();
        CheckPost(enemy,null);
        Check(Same(bench.operatorUnit,null),"hired worker from another army");
        partner.assignments.CallCmdCraftingAssignWorker(bench.go,b.go);
        Deliver(); CheckPost(b,bench);
        Check(Same(bench.operatorUnit,b.labor),"freed station could not be reassigned");
        host.assignments.CallCmdChangeProject(b.go,idle.go);
        CheckPost(b,null);
        Console.WriteLine("PASS repeated or deleted project, transfer, release, queue cancellation and contested bench");
    }
    public static void Main(){
        foreach(var name in new[]{"_Bricktron_MoveTo","_Bricktron_Select"})
            typeof(IconKeys).GetField(name).SetValue(null,Empty<IconKey>());
        foreach(var owner in new[]{host,guest,partner,rival}){
            User.LocalUser=owner.user;
            Check(Affiliation.BelongsToMe(a.go)==(owner!=rival),"shared selection");
            Check(Affiliation.BelongsToMe(enemy.go)==(owner==rival),"enemy selection");
        }
        User.LocalUser=host.user;
        Move(host,a,1,ActionType.Primary);
        Move(guest,a,2,Append);
        Interact(host,a,Append);
        partner.command.CallCmdBatchedContextualActionVector(new[]{a.go,b.go},new Vector3(3,0,0),Append);
        a.Expect(2,"1"); b.Expect(0,"");
        Deliver();
        a.Expect(3,"1"); b.Expect(1,"");
        a.Next(); b.Next(); a.Next(); a.Next();
        a.Expect(0,"1,2,-1,3"); b.Expect(0,"3");

        // A direct order issued by either owner supersedes prior Shift orders.
        Move(guest,b,4,Append);
        Move(host,b,5,ActionType.Primary);
        Move(host,b,6,Append);
        Move(guest,b,7,ActionType.Ternary);
        b.Expect(0,"3,5,-7");
        Move(host,b,8,Append);
        Move(rival,b,9,ActionType.Primary);
        Interact(rival,b,Append);
        rival.command.CallCmdStop(b.go); Deliver();
        b.Expect(1,"3,5,-7");
        partner.command.CallCmdStop(b.go); Deliver();
        b.Expect(0,"3,5,-7");
        Move(guest,enemy,10,ActionType.Primary);
        enemy.Expect(0,"");

        // Ownership is checked when the command arrives and on queue replay.
        Move(guest,b,11,Append);
        Move(partner,b,12,Append);
        guest.command.CallCmdBatchedContextualActionVector(new[]{b.go},new Vector3(13,0,0),ActionType.Primary);
        Owners(blue).Remove(guest.go);
        Deliver();
        b.Expect(2,"3,5,-7");
        b.Next(); b.Next();
        b.Expect(0,"3,5,-7,12");
        Owners(blue).Add(guest.go);
        Interact(guest,b,Append);
        target.SetId(101);
        b.Next(); b.Expect(0,"3,5,-7,12");
        Interact(guest,b,Append);
        b.Next(); b.Expect(0,"3,5,-7,12,-1");
        for(int i=0;i<100;i++){
            Move(guest,a,i+20,Append);
            Move(partner,a,i+200,Append);
            a.Next(); a.Next();
            Check(a.clicks[4+2*i]==i+20 && a.clicks[5+2*i]==i+200,"interleaved clients");
        }
        Console.WriteLine("PASS shared selection, host, two peers, rival, FIFO, cancellation, ownership changes and netId reuse");
        Projects();
        Move(host,b,90,Append);
        guest.command.CallCmdBatchedContextualActionGameObject(new[]{b.go},target.go,ActionType.Primary);
        target.active=false;
        Deliver();
        b.Expect(1,"3,5,-7,12,-1");
        guest.command.CallCmdBatchedContextualActionVector(new[]{a.go,b.go},new Vector3(91,0,0),Append);
        a.active=false;
        Deliver();
        b.Next(); b.Next();
        b.Expect(0,"3,5,-7,12,-1,90,91");
        Check(packets.Count==0 && a.orders.Count==0,"undelivered commands");
        Console.WriteLine("PASS vanished subjects and targets, {0} UNet frames, {1} checks",delivered,checks);
    }
}
