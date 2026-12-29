using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ForestCutPatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var tree=game.GetType("Brix.Legacy.DamagedTree");
        var strike=tree.Methods.Single(m=>m.Name=="Strike" && m.Parameters.Count==2);
        var job=game.GetType("Brix.Game.AI.TreeGoal/<SpawnAndAttackTree>c__AnonStorey0");
        var worker=job.Fields.Single(f=>f.Name=="labor");
        var attack=job.Methods.Single(m=>m.HasBody && m.Body.Instructions.Any(i=>i.Operand==strike));
        var hit=attack.Body.Instructions.Single(i=>i.Operand==strike);
        var burst=game.GetType("Brix.Legacy.DamagedTree/<Burst>c__Iterator0");
        var move=burst.Methods.Single(m=>m.Name=="MoveNext");
        var self=burst.Fields.Single(f=>f.Name=="$this");
        var explosionField=burst.Fields.Single(f=>f.Name=="explosion");
        var stump=move.Body.Instructions.Single(i=>i.Operand is FieldReference &&
            ((FieldReference)i.Operand).Name=="Wood_Stump");
        var explosion=move.Body.Instructions.Single(i=>i.Operand==explosionField && i.Offset<stump.Offset);
        var after=explosion.Next.Operand as Instruction;
        if(hit.OpCode!=OpCodes.Callvirt || strike.ReturnType.MetadataType!=MetadataType.Void ||
           strike.Parameters.Any(p=>p.ParameterType.MetadataType!=MetadataType.Int32) ||
           worker.FieldType.FullName!="Brix.Game.AI.Labor" || self.FieldType!=tree ||
           explosion.OpCode!=OpCodes.Ldfld || explosion.Next.OpCode!=OpCodes.Brtrue ||
           after==null || after.Previous.OpCode!=OpCodes.Pop ||
           !(after.Previous.Previous.Operand is MethodReference) ||
           ((MethodReference)after.Previous.Previous.Operand).Name!="CreateBlock" ||
           stump.Offset<=explosion.Next.Offset || stump.Offset>=after.Offset ||
           explosion.Previous.Previous.Operand!=after)
            throw new InvalidDataException("Unexpected tree strike or stump creation");

        var helper=runtime.GetType("ForestCut");
        var orderFor=game.ImportReference(helper.Methods.Single(m=>m.Name=="OrderFor"));
        var suppress=game.ImportReference(helper.Methods.Single(m=>m.Name=="SuppressStump"));
        // Server-only data, no RPC format change and no reference to a worker
        // or an order kept alive by a pooled tree.
        var skip=new FieldDefinition("cspSkipStump",FieldAttributes.Private|FieldAttributes.NotSerialized,
            game.TypeSystem.Boolean);
        tree.Fields.Add(skip);
        foreach(string name in new[]{"Go","ResetComponent"}){
            var init=tree.Methods.Single(m=>m.Name==name).Body.GetILProcessor();
            var start=init.Body.Instructions[0];
            init.InsertBefore(start,init.Create(OpCodes.Ldarg_0));
            init.InsertBefore(start,init.Create(OpCodes.Ldc_I4_0));
            init.InsertBefore(start,init.Create(OpCodes.Stfld,skip));
        }

        var wrapper=new MethodDefinition("CspStrike",MethodAttributes.Assembly|MethodAttributes.HideBySig,
            game.TypeSystem.Void);
        tree.Methods.Add(wrapper);
        wrapper.Parameters.Add(new ParameterDefinition(game.TypeSystem.Int32));
        wrapper.Parameters.Add(new ParameterDefinition(game.TypeSystem.Int32));
        wrapper.Parameters.Add(new ParameterDefinition(game.GetType("Brix.Game.AI.HarvestProject")));
        var il=wrapper.Body.GetILProcessor();
        var forward=il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Call,suppress);
        il.Emit(OpCodes.Brfalse,forward);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stfld,skip);
        il.Append(forward);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call,strike);
        il.Emit(OpCodes.Ret);

        il=attack.Body.GetILProcessor();
        il.InsertBefore(hit,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(hit,il.Create(OpCodes.Ldfld,worker));
        il.InsertBefore(hit,il.Create(OpCodes.Call,orderFor));
        hit.Operand=wrapper;

        // Keep both native guards (server and non-explosive damage). Jump
        // to the same continuation so only Wood_Stump creation is omitted.
        il=move.Body.GetILProcessor();
        var create=explosion.Next.Next;
        il.InsertBefore(create,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(create,il.Create(OpCodes.Ldfld,self));
        il.InsertBefore(create,il.Create(OpCodes.Ldfld,skip));
        il.InsertBefore(create,il.Create(OpCodes.Brtrue,after));
    }
}
