using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ForestGuardPatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var guard=runtime.GetType("ForestGuard");
        Func<string,MethodReference> hook=name=>game.ImportReference(guard.Methods.Single(m=>m.Name==name));
        var filter=hook("Filter");
        var young=hook("YoungAt");
        var watch=hook("Watch");

        // Filter the pooled set of standing trees before ForestOrders.Plan
        // can replace it with planting sites. No TreeRegistry query changes.
        var refresh=game.GetType("Brix.Game.AI.TreeGoalProvider").Methods.Single(m=>m.Name=="Refresh");
        var save=Call(refresh,"ToPooledHashSet").Next;
        if(save.OpCode!=OpCodes.Stloc_0 ||
           refresh.Body.Variables[0].VariableType.FullName!=filter.Parameters[0].ParameterType.FullName)
            throw new InvalidDataException("Unexpected tree search results");
        var il=refresh.Body.GetILProcessor();
        il.InsertBefore(save,il.Create(OpCodes.Dup));
        il.InsertBefore(save,il.Create(OpCodes.Call,filter));

        // A direct order uses a separate transient TreeGoal. Reject it on
        // the host before fetching a tool or spawning that goal.
        var manual=game.GetType("Brix.Game.AI.Nodes.WorkNode").Methods.Single(m=>m.Name=="CutTree");
        var position=(MethodReference)Call(manual,"get_Position").Operand;
        var empty=game.GetType("Motus.Behavior.Node").Methods.Single(m=>m.Name=="get_Empty");
        if(!manual.IsStatic || manual.Parameters.Count!=2 ||
           manual.Parameters[1].ParameterType.FullName!=position.DeclaringType.FullName ||
           position.ReturnType.FullName!=young.Parameters[0].ParameterType.FullName ||
           manual.ReturnType.FullName!=empty.DeclaringType.FullName)
            throw new InvalidDataException("Unexpected direct tree order");
        il=manual.Body.GetILProcessor();
        var first=manual.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,il.Create(OpCodes.Callvirt,position));
        il.InsertBefore(first,il.Create(OpCodes.Call,young));
        il.InsertBefore(first,il.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,il.Create(OpCodes.Call,empty));
        il.InsertBefore(first,il.Create(OpCodes.Ret));

        // The native generator is exclusive to axes. The planting generator
        // is separate, and damage from terrain changes and blasts bypasses it.
        var tree=game.GetType("Brix.Game.AI.TreeGoal");
        var generator=tree.Fields.Single(f=>f.Name=="generator");
        var awake=tree.Methods.Single(m=>m.Name=="Awake");
        if(generator.FieldType.FullName!=watch.Parameters[0].ParameterType.FullName ||
           awake.Body.Instructions.Any(i=>i.Operand is FieldReference &&
               ((FieldReference)i.Operand).Name=="WorkInvalidCondition"))
            throw new InvalidDataException("Unexpected axe generator");
        il=awake.Body.GetILProcessor();
        var end=awake.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(end,il.Create(OpCodes.Ldfld,generator));
        il.InsertBefore(end,il.Create(OpCodes.Call,watch));

        // Hide the cut action in the command menu and the axe cursor.
        var rules=game.GetType("Brix.Game.Rules.TerrainRules").Methods.Single(m=>m.Name=="CanCutTreesAt");
        if(rules.IsStatic || rules.Parameters.Count!=1 || rules.ReturnType.MetadataType!=MetadataType.Boolean ||
           rules.Parameters[0].ParameterType.FullName!=young.Parameters[0].ParameterType.FullName)
            throw new InvalidDataException("Unexpected tree cutting rule");
        il=rules.Body.GetILProcessor();
        first=rules.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,il.Create(OpCodes.Call,young));
        il.InsertBefore(first,il.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,il.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(first,il.Create(OpCodes.Ret));

        var cursor=game.GetType("Brix.Input.CursorController");
        var canChop=cursor.Methods.Single(m=>m.Name=="HoveringTree_WithSelectedBricktron_AbleToChopTrees");
        var hover=cursor.Methods.Single(m=>m.Name=="get_HoveredTree");
        var test=Call(canChop,"get_IsHoveringTree").Next;
        if(test.OpCode!=OpCodes.Brfalse || ((Instruction)test.Operand).OpCode!=OpCodes.Ldc_I4_0 ||
           hover.ReturnType.FullName!=young.Parameters[0].ParameterType.FullName)
            throw new InvalidDataException("Unexpected tree cursor");
        il=canChop.Body.GetILProcessor();
        first=test.Next;
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Call,hover));
        il.InsertBefore(first,il.Create(OpCodes.Call,young));
        il.InsertBefore(first,il.Create(OpCodes.Brtrue,(Instruction)test.Operand));
    }

    static Instruction Call(MethodDefinition method,string name)
    {
        return method.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name==name);
    }
}
