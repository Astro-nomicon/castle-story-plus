using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PathMemoryPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        var type=game.GetType("Brix.Game.AI.DestinationIterator");
        var path=game.GetType("Brix.Game.AI.Path");
        var nodes=path.Fields.Single(f=>f.Name=="nodes");
        var cached=type.Fields.Single(f=>f.Name=="Nodes");
        var current=type.Fields.Single(f=>f.Name=="NodesEnumerator");
        var body=type.Methods.Single(m=>m.Name=="Replace").Body;
        var nth=type.Methods.Single(m=>m.Name=="GetNth");
        var original=body.Instructions.Single(i=>i.Offset==0x28);
        var reset=body.Instructions.Single(i=>i.Offset==0x40);
        var skipDispose=body.Instructions.Single(i=>i.Offset==0x18);
        var getter=path.Methods.Single(m=>m.Name=="get_NodesEnumerator");
        if(body.CodeSize!=0x48 || nth.Body.CodeSize!=0x8c ||
           skipDispose.OpCode!=OpCodes.Brfalse || skipDispose.Operand!=original ||
           body.Instructions.Single(i=>i.Offset==0x3a).Operand!=nth ||
           (int)body.Instructions.Single(i=>i.Offset==0x35).Operand!=10000 ||
           getter.Body.CodeSize!=0x11 || getter.Body.Instructions[1].Operand!=nodes ||
           getter.Body.Instructions[3].OpCode!=OpCodes.Box || !nodes.IsPublic ||
           cached.FieldType.FullName!=nodes.FieldType.FullName ||
           nodes.FieldType.FullName!="System.Collections.Generic.List`1<Brix.Game.AI.WalkNode>")
            throw new InvalidDataException("DestinationIterator.Replace path version");

        // Replace already cleared Nodes and disposed the previous iterator.
        // Its GetNth(10000) exhausts ordinary paths of at most 10000 entries,
        // leaving NodesEnumerator null. Copy exactly that list in bulk. Keep
        // lazy, derived and longer paths on the original enumerator code.
        var list=(GenericInstanceType)nodes.FieldType;
        var sequence=new GenericInstanceType(game.GetTypeReferences().Single(t=>
            t.FullName=="System.Collections.Generic.IEnumerable`1"));
        sequence.GenericArguments.Add(list.ElementType.GenericParameters[0]);
        var addRange=new MethodReference("AddRange",game.TypeSystem.Void,list){HasThis=true};
        addRange.Parameters.Add(new ParameterDefinition(sequence));
        var count=new MethodReference("get_Count",game.TypeSystem.Int32,list){HasThis=true};
        var methods=game.GetMemberReferences().OfType<MethodReference>();
        var getType=methods.Single(m=>m.Name=="GetType" && m.DeclaringType.FullName=="System.Object");
        var fromHandle=methods.Single(m=>m.Name=="GetTypeFromHandle" && m.DeclaringType.FullName=="System.Type");
        var source=new VariableDefinition(list);
        body.Variables.Add(source);
        var il=body.GetILProcessor();
        var first=Instruction.Create(OpCodes.Ldarg_1);
        skipDispose.Operand=first;
        il.InsertBefore(original,first);
        il.InsertBefore(original,Instruction.Create(OpCodes.Callvirt,getType));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldtoken,path));
        il.InsertBefore(original,Instruction.Create(OpCodes.Call,fromHandle));
        il.InsertBefore(original,Instruction.Create(OpCodes.Bne_Un,original));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_1));
        il.InsertBefore(original,Instruction.Create(OpCodes.Castclass,path));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldfld,nodes));
        il.InsertBefore(original,Instruction.Create(OpCodes.Stloc,source));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldloc,source));
        il.InsertBefore(original,Instruction.Create(OpCodes.Callvirt,getType));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldtoken,list));
        il.InsertBefore(original,Instruction.Create(OpCodes.Call,fromHandle));
        il.InsertBefore(original,Instruction.Create(OpCodes.Bne_Un,original));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldloc,source));
        il.InsertBefore(original,Instruction.Create(OpCodes.Callvirt,count));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldc_I4,10000));
        il.InsertBefore(original,Instruction.Create(OpCodes.Bgt,original));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldnull));
        il.InsertBefore(original,Instruction.Create(OpCodes.Stfld,current));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldfld,cached));
        il.InsertBefore(original,Instruction.Create(OpCodes.Ldloc,source));
        il.InsertBefore(original,Instruction.Create(OpCodes.Callvirt,addRange));
        il.InsertBefore(original,Instruction.Create(OpCodes.Br,reset));
    }
}
