using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class RtsControlsPatch
{
    static Instruction Call(MethodDefinition fn, string name)
    {
        return fn.Body.Instructions.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name == name);
    }

    static void Before(MethodDefinition fn, Instruction next, params Instruction[] additions)
    {
        var il = fn.Body.GetILProcessor();
        foreach (var instruction in additions) il.InsertBefore(next, instruction);
    }

    public static void Apply(ModuleDefinition game, ModuleDefinition src)
    {
        var runtime = src.GetType("RtsControls");
        Func<string, MethodReference> hook = name => game.ImportReference(
            runtime.Methods.Single(m => m.Name == name));
        var picker = game.GetType("Brix.Input.PickerOrderGiver");
        var cmd = game.GetType("Brix.Game.Network.UNetContextualCmd");
        var project = game.GetType("Brix.Game.Network.UNetProjectCmd");
        var worker = game.GetType("Brix.Game.AI.Labor");
        var orders = game.GetType("Brix.Game.AI.BaseLabor").Fields.Single(f => f.Name == "InstructionQueue");
        var direct = picker.Methods.Where(m => m.Name == "DirectOrder").ToArray();
        if (direct.Length != 2) throw new InvalidDataException("RTS direct orders");
        foreach (var fn in direct)
            Before(fn, Call(fn, "GetActionType").Next, Instruction.Create(OpCodes.Call, hook("LocalAction")));

        // Only remap the terrain attack predicate. Multi-select, the hand
        // cursor and the independent hostile-target predicate keep their inputs.
        var cursor = game.GetType("Brix.Input.CursorController");
        var states = cursor.Fields.Single(f => f.Name == "cursorStates");
        var flag = new FieldDefinition("CSP_MoveAttack", FieldAttributes.Private | FieldAttributes.NotSerialized,
                                       game.TypeSystem.Boolean);
        cursor.Fields.Add(flag);
        var terrain = cursor.Methods.Single(m => m.Name == "HoveringTerrain_PressingShift_WithSelectedBricktron");
        var alt = Call(terrain, "get_AlternateAction");
        if (alt.Previous.OpCode != OpCodes.Ldarg_0 || alt.Next.OpCode != OpCodes.Brfalse)
            throw new InvalidDataException("RTS terrain cursor");
        alt.OpCode = OpCodes.Ldfld;
        alt.Operand = flag;
        var update = cursor.Methods.Single(m => m.Name == "Update");
        Before(update, update.Body.Instructions.First(),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, states),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, flag),
            Instruction.Create(OpCodes.Call, hook("UpdateMoveCursor")));

        // A second queued interaction with the same object is intentional.
        // Keep the existing timing and subject cache for ordinary clicks.
        var accept = picker.Methods.Single(m => m.Name == "AcceptNewOrder");
        var compare = accept.Body.Instructions.First(i => i.OpCode == OpCodes.Bne_Un);
        var cache = (Instruction)compare.Operand;
        var begin = accept.Body.Instructions.First(i => i.OpCode == OpCodes.Stfld &&
            ((FieldReference)i.Operand).Name == "$this").Next;
        if (accept.Parameters.Count != 4 || cache.OpCode != OpCodes.Ldarg_0)
            throw new InvalidDataException("RTS repeated orders");
        Before(accept, begin,
            Instruction.Create(OpCodes.Ldarg, accept.Parameters[3]),
            Instruction.Create(OpCodes.Call, hook("IsAppend")),
            Instruction.Create(OpCodes.Brtrue, cache));

        foreach (string suffix in new[] { "Vector", "GameObject" }) {
            string name = "CmdBatchedContextualAction" + suffix;
            var receive = cmd.Methods.Single(m => m.Name == name);
            var construct = Call(receive, "isInQueueMode").Next;
            var resolve = Call(receive, "Resolve");
            var write = cmd.Methods.Single(m => m.Name == "Call" + name);
            var read = cmd.Methods.Single(m => m.Name == "InvokeCmd" + name);
            if (construct.OpCode != OpCodes.Newobj ||
                ((MethodReference)construct.Operand).DeclaringType.FullName != "Brix.Input.ContextualOrders.ContextualAction" ||
                Call(receive, "Contains").Offset >= construct.Offset ||
                !write.Body.Instructions.Any(i => i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).FullName.EndsWith("NetworkWriter::Write(System.Int32)")) ||
                Call(read, "ReadInt32").Next.OpCode != OpCodes.Callvirt)
                throw new InvalidDataException("RTS contextual orders " + suffix);
            // A dropped target must not cancel an in-progress order. Null
            // actors must be pruned before the native formation is initialized.
            var reserve = Call(receive, "Reserve");
            var ret = receive.Body.Instructions.Last();
            if (reserve != receive.Body.Instructions.First() || ret.OpCode != OpCodes.Ret)
                throw new InvalidDataException("RTS contextual selection");
            if (suffix == "GameObject")
                Before(receive, reserve, Instruction.Create(OpCodes.Ldarg_2),
                    Instruction.Create(OpCodes.Call, hook("ValidTarget")), Instruction.Create(OpCodes.Brfalse, ret));
            Before(receive, reserve, Instruction.Create(OpCodes.Ldarga, receive.Parameters[0]),
                Instruction.Create(OpCodes.Call, hook("LiveSelection")), Instruction.Create(OpCodes.Brfalse, ret));
            // The native affiliation/owner check precedes construction for
            // each individual actor, both locally and on the remote path.
            Before(receive, construct, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1));
            construct.OpCode = OpCodes.Call;
            construct.Operand = hook("Receive");
            resolve.OpCode = OpCodes.Call;
            resolve.Operand = hook("Resolve");
        }

        var stop = cmd.Methods.Single(m => m.Name == "CmdStop");
        Before(stop, Call(stop, "get_AbortWorkSignal"),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Call, hook("Cancel")));
        var reset = worker.Methods.Single(m => m.Name == "ResetComponent");
        Before(reset, reset.Body.Instructions.First(),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, hook("Cancel")));
        var move = project.Methods.Single(m => m.Name == "CmdAddMoveToGoal");
        if (move.Body.Variables[0].VariableType.FullName != worker.FullName)
            throw new InvalidDataException("RTS project move");
        Before(move, Call(move, "CheckLeftShift").Next,
            Instruction.Create(OpCodes.Ldloc_0), Instruction.Create(OpCodes.Call, hook("DropAtPoint")));

        // Labor.SendOrder normally clears both queues at entry, even when
        // BaseLabor is sending the instruction it has just dequeued.
        var send = worker.Methods.Single(m => m.Name == "SendOrder");
        var start = send.Body.Instructions.First();
        var resume = send.Body.Instructions.Single(i => i.Offset == 0x16);
        if (start.Next.Operand != orders || resume.OpCode != OpCodes.Ldarg_2 ||
            send.Body.Instructions.TakeWhile(i => i != resume).Count(i =>
                i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "Clear") != 2)
            throw new InvalidDataException("RTS instruction queue");
        Before(send, start,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, orders),
            Instruction.Create(OpCodes.Call, hook("KeepQueue")),
            Instruction.Create(OpCodes.Brtrue, resume));

    }
}
