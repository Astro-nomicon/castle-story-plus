using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PathCleanupPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        var owner=game.GetType("Brix.Pathfinding.Test.TestPathfinding");
        var registry=game.GetType("Brix.Game.AI.Pathfinding.PathNodeRegistry");
        var unroll=game.GetType("Brix.Game.AI.PathUnroll");
        var config=game.GetType("Brix.Utils.CoreConfigurator").Methods.Single(m=>m.Name=="Awake");
        var current=(MethodReference)config.Body.Instructions[0].Operand;
        var main=(FieldReference)config.Body.Instructions[1].Operand;
        var instance=owner.Fields.Single(f=>f.Name=="Instance" && f.IsStatic);
        var lod=owner.Fields.Single(f=>f.Name=="terrainLod" && !f.IsStatic);
        var registered=registry.Fields.Single(f=>f.Name=="TerrainLod" && f.IsPublic && f.IsStatic);
        var body=owner.Methods.Single(m=>m.Name=="OnDestroy").Body;
        var code=body.Instructions;
        if(body.CodeSize!=0x12 || code.Count!=6 || code[2].OpCode!=OpCodes.Callvirt ||
           ((MethodReference)code[2].Operand).FullName!="System.Void Brix.External.Signals.Signal::Invoke()" ||
           code[3].OpCode!=OpCodes.Ldnull || code[4].OpCode!=OpCodes.Stsfld ||
           code[4].Operand!=instance || code[5].OpCode!=OpCodes.Ret ||
           current.FullName!="System.Threading.Thread System.Threading.Thread::get_CurrentThread()" ||
           main.FullName!="System.Threading.Thread Brix.Utils.Threading::MainThread")
            throw new InvalidDataException("Pathfinding shutdown version");

        // LeaveGame starts a disconnect. Only the scene's final OnDestroy, after
        // Disconnected.Invoke(), owns cleanup. Compare CLR references because
        // Unity's equality operator can treat destroyed objects as null.
        var reset=code[3];
        var done=code[5];
        var il=body.GetILProcessor();
        il.InsertBefore(reset,il.Create(OpCodes.Ldsfld,instance));
        il.InsertBefore(reset,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(reset,il.Create(OpCodes.Bne_Un,done));
        il.InsertBefore(reset,il.Create(OpCodes.Call,current));
        il.InsertBefore(reset,il.Create(OpCodes.Ldsfld,main));
        il.InsertBefore(reset,il.Create(OpCodes.Bne_Un,reset));
        il.InsertBefore(reset,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ReleaseUnroll(unroll,owner)));
        il.InsertBefore(reset,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(reset,il.Create(OpCodes.Ldfld,lod));
        il.InsertBefore(reset,il.Create(OpCodes.Brfalse,reset));
        il.InsertBefore(reset,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(reset,il.Create(OpCodes.Ldfld,lod));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ReleaseLocation(game.GetType("Brix.Game.AI.Location"),lod)));
        il.InsertBefore(reset,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(reset,il.Create(OpCodes.Ldfld,lod));
        il.InsertBefore(reset,il.Create(OpCodes.Ldsfld,registered));
        il.InsertBefore(reset,il.Create(OpCodes.Bne_Un,reset));
        var requests=game.GetType("Brix.Game.AI.SearchPathRequest");
        var resolver=game.GetType("Brix.Game.AI.DestinationResolver");
        var melee=game.GetType("Brix.Game.AI.Nodes.AttackInfo/SearchMeleeTarget");
        il.InsertBefore(reset,il.Create(OpCodes.Call,ReleaseIdleRequests(requests,requests,"Make")));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ReleaseIdleRequests(
            game.GetType("Brix.Game.AI.DestinationRepathSearch"),resolver,"RepathMoveNext")));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ReleaseIdleRequests(melee,melee,"Get")));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ReleaseIdleRequests(
            game.GetType("Brix.Input.ContextualOrders.Formation"),
            game.GetType("Brix.Input.ContextualOrders.ContextualActionGroupData"),"GetFormationDestination")));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ResetRegistry(registry,registered)));
        // These private lists only hold returned WalkNodes and the last batch
        // of neighbor branches. Never mutate the nodes, paths or searches.
        il.InsertBefore(reset,il.Create(OpCodes.Call,ClearScratch(resolver,"LocationPool","MergePaths")));
        il.InsertBefore(reset,il.Create(OpCodes.Call,ClearScratch(
            game.GetType("Brix.Pathfinding.Test.TerrainPathNode"),"_branches","Init")));
    }

    // Keep private fields private. Emit one assembly-local helper per type.
    static MethodDefinition Helper(TypeDefinition type)
    {
        var m=new MethodDefinition("CspReleaseMap",MethodAttributes.Assembly |
            MethodAttributes.Static | MethodAttributes.HideBySig,type.Module.TypeSystem.Void);
        type.Methods.Add(m);
        return m;
    }

    static MethodDefinition ReleaseUnroll(TypeDefinition type,TypeDefinition owner)
    {
        var test=type.Fields.Single(f=>f.Name=="TestPathfinding" && f.IsStatic);
        var path=type.Fields.Single(f=>f.Name=="Pathfinding" && f.IsStatic);
        var component=owner.Fields.Single(f=>f.Name=="pathfinding" && f.IsPublic && !f.IsStatic);
        var m=Helper(type);
        m.Parameters.Add(new ParameterDefinition(owner));
        var il=m.Body.GetILProcessor();
        var next=il.Create(OpCodes.Ldsfld,path);
        var done=il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldsfld,test);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Bne_Un,next);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Stsfld,test);
        il.Append(next);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,component);
        il.Emit(OpCodes.Bne_Un,done);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Stsfld,path);
        il.Append(done);
        return m;
    }

    static MethodDefinition ReleaseIdleRequests(TypeDefinition type,TypeDefinition caller,string method)
    {
        // ResetObject keeps the search builders for reuse. In particular,
        // DestinationRepathSearch can retain its LOD until the next Init.
        // Only dequeue idle requests through the engine's lock. Never touch
        // an active search, another pool, or the requests' shared path nodes.
        var reserve=caller.Methods.Single(x=>x.Name==method).Body.Instructions
            .Where(i=>i.OpCode==OpCodes.Call).Select(i=>i.Operand).OfType<MethodReference>()
            .Single(r=>r.Name=="Reserve" && r.DeclaringType is GenericInstanceType &&
                ((GenericInstanceType)r.DeclaringType).GenericArguments.Single()==type);
        var pool=(GenericInstanceType)reserve.DeclaringType;
        if(pool.ElementType.FullName!="Brix.Utils.ObjectPool`1" || !pool.ElementType.Resolve().Methods.Any(x=>
               x.Name=="TryReserve" && x.IsPublic && x.IsStatic && x.Parameters.Count==1 &&
               x.Parameters[0].IsOut && x.Parameters[0].ParameterType.FullName=="T&" &&
               x.ReturnType.MetadataType==MetadataType.Boolean))
            throw new InvalidDataException("Path request pool version");
        var take=new MethodReference("TryReserve",type.Module.TypeSystem.Boolean,pool);
        take.Parameters.Add(new ParameterDefinition(new ByReferenceType(pool.ElementType.GenericParameters[0])));
        var m=Helper(type);
        var item=new VariableDefinition(type);
        var remaining=new VariableDefinition(type.Module.TypeSystem.Int32);
        m.Body.Variables.Add(item);
        m.Body.Variables.Add(remaining);
        m.Body.InitLocals=true;
        var il=m.Body.GetILProcessor();
        var loop=il.Create(OpCodes.Ldloca,item);
        var done=il.Create(OpCodes.Ret);
        // Bound teardown time even if a concurrent producer keeps returning work.
        il.Emit(OpCodes.Ldc_I4,4096);
        il.Emit(OpCodes.Stloc,remaining);
        il.Append(loop);
        il.Emit(OpCodes.Call,take);
        il.Emit(OpCodes.Brfalse,done);
        il.Emit(OpCodes.Ldloc,remaining);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc,remaining);
        il.Emit(OpCodes.Brtrue,loop);
        il.Append(done);
        return m;
    }

    static MethodDefinition ReleaseLocation(TypeDefinition type,FieldDefinition lod)
    {
        // Location.RandomAround and RandomAroundObjectWithPredicate reuse a
        // separate iterator even after the registry switched to another map.
        var cached=type.Fields.Single(f=>f.Name=="_branchIterator" && f.IsStatic && !f.IsInitOnly);
        var iterator=type.Module.GetType("Brix.Pathfinding.Test.TestTerrainLod/BranchIterator");
        var map=iterator.Fields.Single(f=>f.Name=="PathLod" && f.IsPublic && !f.IsStatic);
        if(cached.FieldType!=iterator || map.FieldType!=lod.FieldType)
            throw new InvalidDataException("Location terrain iterator version");
        var m=Helper(type);
        m.Parameters.Add(new ParameterDefinition(lod.FieldType));
        var il=m.Body.GetILProcessor();
        var done=il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldsfld,cached);
        il.Emit(OpCodes.Brfalse,done);
        il.Emit(OpCodes.Ldsfld,cached);
        il.Emit(OpCodes.Ldfld,map);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Bne_Un,done);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Stsfld,cached);
        il.Append(done);
        return m;
    }

    static MethodDefinition ResetRegistry(TypeDefinition type,FieldDefinition lod)
    {
        // Restore Start's valid empty state without subscribing to another signal.
        var start=type.Methods.Single(x=>x.Name=="Start").Body.Instructions;
        var empty=(FieldReference)start[0].Operand;
        var iterator=(MethodReference)start[3].Operand;
        if(empty.FullName!="Brix.Pathfinding.PathEmptyLod Brix.Pathfinding.PathLod::Empty" ||
           start[1].Operand!=lod || iterator.FullName!="Brix.Pathfinding.PathBranchIterator Brix.Pathfinding.PathLod::GetIterator()")
            throw new InvalidDataException("PathNodeRegistry startup version");
        var m=Helper(type);
        var il=m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld,empty);
        il.Emit(OpCodes.Stsfld,lod);
        foreach(var name in new[]{"Iterator","Iterator2"}){
            il.Emit(OpCodes.Ldsfld,lod);
            il.Emit(OpCodes.Callvirt,iterator);
            il.Emit(OpCodes.Stsfld,type.Fields.Single(f=>f.Name==name && f.IsStatic));
        }
        il.Emit(OpCodes.Ret);
        return m;
    }

    static MethodDefinition ClearScratch(TypeDefinition type,string name,string caller)
    {
        var field=type.Fields.Single(f=>f.Name==name && f.IsStatic && f.IsInitOnly);
        var clear=type.Methods.Where(x=>x.Name==caller).SelectMany(x=>x.Body.Instructions)
            .Select(i=>i.Operand).OfType<MethodReference>().First(r=>r.Name=="Clear" &&
                r.DeclaringType.FullName==field.FieldType.FullName && r.Parameters.Count==0);
        var m=Helper(type);
        var il=m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld,field);
        il.Emit(OpCodes.Callvirt,clear);
        il.Emit(OpCodes.Ret);
        return m;
    }
}
