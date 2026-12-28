using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class RtsLogisticsPatch
{
    const string AI = "Brix.Game.AI.";

    static MethodDefinition Method(TypeDefinition type, string name)
    {
        return type.Methods.Single(m => m.Name == name);
    }

    static Instruction CallSite(MethodDefinition method, string target, string name)
    {
        return method.Body.Instructions.Single(i => {
            var call = i.Operand as MethodReference;
            return (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt) &&
                call != null && call.Name == name && call.DeclaringType.Name == target;
        });
    }

    static void WithWorkSite(TypeDefinition type, string method, string target, string oldCall,
        MethodReference replacement)
    {
        var m = Method(type, method);
        var call = CallSite(m, target, oldCall);
        if (m.IsStatic) throw new InvalidDataException(m.FullName);
        // Existing branch targets must land on the newly added argument.
        call.OpCode = OpCodes.Ldarg_0;
        call.Operand = null;
        m.Body.GetILProcessor().InsertAfter(call, Instruction.Create(OpCodes.Call, replacement));
    }

    public static void Apply(ModuleDefinition game, ModuleDefinition src)
    {
        var runtime = src.GetType("RtsLogistics");
        Func<string, MethodReference> hook = name => game.ImportReference(Method(runtime, name));
        var labor = game.GetType(AI+"Labor");
        var lookup = new FieldDefinition("CSP_logistics", FieldAttributes.Assembly | FieldAttributes.NotSerialized,
            game.ImportReference(runtime.NestedTypes.Single(t => t.Name == "Lookup")));
        labor.Fields.Add(lookup);
        var project = game.GetType(AI+"Project");
        foreach (var name in new[]{"VerifyStorageForAll","VerifyOneStorageFor","VerifyResourceAccessFor"}) {
            bool storage = name!="VerifyResourceAccessFor";
            var call = CallSite(Method(project, name), "Labor", storage ? "BestRecepteurToStore" : "Find");
            call.OpCode = OpCodes.Call;
            call.Operand = hook(storage ? "CheckStorage" : "CheckResources");
        }
        foreach (var name in new[]{"resourceCache","bestRecepteurCache"}) {
            var stamp = labor.Methods.Single(m => m.Name.StartsWith("<"+name+">", StringComparison.Ordinal)
                && m.ReturnType.MetadataType == MetadataType.Int64);
            var end = stamp.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
            var il = stamp.Body.GetILProcessor();
            il.InsertBefore(end, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(end, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(end, il.Create(OpCodes.Ldflda, lookup));
            il.InsertBefore(end, il.Create(OpCodes.Call, hook("Stamp")));
        }

        // StoragePatch has already rebuilt both delegates. Reject a distant
        // candidate before ranking, including plain loose objects. This leaves
        // tool-rack selection, tactical searches and explicit transfers intact.
        var utility = game.GetType(AI+"KnowledgeSpace.KnowledgeUtility");
        foreach (var name in new[]{"GetStorageDistance","GetPickupDistance"}) {
            var factory = Method(utility, name);
            var select = ((MethodReference)factory.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldftn).Operand).Resolve();
            if (!select.IsStatic || select.Parameters[0].ParameterType.FullName != labor.FullName ||
                select.ReturnType.MetadataType != MetadataType.Single) throw new InvalidDataException(select.FullName);
            var il = select.Body.GetILProcessor();
            var first = select.Body.Instructions.First();
            // The original scorer handles queries without an agent. Never
            // dereference the per-worker lookup in that case.
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Ldflda, lookup));
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(first, il.Create(OpCodes.Call, hook("Candidate")));
            il.InsertBefore(first, il.Create(OpCodes.Brtrue, first));
            il.InsertBefore(first, il.Create(OpCodes.Ldc_R4, float.MaxValue));
            il.InsertBefore(first, il.Create(OpCodes.Ret));
        }

        // BuildClaims.Find supplies the blueprint site for both ingredient searches.
        WithWorkSite(game.GetType(AI+"LandscapeGoal"),"IsMatchFor","Labor","Find",hook("ForProfile"));
        WithWorkSite(game.GetType(AI+"CleanUpGoal"),"IsMatchFor","Labor","BestRecepteurToStore",hook("Storage"));
        WithWorkSite(game.GetType(AI+"StorableGoal"),"CanTakeAndStore","Labor","BestRecepteurToStore",hook("Storage"));
        var station = game.GetType("Brix.Game.Components.CraftingStation");
        WithWorkSite(station,"CanFetch","Func`2","Invoke",hook("ForRecipe"));
        foreach (var name in new[]{"CanPickUpRessource","CanPickUpProduction"})
            WithWorkSite(station,name,"Labor","BestRecepteurToStore",hook("Storage"));

        var gun = game.GetType("Brix.Game.Components.CatapultSpace.CatapultOperations");
        WithWorkSite(gun,"DecideWhatToDo","Labor","Find",hook("ForProfile"));
        var decide = Method(gun, "DecideWhatToDo");
        var hasAmmo = CallSite(decide,"CatapultOperations","CatapultHasAmmo").Next;
        if (hasAmmo.OpCode != OpCodes.Brtrue) throw new InvalidDataException(decide.FullName);
        var body = decide.Body.GetILProcessor();
        var load = hasAmmo.Next;
        body.InsertBefore(load, body.Create(OpCodes.Ldarg_1));
        body.InsertBefore(load, body.Create(OpCodes.Call, hook("SeparateLoader")));
        body.InsertBefore(load, body.Create(OpCodes.Brtrue, (Instruction)hasAmmo.Operand));

        var db = game.GetType(AI+"ProjectDatabase");
        var add = Method(db, "Register");
        var remove = db.Methods.Single(m => m.Name.StartsWith("<Register>", StringComparison.Ordinal) &&
            m.Parameters.Count == 3 && m.Parameters[2].ParameterType.Name == "IOperable`1");
        Track(add, OpCodes.Ldarg_1, hook("Register"));
        Track(remove, OpCodes.Ldarg_2, hook("Forget"));
        var clear = Method(db, "ClearAll");
        clear.Body.GetILProcessor().InsertBefore(clear.Body.Instructions.First(), Instruction.Create(OpCodes.Call, hook("Clear")));
    }

    static void Track(MethodDefinition method, OpCode load, MethodReference callback)
    {
        var il = method.Body.GetILProcessor();
        var first = method.Body.Instructions.First();
        il.InsertBefore(first, il.Create(load));
        il.InsertBefore(first, il.Create(OpCodes.Call, callback));
    }
}
