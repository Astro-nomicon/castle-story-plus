using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class StoragePatch
{
    internal static void Apply(ModuleDefinition game)
    {
        var utility = game.GetType("Brix.Game.AI.KnowledgeSpace.KnowledgeUtility");
        LazyDistance(utility, "StorageDistance", 3);
        LazyDistance(utility, "PickupDistance", 2);
    }

    static MethodReference Called(MethodDefinition method, string name)
    {
        return method.Body.Instructions.Where(i => i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
            .Select(i => (MethodReference)i.Operand).Single(m => m.Name == name);
    }

    static void LazyDistance(TypeDefinition utility, string name, int arity)
    {
        var factory = utility.Methods.Single(m => m.Name == "Get" + name);
        var score = utility.Methods.Single(m => m.Name == name);
        var selector = ((MethodReference)factory.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldftn).Operand).Resolve();
        var plain = Called(selector, "EuclidianDistance");
        var withReceiver = Called(selector, "WithRecepteur").Resolve();
        var receiver = Called(withReceiver, "get_recepteur");
        if (!selector.IsStatic || selector.Parameters.Count != arity ||
            selector.Body.CodeSize != (arity == 3 ? 50 : 44) ||
            selector.Parameters[1].ParameterType.FullName != receiver.DeclaringType.FullName ||
            withReceiver.Parameters.Count != 4 || withReceiver.Body.CodeSize != 46 ||
            score.Parameters[1].ParameterType.FullName != receiver.ReturnType.FullName ||
            Called(score, "EuclidianDistance").FullName != plain.FullName)
            throw new InvalidDataException(selector.FullName);

        // WithRecepteur takes an eagerly evaluated fallback. Use its original
        // lifetime checks and evaluate only the chosen distance. The candidate
        // and its receiver can differ, so keep both original scoring paths.
        selector.Body = new MethodBody(selector) { InitLocals = true };
        selector.Body.Variables.Add(new VariableDefinition(receiver.ReturnType));
        var il = selector.Body.GetILProcessor();
        var fallback = il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, Called(withReceiver, "IsNullOrReleased"));
        il.Emit(OpCodes.Brtrue, fallback);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, receiver);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Call, Called(withReceiver, "op_Implicit"));
        il.Emit(OpCodes.Brfalse, fallback);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc_0);
        if (arity == 3) il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, score);
        il.Emit(OpCodes.Ret);
        il.Append(fallback);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, plain);
        il.Emit(OpCodes.Ret);
    }
}
