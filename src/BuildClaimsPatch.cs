using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class BuildClaimsPatch
{
    const string AI = "Brix.Game.AI.";

    static Instruction Call(MethodDefinition method, string name)
    {
        return method.Body.Instructions.Single(i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
            && ((MethodReference)i.Operand).Name == name);
    }

    // Keep the existing work sequence, its conditions and cancellation
    // signals. The extra argument is the state of this particular blueprint.
    static void Redirect(MethodDefinition method, string name, FieldDefinition state,
                         MethodReference hook, bool byRef)
    {
        var call = Call(method, name);
        var original = (MethodReference)call.Operand;
        if (original.ReturnType.FullName != hook.ReturnType.FullName ||
            original.Parameters.Count + (original.HasThis ? 2 : 1) != hook.Parameters.Count ||
            (!method.IsStatic && method.Name != "IsMatchFor") ||
            (method.IsStatic && method.Parameters[0].ParameterType != state.DeclaringType))
            throw new InvalidDataException("Unexpected build call in " + method.FullName);
        var il = method.Body.GetILProcessor();
        il.InsertBefore(call, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(call, il.Create(byRef ? OpCodes.Ldflda : OpCodes.Ldfld, state));
        call.OpCode = OpCodes.Call;
        call.Operand = hook;
    }

    public static void Apply(ModuleDefinition game, ModuleDefinition src)
    {
        var builder = game.GetType(AI + "BuildGoal");
        var runtime = src.GetType("BuildClaims");
        Func<string, MethodReference> hook = name => game.ImportReference(runtime.Methods.Single(m => m.Name == name));
        Func<string, MethodDefinition> method = name => builder.Methods.Single(m => m.Name == name);
        var field = new FieldDefinition("cspBuildClaims", FieldAttributes.NotSerialized |
            FieldAttributes.Assembly, game.TypeSystem.Object);
        builder.Fields.Add(field);
        var match = method("IsMatchFor");
        var find = Call(match, "Find").Previous.Previous.Previous;
        var busy = match.Body.Instructions.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName.Contains("/GoalTooCrowded>")).Previous;
        if (find.Offset != 0x14e || find.OpCode != OpCodes.Ldarg_1 || busy.OpCode != OpCodes.Ldarg_2)
            throw new InvalidDataException("Unexpected build goal match");
        var matcher = match.Body.GetILProcessor();
        matcher.InsertBefore(find, matcher.Create(OpCodes.Ldarg_0));
        matcher.InsertBefore(find, matcher.Create(OpCodes.Ldarg_0));
        matcher.InsertBefore(find, matcher.Create(OpCodes.Ldfld, field));
        matcher.InsertBefore(find, matcher.Create(OpCodes.Call, hook("AllInTransit")));
        matcher.InsertBefore(find, matcher.Create(OpCodes.Brtrue, busy));
        Redirect(match, "Find", field, hook("Find"), false);
        Redirect(method("<GetWorkNode>m__2"), "GoStoreIn", field, hook("Store"), true);
        Redirect(method("<GetWorkNode>m__3"), "FindAndPickUp", field, hook("Pickup"), true);
        Redirect(method("<GetWorkNode>m__4"), "GoStoreIn", field, hook("Store"), true);

        // The task has a single finally path for cancellation, failure and
        // success. Release before WorkEnded can trigger a new assignment.
        var unassign = game.GetType(AI + "Goal").Methods.Single(m => m.Name == "UnassignWorker");
        var il = unassign.Body.GetILProcessor();
        var start = unassign.Body.Instructions.First();
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Isinst, builder));
        il.InsertBefore(start, il.Create(OpCodes.Brfalse, start));
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Castclass, builder));
        il.InsertBefore(start, il.Create(OpCodes.Ldfld, field));
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(start, il.Create(OpCodes.Call, hook("End")));

        // Recheck the remaining count immediately before a worker takes the
        // goods. Reuse the game's native failure branch for an obsolete trip.
        var take = game.GetType(AI + "Nodes.PickUpNode").Methods.Single(m => m.Name == "TakeSome");
        var fail = Call(take, "get_Get");
        if (take.Body.CodeSize != 0x39 || fail.Offset != 0x10 || !take.IsStatic ||
            take.Parameters[2].ParameterType.MetadataType != MetadataType.Int32)
            throw new InvalidDataException("Unexpected TakeSome body");
        var getter = game.GetType(AI + "Labor").Methods.Single(m => m.Name == "get_Goal");
        var goal = new VariableDefinition(builder);
        take.Body.Variables.Add(goal);
        il = take.Body.GetILProcessor();
        start = take.Body.Instructions.First();
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Callvirt, getter));
        il.InsertBefore(start, il.Create(OpCodes.Isinst, builder));
        il.InsertBefore(start, il.Create(OpCodes.Stloc, goal));
        il.InsertBefore(start, il.Create(OpCodes.Ldloc, goal));
        il.InsertBefore(start, il.Create(OpCodes.Brfalse, start));
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(start, il.Create(OpCodes.Ldarga, take.Parameters[2]));
        il.InsertBefore(start, il.Create(OpCodes.Ldloc, goal));
        il.InsertBefore(start, il.Create(OpCodes.Ldfld, field));
        il.InsertBefore(start, il.Create(OpCodes.Call, hook("BeforeTake")));
        il.InsertBefore(start, il.Create(OpCodes.Brfalse, fail));

        // A pooled blueprint may disappear before the cancelled task gets
        // to run its finally block. Never share its ledger with the next plan.
        var reset = game.GetType("Brix.Game.Components.Blueprint").Methods.Single(m => m.Name == "ResetComponent");
        var component = new GenericInstanceMethod(((GenericInstanceMethod)Call(getter,"GetComponent").Operand).ElementMethod);
        component.GenericArguments.Add(builder);
        var gameObject = (MethodReference)Call(method("Initialize"), "get_gameObject").Operand;
        var previous = new VariableDefinition(builder);
        reset.Body.Variables.Add(previous);
        il = reset.Body.GetILProcessor();
        start = reset.Body.Instructions.First();
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Call, gameObject));
        il.InsertBefore(start, il.Create(OpCodes.Callvirt, component));
        il.InsertBefore(start, il.Create(OpCodes.Stloc, previous));
        il.InsertBefore(start, il.Create(OpCodes.Ldloc, previous));
        il.InsertBefore(start, il.Create(OpCodes.Brfalse, start));
        il.InsertBefore(start, il.Create(OpCodes.Ldloc, previous));
        il.InsertBefore(start, il.Create(OpCodes.Ldnull));
        il.InsertBefore(start, il.Create(OpCodes.Stfld, field));
    }
}
