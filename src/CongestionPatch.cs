using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class CongestionPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        var type=game.GetType("Brix.Game.AI.DestinationResolver");
        var repath=type.Methods.Single(m=>m.Name=="RepathMoveNext");
        var merge=type.Methods.Single(m=>m.Name=="MergePaths");
        var body=merge.Body;
        if(!merge.IsPrivate || repath.Body.CodeSize!=0x58 || body.CodeSize!=0x53a ||
           repath.Body.Instructions.Single(i=>i.Offset==0x35).Operand!=merge)
            throw new InvalidDataException("DestinationResolver version");

        // Search was the first operation of the private MergePaths. Leave
        // unsuccessful attempts out of the three synchronized collection pools.
        var search=CallAt(body,1,"Search");
        var release=CallAt(repath.Body,0x3d,"Release");
        var request=CallAt(repath.Body,0x1c,"RequestList");
        var il=repath.Body.GetILProcessor();
        il.InsertBefore(request,Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(request,Instruction.Create(OpCodes.Callvirt,(MethodReference)search.Operand));
        il.InsertBefore(request,Instruction.Create(OpCodes.Brtrue,request));
        il.InsertBefore(request,Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(request,Instruction.Create(OpCodes.Call,(MethodReference)release.Operand));
        il.InsertBefore(request,Instruction.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(request,Instruction.Create(OpCodes.Ret));
        il=body.GetILProcessor();
        while(body.Instructions[0].Offset<0x0d)il.Remove(body.Instructions[0]);

        // Each loop tests GetNth(index) and immediately requests the same
        // node again. Keep the first read, which advances the lazy iterator.
        var node=new VariableDefinition(((MethodReference)CallAt(body,0x56,"GetNth").Operand).ReturnType);
        body.Variables.Add(node);
        ReuseNode(body,node,0x36,0x56);
        ReuseNode(body,node,0x391,0x3c3);
        ReuseNode(body,node,0x427,0x481);

        // The first loop already built XYZ -> last index. If cells repeat,
        // retain the original forward scan, which selects the FIRST occurrence.
        var contains=CallAt(body,0x35b,"ContainsKey");
        var get=(MethodReference)CallAt(body,0x2a2,"GetValueOrDefault").Operand;
        var count=new MethodReference("get_Count",game.TypeSystem.Int32,merge.Parameters[2].ParameterType){HasThis=true};
        var scan=(Instruction)contains.Next.Operand;
        var tail=body.Instructions.Single(i=>i.Offset==0x3ee);
        if(scan.Offset!=0x37e || body.Variables[23].VariableType.FullName!="Brix.Engine.XYZ" ||
           body.Variables[24].VariableType.MetadataType!=MetadataType.Int32)
            throw new InvalidDataException("MergePaths contact index");
        var test=Instruction.Create(OpCodes.Ldarg_3);
        contains.Next.Operand=test;
        il.InsertBefore(scan,test);
        il.InsertBefore(scan,Instruction.Create(OpCodes.Callvirt,count));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Bne_Un,scan));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Ldarg_3));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Ldloc,body.Variables[23]));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Call,get));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Stloc,body.Variables[24]));
        il.InsertBefore(scan,Instruction.Create(OpCodes.Br,tail));
    }

    static Instruction CallAt(MethodBody body,int offset,string name)
    {
        return body.Instructions.Single(i=>i.Offset==offset &&
            (i.OpCode==OpCodes.Call || i.OpCode==OpCodes.Callvirt) && ((MethodReference)i.Operand).Name==name);
    }

    static void ReuseNode(MethodBody body,VariableDefinition node,int readOffset,int guardOffset)
    {
        var read=CallAt(body,readOffset,"GetNth");
        var guard=CallAt(body,guardOffset,"GetNth");
        var load=read.Previous.Previous.Previous;
        if(load.OpCode!=OpCodes.Ldarg_0 || guard.Next.OpCode!=OpCodes.Brtrue ||
           read.Previous.OpCode!=guard.Previous.OpCode || read.Previous.Operand!=guard.Previous.Operand)
            throw new InvalidDataException("MergePaths node loop");
        var il=body.GetILProcessor();
        il.InsertBefore(guard.Next,Instruction.Create(OpCodes.Dup));
        il.InsertAfter(guard.Next,Instruction.Create(OpCodes.Stloc,node));
        load.OpCode=OpCodes.Ldloc;
        load.Operand=node;
        while(load.Next!=read)il.Remove(load.Next);
        il.Remove(read);
    }
}
