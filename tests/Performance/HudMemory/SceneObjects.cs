using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;

class SceneObjects
{
    const BindingFlags Flags=BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static object New(Type type){return FormatterServices.GetUninitializedObject(type);}
    static void Check(bool ok){if(!ok)throw new Exception("Stale selector, group or camera");}
    static void Main(){
        var game=Assembly.Load("Assembly-CSharp-firstpass");
        var selector=game.GetType("Brix.UI.GameSelector.UIGameSelector",true);
        var owner=New(selector);
        selector.GetField("instance",Flags).SetValue(null,owner);
        var list=selector.GetField("RegisteredList",Flags);
        var entries=(IList)Activator.CreateInstance(list.FieldType);
        list.SetValue(owner,entries);
        var item=list.FieldType.GetGenericArguments()[0];
        var keep=New(item);
        var remove=New(item);
        entries.Add(keep);
        var unregister=selector.GetMethod("Unregister",Flags);
        for(int i=0;i<1000;i++){
            entries.Add(remove);
            unregister.Invoke(null,new[]{remove});
            unregister.Invoke(null,new[]{remove});
            Check(entries.Count==1 && ReferenceEquals(entries[0],keep));
        }
        selector.GetMethod("OnDestroy",Flags).Invoke(owner,null);
        Check(entries.Count==0);
        var group=game.GetType("UIGameObserver+Bricktron",true);
        var old=New(group);
        group.GetMethod("InitLists",Flags).Invoke(old,null);
        var worker=New(game.GetType("Brix.Game.AI.Labor",true));
        var fields=Array.FindAll(group.GetFields(Flags),f=>f.Name.EndsWith("Map") && !f.IsStatic);
        Check(fields.Length==7);
        foreach(var f in fields){
            var map=f.GetValue(old);
            if(map is IDictionary)((IDictionary)map).Add(worker,null);
            else f.FieldType.GetMethod("Add").Invoke(map,new[]{worker});
        }
        group.GetMethod("<Bricktron>m__0",Flags).Invoke(null,new[]{old});
        foreach(var f in fields)Check((int)f.FieldType.GetProperty("Count").GetValue(f.GetValue(old),null)==0);
        foreach(var name in new[]{"Projects","Capturable"}){
            var kind=game.GetType("UIGameObserver+"+name,true);
            var observer=New(kind);
            var lists=Array.FindAll(kind.GetFields(Flags),f=>!f.IsStatic && f.FieldType.Name=="HashSet`1");
            Check(lists.Length==(name=="Projects"?1:5));
            foreach(var f in lists){
                var set=Activator.CreateInstance(f.FieldType);
                f.SetValue(observer,set);
                f.FieldType.GetMethod("Add").Invoke(set,new object[]{null});
            }
            kind.GetMethod("<"+name+">m__0",Flags).Invoke(null,new[]{observer});
            foreach(var f in lists)Check((int)f.FieldType.GetProperty("Count").GetValue(f.GetValue(observer),null)==0);
        }
        var constraint=game.GetType("TransformConstraint",true);
        var view=New(constraint);
        var camera=constraint.GetField("cam",Flags);
        var transform=constraint.GetField("camTransform",Flags);
        camera.SetValue(view,New(camera.FieldType));
        transform.SetValue(view,New(transform.FieldType));
        constraint.GetMethod("OnDisable",Flags).Invoke(view,null);
        Check(camera.GetValue(view)==null && transform.GetValue(view)==null);
        Console.WriteLine("PASS 1000 unregister cycles, 13 group collections and camera release");
    }
}
