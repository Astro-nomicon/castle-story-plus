using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class AnimationMemoryPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        PatchEvents(game);
        PatchSurfaces(game);
        PatchBooleanCache(game);
    }

    static void PatchBooleanCache(ModuleDefinition game)
    {
        var type=game.GetType("BoolParameter");
        var parent=game.GetType("AnimatorParameter");
        var table=type.Fields.Single(f=>f.Name=="boolParamForID" && f.IsStatic);
        var map=(GenericInstanceType)table.FieldType;
        var body=type.Methods.Single(m=>m.Name==".ctor").Body;
        var read=game.GetType("UNetAnimator").Methods.Single(m=>m.Name=="stateChanged").Body;
        var animator=parent.Fields.Single(f=>f.Name=="Animator" && f.IsFamily);
        var network=parent.Fields.Single(f=>f.Name=="unetAnimator" && f.IsFamily);
        var hash=parent.Fields.Single(f=>f.Name=="ParameterHash");
        var name=parent.Fields.Single(f=>f.Name=="ParameterString");
        var load=body.Instructions.Single(i=>i.Offset==0x22);
        var store=body.Instructions.Single(i=>i.Offset==0x29);
        if(body.CodeSize!=0x2f || read.CodeSize!=0x96 || type.BaseType!=parent ||
           map.FullName!="System.Collections.Generic.Dictionary`2<System.Int32,BoolParameter>" ||
           load.Operand!=table || load.Next.OpCode!=OpCodes.Ldarg_1 || store.Previous.OpCode!=OpCodes.Ldarg_0 ||
           ((MethodReference)store.Operand).Name!="set_Item" || read.Instructions.Single(i=>i.Offset==0x2c).Operand!=table ||
           read.Instructions.Single(i=>i.Offset==0x3f).Operand!=hash || read.Instructions.Single(i=>i.Offset==0x52).Operand!=name)
            throw new InvalidDataException("Animation parameter table version");

        // stateChanged applies only the name/hash to the receiving unit's own
        // Animator. Keep one detached entry per ID, never the creating unit.
        var lookup=new MethodReference("TryGetValue",game.TypeSystem.Boolean,map){HasThis=true};
        lookup.Parameters.Add(new ParameterDefinition(map.ElementType.GenericParameters[0]));
        lookup.Parameters.Add(new ParameterDefinition(new ByReferenceType(map.ElementType.GenericParameters[1])));
        var clone=new MethodReference("MemberwiseClone",game.TypeSystem.Object,game.TypeSystem.Object){HasThis=true};
        var cached=new VariableDefinition(type);
        body.Variables.Add(cached);
        body.InitLocals=true;
        var il=body.GetILProcessor();
        var update=il.Create(OpCodes.Ldloc,cached);
        var setter=(MethodReference)store.Operand;
        il.Remove(store.Previous);
        il.Remove(store.Next);
        il.Remove(store);
        il.Emit(OpCodes.Ldloca,cached);
        il.Emit(OpCodes.Callvirt,lookup);
        il.Emit(OpCodes.Brtrue,update);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,clone);
        il.Emit(OpCodes.Castclass,type);
        foreach(var field in new[]{animator,network}){
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stfld,field);
        }
        il.Emit(OpCodes.Stloc,cached);
        il.Emit(OpCodes.Ldsfld,table);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldloc,cached);
        il.Emit(OpCodes.Callvirt,setter);
        il.Emit(OpCodes.Ret);
        il.Append(update);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,hash);
        il.Emit(OpCodes.Stfld,hash);
        il.Emit(OpCodes.Ldloc,cached);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,name);
        il.Emit(OpCodes.Stfld,name);
        il.Emit(OpCodes.Ret);
    }

    static void PatchEvents(ModuleDefinition game)
    {
        var board=game.GetType("Brix.Game.AI.Behaviors.AnimationEventBoard");
        var body=board.Methods.Single(m=>m.Name=="NewEvent").Body;
        var code=body.Instructions;
        var eventType=game.GetType("Brix.Game.AI.Behaviors.AnimationEvent");
        var list=board.Fields.Single(f=>f.Name=="ExhaustionList");
        var entry=board.NestedTypes.Single(t=>t.Name=="ExhaustedEvent");
        var value=entry.Fields.Single(f=>f.Name=="Event");
        var find=(MethodReference)code.Single(i=>i.Offset==0x45).Operand;
        var equal=(MethodReference)code.Single(i=>i.Offset==0x19).Operand;
        var start=code.Single(i=>i.Offset==0x33);
        var send=code.Single(i=>i.Offset==0x50);
        if(body.CodeSize!=0xac || body.Variables.Count!=2 || body.Variables[1].VariableType!=entry ||
           code[0].OpCode!=OpCodes.Newobj || find.Name!="Find" || find.DeclaringType.FullName!=list.FieldType.FullName ||
           equal.Name!="op_Equality" || equal.DeclaringType.FullName!="UnityEngine.Object" ||
           code.Single(i=>i.Offset==0x1e).Operand!=start || value.FieldType!=eventType)
            throw new InvalidDataException("AnimationEventBoard.NewEvent version");

        // Keep the event itself in local 0, removing the closure and its field reads.
        var il=body.GetILProcessor();
        var reads=code.Where(i=>i.OpCode==OpCodes.Ldfld && ((FieldReference)i.Operand).Name=="evt").ToArray();
        if(reads.Length!=5 || reads.Any(i=>i.Previous.OpCode!=OpCodes.Ldloc_0))
            throw new InvalidDataException("AnimationEventBoard.NewEvent capture");
        foreach(var read in reads)il.Remove(read);
        body.Variables[0].VariableType=eventType;
        while(code[0].Offset<7)il.Remove(code[0]);
        var store=code.Single(i=>i.Offset==0x0d);
        store.OpCode=OpCodes.Stloc_0;
        store.Operand=null;

        // Replace List.Find(predicate) with the same forward search. Keep Unity
        // equality, the original Invoke, and the post-callback SleepDelay read.
        var index=new VariableDefinition(game.TypeSystem.Int32);
        body.Variables.Add(index);
        var count=new MethodReference("get_Count",game.TypeSystem.Int32,list.FieldType){HasThis=true};
        var item=new MethodReference("get_Item",find.ReturnType,list.FieldType){HasThis=true};
        item.Parameters.Add(new ParameterDefinition(game.TypeSystem.Int32));
        while(start.Next!=send)il.Remove(start.Next);
        start.OpCode=OpCodes.Ldc_I4_0;
        var test=il.Create(OpCodes.Ldloc,index);
        var next=il.Create(OpCodes.Ldloc,index);
        il.InsertBefore(send,il.Create(OpCodes.Stloc,index));
        il.InsertBefore(send,test);
        il.InsertBefore(send,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(send,il.Create(OpCodes.Ldfld,list));
        il.InsertBefore(send,il.Create(OpCodes.Callvirt,count));
        il.InsertBefore(send,il.Create(OpCodes.Bge,send));
        il.InsertBefore(send,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(send,il.Create(OpCodes.Ldfld,list));
        il.InsertBefore(send,il.Create(OpCodes.Ldloc,index));
        il.InsertBefore(send,il.Create(OpCodes.Callvirt,item));
        il.InsertBefore(send,il.Create(OpCodes.Ldfld,value));
        il.InsertBefore(send,il.Create(OpCodes.Ldloc_0));
        il.InsertBefore(send,il.Create(OpCodes.Call,equal));
        il.InsertBefore(send,il.Create(OpCodes.Brfalse,next));
        il.InsertBefore(send,il.Create(OpCodes.Ret));
        il.InsertBefore(send,next);
        il.InsertBefore(send,il.Create(OpCodes.Ldc_I4_1));
        il.InsertBefore(send,il.Create(OpCodes.Add));
        il.InsertBefore(send,il.Create(OpCodes.Stloc,index));
        il.InsertBefore(send,il.Create(OpCodes.Br,test));
    }

    static void PatchSurfaces(ModuleDefinition game)
    {
        var voxel=game.GetType("Brix.Engine.Voxel");
        var surface=game.GetType("Brix.Engine.VoxelSurface");
        var fields=surface.Fields.Where(f=>f.IsLiteral).OrderBy(f=>(int)f.Constant).ToArray();
        var methods=voxel.Methods.Where(m=>m.Name=="GetSurfaceName" && m.IsStatic && m.Parameters.Count==1);
        var byType=methods.Single(m=>m.Parameters[0].ParameterType==surface);
        var byPoint=methods.Single(m=>m.Parameters[0].ParameterType.FullName=="Brix.Engine.XYZ");
        var lookup=(MethodReference)byPoint.Body.Instructions.Single(i=>i.Offset==0x0b).Operand;
        if(byType.Body.CodeSize!=22 || byPoint.Body.CodeSize!=27 ||
           lookup.Name!="GetSurfaceType" || lookup.ReturnType!=surface ||
           fields.Length!=15 || fields.Where((f,i)=>(int)f.Constant!=i-1).Any())
            throw new InvalidDataException("Voxel.GetSurfaceName version");

        // The enum is dense from Empty (-1) through Clover (13). Resolve the
        // names at patch time, preserving Enum.GetName's null for other values.
        byType.Body=new MethodBody(byType);
        var il=byType.Body.GetILProcessor();
        var labels=fields.Select(f=>il.Create(OpCodes.Ldstr,f.Name)).ToArray();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Switch,labels);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
        foreach(var label in labels) {
            il.Append(label);
            il.Emit(OpCodes.Ret);
        }
        byPoint.Body=new MethodBody(byPoint);
        il=byPoint.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,lookup);
        il.Emit(OpCodes.Call,byType);
        il.Emit(OpCodes.Ret);
    }
}
