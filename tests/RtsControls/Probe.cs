using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Game.AI;
using Brix.Input;
using Brix.Input.ContextualOrders;
using Brix.UI.Icons;
using UnityEngine;
using UnityEngine.Networking;

public static class ControlsProbe {
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static readonly Labor unit = Empty<Labor>();
    static readonly GameObject actor = Empty<GameObject>();
    static readonly GameObject target = Empty<GameObject>();
    static readonly GameObject user = Empty<GameObject>();
    static readonly Queue<IOrderPackage> orders = new Queue<IOrderPackage>();
    static readonly Queue<IconKey> icons = new Queue<IconKey>();
    static readonly List<int> dispatched = new List<int>();
    static bool manual = true, owned = true, active = true;
    static bool fDown, rightShift, overTerrain=true, selected=true;
    static Transform hovered;
    static void Check(bool ok, string step) { if (!ok) throw new Exception(step); }

    // Replace scene bindings in the test copy only. Use the actual action
    // encoding, queues, keyboard policy and worker.SendOrder clear branch.
    public static bool Present(object value) { return value != null; }
    public static bool Active(object value) { return !ReferenceEquals(value,target) || active; }
    public static Labor Worker(object value) { return unit; }
    public static NetworkIdentity Identity(object value) { return null; }
    public static bool Enabled(object value) { return manual; }
    public static bool LocalEnabled() { return manual; }
    public static bool Key(KeyCode key) { return key==KeyCode.F ? fDown : key==KeyCode.RightShift && rightShift; }
    public static bool Terrain(object value) { return overTerrain; }
    public static Transform Hover(object value) { return hovered; }
    public static Labor Selected(object value) { return selected ? unit : null; }
    public static bool Owned(object value,object sender) { return owned; }
    public static GameObject Entity(object value) { return actor; }
    public static ContextualAction Dispatch(GameObject subject,ContextualActionGroupData group,
                                            object destination,ActionType kind,bool queued) {
        Check(ReferenceEquals(subject,actor) && group.SubjectsUnderSameOrder.Count==1,"subject");
        Check(kind==ActionType.Primary && !queued,"primary click expected");
        dispatched.Add(destination is Vector3 ? (int)((Vector3)destination).x : -1);
        unit.SendOrder(null,Labor.DecisionSource.User);
        return null;
    }
    public static void Resolve(object value) {}
    static ActionType Encode(ActionType input,bool right,bool f) {
        var encode=typeof(RtsControls).GetMethod("Encode",BindingFlags.Static|BindingFlags.NonPublic);
        var type=(ActionType)encode.Invoke(null,new object[]{input,right,f});
        var writer=new NetworkWriter();
        writer.Write((int)type);
        byte[] frame=writer.ToArray();
        Check(frame.Length==4,"UNet field size");
        var reader=new NetworkReader(frame);
        Check((ActionType)reader.ReadInt32()==type && reader.Position==frame.Length,"UNet round trip");
        return type;
    }
    static void Append(object click) {
        RtsControls.Receive(actor,null,click,Encode(ActionType.Ternary,false,false),false,unit,new[]{actor});
    }
    static void Next() {
        Check(orders.Count>0 && orders.Count==icons.Count,"queue alignment");
        foreach (var suffix in new[]{"7","9"})
            typeof(BaseLabor).GetMethod("<ProcessCurrentWorkSequence>m__"+suffix,
                BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{unit});
    }
    static void CheckCursor() {
        var picker=Picking.Instance=Empty<Picking>();
        var keys=picker.PickingObserver=Empty<PickingObserver>();
        var cursor=Empty<CursorController>();
        var sword=Empty<CursorState>(); sword.icon=CursorIcon.Sword;
        var hand=Empty<CursorState>(); hand.icon=CursorIcon.Hand;
        var type=typeof(CursorController);
        type.GetField("cursorStates",Hidden).SetValue(cursor,new List<CursorState>{hand,sword});
        var update=type.GetMethod("Update",Hidden);
        var terrain=type.GetMethod("HoveringTerrain_PressingShift_WithSelectedBricktron",Hidden);
        bool old=false;
        for(int i=0;i<32;i++) {
            manual=(i&1)!=0;
            bool alternate=(i&2)!=0;
            rightShift=(i&4)!=0;
            fDown=(i&8)!=0;
            bool secondary=(i&16)!=0;
            typeof(PickingObserver).GetField("_isAltAction",Hidden).SetValue(keys,alternate);
            typeof(PickingObserver).GetField("_isSecondaryAction",Hidden).SetValue(keys,secondary);
            bool attack=manual ? fDown && !alternate && !rightShift && !secondary : alternate;
            var input=secondary?ActionType.Secondary:alternate?ActionType.Ternary:ActionType.Primary;
            var cmd=RtsControls.LocalAction(input);
            Check(manual ? attack==(cmd==ActionType.Ternary) : cmd==input,"action "+i);
            for(int j=0;j<2;j++) {
                cursor.UpdateOnNextFrame=sword.Dirty=hand.Dirty=false;
                update.Invoke(cursor,null);
                Check(sword.Dirty==(old!=attack) && cursor.UpdateOnNextFrame==sword.Dirty &&
                    !hand.Dirty,"cursor invalidation "+i);
                Check((bool)terrain.Invoke(cursor,null)==attack,"terrain attack predicate "+i);
                old=attack;
            }
            if(attack){
                overTerrain=false;
                Check(!(bool)terrain.Invoke(cursor,null),"terrain required");
                overTerrain=true;
                selected=false;
                Check(!(bool)terrain.Invoke(cursor,null),"selection required");
                selected=true;
                hovered=Empty<Transform>();
                Check(!(bool)terrain.Invoke(cursor,null),"hovered object uses own cursor");
                hovered=null;
            }
        }
        manual=true;
        rightShift=fDown=false;
        Console.WriteLine("PASS 32 cursor combinations, redraw without mouse movement, object and selection guards");
    }
    public static void Main() {
        CheckCursor();
        GameObject[] actors=null;
        Check(!RtsControls.LiveSelection(ref actors),"null actors");
        actors=new GameObject[]{actor,null,target};
        active=false;
        Check(!RtsControls.ValidTarget(target) && RtsControls.LiveSelection(ref actors) &&
            actors.Length==1 && ReferenceEquals(actors[0],actor),"vanished subjects");
        active=true;
        typeof(BaseLabor).GetField("InstructionQueue",Hidden).SetValue(unit,orders);
        typeof(BaseLabor).GetField("IconQueue",Hidden).SetValue(unit,icons);
        foreach (string name in new[]{"_Bricktron_MoveTo","_Bricktron_Select"})
            typeof(IconKeys).GetField(name).SetValue(null,Empty<IconKey>());
        unit.PendingTask=Empty<Task>();
        Check(Encode(ActionType.Primary,false,false)==ActionType.Primary,"regular RMB");
        Check(Encode(ActionType.Primary,false,true)==ActionType.Ternary,"F + RMB");
        Check(Encode(ActionType.Secondary,false,true)==ActionType.Secondary,"Ctrl + RMB");
        Check(RtsControls.IsAppend(Encode(ActionType.Primary,true,true)),"right Shift wins");
        Check(RtsControls.IsAppend(Encode(ActionType.Ternary,false,true)),"left Shift wins");
        Append(new Vector3(1,0,0)); Append(target); Append(new Vector3(2,0,0)); Append(new Vector3(3,0,0));
        Check(orders.Count==4 && dispatched.Count==0,"premature dispatch");
        Next(); Next(); Next(); Next();
        Check(string.Join(",",dispatched.ToArray())=="1,-1,2,3","FIFO order");
        Append(target); active=false; Next(); active=true;
        Append(target); owned=false; Next(); Append(target); owned=true;
        Append(target); manual=false; Next(); Append(target); manual=true;
        Check(orders.Count==0 && dispatched.Count==4,"invalid order accepted");
        Append(target); Append(target);
        unit.SendOrder(null,Labor.DecisionSource.Project);
        Check(orders.Count==2,"automatic task discarded a direct command");
        unit.SendOrder(null,Labor.DecisionSource.User);
        Check(orders.Count==0 && icons.Count==0,"explicit order did not replace queue");
        Append(target); RtsControls.Cancel(unit);
        Check(orders.Count==0 && icons.Count==0,"stop");
        Console.WriteLine("PASS controls, UNet framing, FIFO, cancellation, ownership, vanished targets and mode changes");
    }
}
