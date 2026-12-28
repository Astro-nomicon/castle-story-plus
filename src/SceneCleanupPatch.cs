using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class SceneCleanupPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        ReleaseGroup(game.GetType("UIGameObserver/Bricktron"),"InitLists",7);
        ReleaseGroup(game.GetType("UIGameObserver/Capturable"),".ctor",5);
        ReleaseGroup(game.GetType("UIGameObserver/Projects"),"InitLists",1);
        ReleaseCamera(game.GetType("TransformConstraint"));
        ReleaseSelection(game.GetType("Brix.UI.GameSelector.UIGameSelector"));
    }

    static void ReleaseSelection(TypeDefinition selector)
    {
        var list=selector.Fields.Single(f=>f.Name=="RegisteredList" && !f.IsStatic);
        var unregister=selector.Methods.Single(m=>m.Name=="Unregister").Body;
        var code=unregister.Instructions;
        var guard=code.Single(i=>i.Offset==0x1c);
        if(unregister.CodeSize!=0x33 || guard.OpCode!=OpCodes.Brtrue || guard.Operand!=code.Last() ||
           ((MethodReference)guard.Previous.Operand).Name!="Contains" || guard.Next.Next.Operand!=list ||
           ((MethodReference)code.Single(i=>i.Offset==0x2c).Operand).Name!="Remove" ||
           selector.Methods.Any(m=>m.Name=="OnDestroy") || selector.BaseType.FullName!="UnityEngine.MonoBehaviour")
            throw new InvalidDataException("Selection lifetime version");
        // ResetComponent used to skip Remove precisely when the item was present.
        // Keep the original Unhover / Unselect callbacks and order of live entries.
        guard.OpCode=OpCodes.Brfalse;

        // Scene teardown can skip ResetComponent. Late unregister calls still
        // expect the old list to exist, so only clear this instance's contents.
        var destroy=new MethodDefinition("OnDestroy",MethodAttributes.Private |
            MethodAttributes.HideBySig,selector.Module.TypeSystem.Void);
        selector.Methods.Add(destroy);
        var il=destroy.Body.GetILProcessor();
        var end=il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,list);
        il.Emit(OpCodes.Brfalse,end);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,list);
        il.Emit(OpCodes.Callvirt,new MethodReference("Clear",selector.Module.TypeSystem.Void,list.FieldType){HasThis=true});
        il.Append(end);
    }

    static void ReleaseGroup(TypeDefinition observer,string initializer,int count)
    {
        // Each group registers this callback with UIGameObserver.Destroyed.
        // Clear its own sets after disconnecting, even if a new observer has
        // already replaced the static reference. Keep the collections usable.
        var closed=observer.Methods.Single(m=>m.Name=="<"+observer.Name+">m__0" && m.IsStatic);
        var code=closed.Body.Instructions;
        var init=observer.Methods.Single(m=>m.Name==initializer).Body.Instructions;
        var fields=init.Where(i=>i.OpCode==OpCodes.Stfld).Select(i=>(FieldReference)i.Operand)
            .Where(f=>f.DeclaringType==observer && (f.FieldType.Name=="HashSet`1" || f.FieldType.Name=="Dictionary`2")).ToArray();
        if(closed.Body.CodeSize!=7 || code[1].OpCode!=OpCodes.Callvirt ||
           ((MethodReference)code[1].Operand).Name!="ClearSignals" || code[2].OpCode!=OpCodes.Ret ||
           !observer.Methods.Single(m=>m.IsConstructor && !m.IsStatic).Body.Instructions.Any(i=>i.Operand==closed) ||
           fields.Length!=count)
            throw new InvalidDataException(observer.Name+" observer lifetime version");
        var il=closed.Body.GetILProcessor();
        var end=code.Last();
        foreach(var f in fields){
            var clear=new MethodReference("Clear",observer.Module.TypeSystem.Void,f.FieldType){HasThis=true};
            il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(end,il.Create(OpCodes.Ldfld,f));
            il.InsertBefore(end,il.Create(OpCodes.Callvirt,clear));
        }
        foreach(var f in observer.Fields.Where(f=>!f.IsStatic && f.FieldType.FullName=="Brix.Game.AI.Project")){
            il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(end,il.Create(OpCodes.Ldnull));
            il.InsertBefore(end,il.Create(OpCodes.Stfld,f));
        }
    }

    static void ReleaseCamera(TypeDefinition constraint)
    {
        // Pooled constraints outlive the camera. OnEnable calls Constrain,
        // which resolves Camera.main and its transform together on demand.
        var parent=constraint.BaseType;
        var baseDisable=parent.Resolve().Methods.Single(m=>m.Name=="OnDisable" && m.IsFamily &&
            m.IsVirtual && !m.IsFinal && m.Parameters.Count==0);
        var enable=constraint.Methods.Single(m=>m.Name=="OnEnable");
        if(constraint.Methods.Any(m=>m.Name=="OnDisable") || !enable.IsVirtual ||
           !enable.Body.Instructions.Any(i=>i.Operand is MethodReference &&
               ((MethodReference)i.Operand).Name=="Constrain"))
            throw new InvalidDataException("Transform constraint lifetime version");
        var disable=new MethodDefinition("OnDisable",enable.Attributes,constraint.Module.TypeSystem.Void);
        constraint.Methods.Add(disable);
        var il=disable.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,new MethodReference(baseDisable.Name,baseDisable.ReturnType,parent){HasThis=true});
        foreach(string name in new[]{"cam","camTransform"}){
            var f=constraint.Fields.Single(x=>x.Name==name && x.IsPrivate && !x.IsStatic && !x.HasCustomAttributes);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stfld,f);
        }
        il.Emit(OpCodes.Ret);
    }
}
