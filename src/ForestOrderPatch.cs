using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ForestOrderPatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var orders=runtime.GetType("ForestOrders");
        Func<string,MethodReference> hook=name=>game.ImportReference(orders.Methods.Single(m=>m.Name==name));
        var project=game.GetType("Brix.Game.AI.HarvestProject");
        var data=game.GetType("HarvestData");
        var tree=game.GetType("Brix.Game.AI.TreeGoal");
        var provider=game.GetType("Brix.Game.AI.TreeGoalProvider");

        var remove=game.GetType("Brix.Legacy.TreeRegistry").Methods.Single(m=>m.Name=="Remove");
        var notify=remove.Body.Instructions.Single(i=>i.Operand is FieldReference &&
            ((FieldReference)i.Operand).Name=="TreeChanged");
        // The successful Dictionary.Remove branch jumps here. Keep the
        // branch target in place and restore the original signal load.
        var signal=(FieldReference)notify.Operand;
        var removal=game.ImportReference(runtime.GetType("ForestGrowth").Methods.Single(m=>m.Name=="Removed"));
        var editor=remove.Body.GetILProcessor();
        var argument=notify.Next;
        notify.OpCode=OpCodes.Ldarg_0;
        notify.Operand=null;
        editor.InsertBefore(argument,editor.Create(OpCodes.Ldarg_1));
        editor.InsertBefore(argument,editor.Create(OpCodes.Call,removal));
        editor.InsertBefore(argument,editor.Create(OpCodes.Ldsfld,signal));

        // Preserve the raw bits on the wire and in HarvestData.Toggle. Only
        // expose regular resource flags to the existing harvest filters.
        var get=project.Methods.Single(m=>m.Name=="get_AcceptedTypes");
        var il=get.Body.GetILProcessor();
        il.InsertBefore(get.Body.Instructions.Last(),il.Create(OpCodes.Call,hook("Filter")));
        var meta=data.Methods.Single(m=>m.Name=="GetHarvestMeta");
        il=meta.Body.GetILProcessor();
        var first=meta.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Call,hook("Meta")));
        il.InsertBefore(first,il.Create(OpCodes.Starg,meta.Parameters[0]));

        var change=project.Methods.Single(m=>m.Name=="SetResource");
        il=change.Body.GetILProcessor();
        first=change.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,il.Create(OpCodes.Call,hook("SetFilter")));
        il.InsertBefore(first,il.Create(OpCodes.Starg,change.Parameters[0]));
        var toggle=project.Methods.Single(m=>m.Name=="ToggleResource");
        il=toggle.Body.GetILProcessor();
        first=toggle.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,il.Create(OpCodes.Call,hook("CanToggle")));
        il.InsertBefore(first,il.Create(OpCodes.Brtrue,first));
        il.InsertBefore(first,il.Create(OpCodes.Ret));

        var open=project.Methods.Single(m=>m.Name=="OpenCloseProviders");
        var check=open.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="HasFlag");
        if(check.Previous.OpCode!=OpCodes.Ldc_I4_S || (sbyte)check.Previous.Operand!=16 ||
           check.Previous.Previous.Operand!=get)throw new InvalidDataException("Harvest tree filter");
        check.Previous.OpCode=OpCodes.Nop;
        check.Previous.Operand=null;
        check.Operand=hook("TreeWork");
        il=open.Body.GetILProcessor();
        var end=open.Body.Instructions.Last();
        il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(end,il.Create(OpCodes.Call,hook("OnChanged")));

        Skip(project,"CheckForAutoDelete",hook("IsForest"));
        Skip(game.GetType("LitterGoalProvider"),"Refresh",hook("SkipAuxiliary"));

        // ZoneDeCoupe draws a ring under every tree independently of work
        // goals. Let planting use the native deselection branch, which also
        // clears leftover rings when a pooled logging order is reused.
        var zone=game.GetType("Brix.Legacy.ZoneDeCoupe");
        var draw=zone.Methods.Single(m=>m.Name=="Update");
        var selected=draw.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="op_Equality" &&
            i.Previous.Operand==zone.Fields.Single(f=>f.Name=="project"));
        var hide=selected.Next;
        if(hide.OpCode!=OpCodes.Brfalse && hide.OpCode!=OpCodes.Brfalse_S)
            throw new InvalidDataException("Harvest tree highlight");
        il=draw.Body.GetILProcessor();
        il.InsertBefore(hide,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(hide,il.Create(OpCodes.Call,hook("ShowCutTargets")));

        // Keep the normal collection/storage rules, restricting planting
        // orders to loose logs that obstruct a planned trunk.
        var cleanup=game.GetType("Brix.Game.AI.CleanUpGoalProvider").Methods.Single(m=>
            m.Name.StartsWith("<Initialize>") && m.HasBody && m.Body.Instructions.Any(i=>
                i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="NeedsGoal"));
        il=cleanup.Body.GetILProcessor();
        end=cleanup.Body.Instructions.Last();
        il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(end,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(end,il.Create(OpCodes.Call,hook("Cleanup")));
        var findLogs=cleanup.DeclaringType.Methods.Single(m=>m.Name=="RefreshCleanupGoals");
        var radius=findLogs.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="get_radius");
        il=findLogs.Body.GetILProcessor();
        il.InsertAfter(radius,il.Create(OpCodes.Ldarg_0));
        il.InsertAfter(radius.Next,il.Create(OpCodes.Call,hook("CleanupRadius")));

        var refresh=provider.Methods.Single(m=>m.Name=="Refresh");
        var plan=hook("Plan");
        first=refresh.Body.Instructions[0];
        var save=refresh.Body.Instructions.First(i=>i.OpCode==OpCodes.Stloc_0);
        if(first.OpCode!=OpCodes.Ldarg_0 || first.Next.Next.Next!=save ||
           ((MethodReference)first.Next.Operand).Name!="GetRegisteredTreesAroundBalise" ||
           refresh.Body.Variables[0].VariableType.FullName!=plan.ReturnType.FullName ||
           ((MethodReference)save.Previous.Operand).Name!="ToPooledHashSet")
            throw new InvalidDataException("Tree goal positions");
        // Both paths share the native goal delta, pool release and timer.
        // Branch directly to the store, past the guard for standing trees.
        il=refresh.Body.GetILProcessor();
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Call,plan));
        il.InsertBefore(first,il.Create(OpCodes.Dup));
        il.InsertBefore(first,il.Create(OpCodes.Brtrue,save));
        il.InsertBefore(first,il.Create(OpCodes.Pop));

        var valid=tree.Methods.Single(m=>m.Name=="IsValid");
        il=valid.Body.GetILProcessor();
        end=valid.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        // Existing branches target this instruction, so keep its identity.
        end.OpCode=OpCodes.Ldarg_0;
        il.Emit(OpCodes.Call,hook("Valid"));
        il.Emit(OpCodes.Ret);

        var priority=tree.Methods.Single(m=>m.Name=="PriorityFor");
        il=priority.Body.GetILProcessor();
        end=priority.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        end.OpCode=OpCodes.Ldarg_0;
        il.Emit(OpCodes.Call,game.ImportReference(runtime.GetType("ForestZone").Methods.Single(m=>m.Name=="Priority")));
        il.Emit(OpCodes.Ret);

        var match=tree.Methods.Single(m=>m.Name=="IsMatchFor");
        var reach=match.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="CanReach");
        il=match.Body.GetILProcessor();
        var branch=reach.Next;
        if(branch.OpCode.Code!=Code.Brtrue && branch.OpCode.Code!=Code.Brtrue_S)
            throw new InvalidDataException("Tree goal reachability");
        var approach=runtime.GetType("ForestLabor").Methods.Single(m=>m.Name=="CanApproach");
        il.InsertBefore(branch,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(branch,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(branch,il.Create(OpCodes.Call,game.ImportReference(approach)));

        // A pinned planter only has one candidate project. When another
        // worker reserves the last site or only hauling remains, the stock
        // selector propagates its final rejection out of LookForWork. End
        // this scan normally so the next decision tick can see new sites.
        var scan=game.GetType("Brix.Game.AI.Labor").Methods.Single(m=>m.Name=="TryWorkInProject");
        var failure=scan.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call &&
            ((MethodReference)i.Operand).Name=="Fail");
        var fail=(MethodReference)failure.Operand;
        var retry=hook("EndScan");
        if(fail.DeclaringType.FullName!="Motus.Behavior.Node" || fail.Parameters.Count!=1 ||
           fail.Parameters[0].ParameterType.FullName!=retry.Parameters[0].ParameterType.FullName ||
           fail.ReturnType.FullName!=retry.ReturnType.FullName || failure.Next.Next.Operand==null ||
           ((MethodReference)failure.Next.Next.Operand).Name!="Break")
            throw new InvalidDataException("Labor project scan");
        il=scan.Body.GetILProcessor();
        il.InsertBefore(failure,il.Create(OpCodes.Ldarg_0));
        failure.Operand=retry;

        var work=tree.Methods.Single(m=>m.Name=="GetWorkNode");
        il=work.Body.GetILProcessor();
        first=work.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,il.Create(OpCodes.Call,hook("PlantWork")));
        il.InsertBefore(first,il.Create(OpCodes.Dup));
        var fallback=il.Create(OpCodes.Pop);
        il.InsertBefore(first,il.Create(OpCodes.Brfalse,fallback));
        il.InsertBefore(first,il.Create(OpCodes.Ret));
        il.InsertBefore(first,fallback);

        // Restrict forest walking to the worker's approach for this job.
        // Keep the native terrain, trunk and structure collision checks.
        var navigation=game.GetType("Brix.Game.AI.SearchPathRequest");
        var search=navigation.Methods.Single(m=>m.Name=="InitDirectSearch");
        var path=hook("PlantingPath");
        var make=search.Body.Instructions.Single(i=>i.OpCode==OpCodes.Newobj &&
            ((MethodReference)i.Operand).DeclaringType.FullName==path.ReturnType.FullName);
        var ctor=(MethodReference)make.Operand;
        if(ctor.Parameters.Count+1!=path.Parameters.Count ||
           ctor.Parameters.Where((p,i)=>p.ParameterType.FullName!=path.Parameters[i].ParameterType.FullName).Any() ||
           path.Parameters.Last().ParameterType.FullName!=navigation.FullName)
            throw new InvalidDataException("Forest access for planting");
        il=search.Body.GetILProcessor();
        il.InsertBefore(make,il.Create(OpCodes.Ldarg_0));
        make.OpCode=OpCodes.Call;
        make.Operand=path;

        var picker=game.GetType("Brix.Input.BeaconPlacementPicker");
        var hover=picker.Methods.Single(m=>m.Name=="OnHoverTerrain");
        var beacon=picker.Fields.Single(f=>f.Name=="_beacon");
        il=hover.Body.GetILProcessor();
        var placed=hover.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="set_position");
        first=placed.Next;
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldfld,beacon));
        il.InsertBefore(first,il.Create(OpCodes.Call,hook("Preview")));
    }

    static void Skip(TypeDefinition type,string name,MethodReference test)
    {
        var method=type.Methods.Single(m=>m.Name==name);
        if(method.IsStatic || method.ReturnType.MetadataType!=MetadataType.Void)
            throw new InvalidDataException(name);
        var il=method.Body.GetILProcessor();
        var first=method.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Call,test));
        il.InsertBefore(first,il.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,il.Create(OpCodes.Ret));
    }
}
