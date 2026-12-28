using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ObstaclePatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition src)
    {
        var trees=game.GetType("Brix.Legacy.TreeRegistry");
        var near=trees.Methods.Single(m=>m.Name=="IsNearATree");
        var data=trees.Fields.Single(f=>f.Name=="_treeData");
        if(!data.IsPrivate || !data.IsInitOnly || near.Body.CodeSize!=0x3d ||
           !near.Body.Instructions.Any(i=>i.Operand==trees.Methods.Single(m=>m.Name=="HasTree")))
            throw new InvalidDataException("TreeRegistry query");

        var helper=src.GetType("ObstacleSearch");
        var changed=game.ImportReference(helper.Methods.Single(m=>m.Name=="Changed"));
        var query=game.ImportReference(helper.Methods.Single(m=>m.Name=="Near"));
        var version=new FieldDefinition("cspTreeVersion",FieldAttributes.Private |
            FieldAttributes.NotSerialized,game.TypeSystem.Int64);
        trees.Fields.Add(version);
        var ctor=trees.Methods.Single(m=>m.Name==".ctor");
        var baseCtor=ctor.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call &&
            ((MethodReference)i.Operand).Name==".ctor" &&
            ((MethodReference)i.Operand).DeclaringType.FullName==trees.BaseType.FullName);
        Invalidate(baseCtor,ctor,version,changed);
        // All changes go through these three writes, including translation.
        // Invalidate before any TreeChanged subscriber can run. For Remove
        // the original success flag remains on the stack, even on failure.
        foreach(var name in new[]{"Add","ModifyTree","Remove"}){
            var method=trees.Methods.Single(m=>m.Name==name && m.Parameters.Count==(name=="Remove"?1:2));
            string operation=name=="ModifyTree"?"set_Item":name;
            var write=method.Body.Instructions.Single(i=>i.OpCode==OpCodes.Callvirt &&
                ((MethodReference)i.Operand).DeclaringType.FullName==data.FieldType.FullName &&
                ((MethodReference)i.Operand).Name==operation);
            Invalidate(write,method,version,changed);
        }

        // Restrict reuse to AI queries. Keep the original neighborhood loop
        // for misses and all other callers, including map generation.
        var cached=new MethodDefinition("CspNearTree",MethodAttributes.Assembly |
            MethodAttributes.HideBySig,game.TypeSystem.Boolean);
        cached.Parameters.Add(new ParameterDefinition(near.Parameters.Single().ParameterType));
        trees.Methods.Add(cached);
        var il=cached.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda,version);
        il.Emit(OpCodes.Call,query);
        il.Emit(OpCodes.Ret);
        Redirect(game,"AI.Labor","UnstackFromNature",near,cached);
        Redirect(game,"AI.VoxelPresence","IsInForest",near,cached);
        Redirect(game,"Locomotion.LocomotionMovementState","IsInForest",near,cached);
        Redirect(game,"AI.SearchPathRequest","HasNatureAt",near,cached);
    }

    static void Redirect(ModuleDefinition game,string type,string method,MethodDefinition original,MethodDefinition cached)
    {
        var body=game.GetType("Brix.Game."+type).Methods.Single(m=>m.Name==method).Body;
        body.Instructions.Single(i=>i.OpCode==OpCodes.Callvirt && i.Operand==original).Operand=cached;
    }

    static void Invalidate(Instruction write,MethodDefinition method,FieldDefinition version,MethodReference changed)
    {
        var next=write.Next;
        var il=method.Body.GetILProcessor();
        il.InsertBefore(next,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(next,Instruction.Create(OpCodes.Ldflda,version));
        il.InsertBefore(next,Instruction.Create(OpCodes.Call,changed));
    }
}
