using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Called by the manager only on a private working copy.
public static class CspPatch {
    public static void Build(string dir,string managed){
        using(var resolver=new DefaultAssemblyResolver()){
            resolver.AddSearchDirectory(managed);
            var opts=new ReaderParameters{AssemblyResolver=resolver};
            int? hitEvent=null;
            using(var src=ModuleDefinition.ReadModule(Path.Combine(dir,"CastleStoryPlus.dll"),opts))
            foreach(string name in new[]{"Assembly-CSharp-firstpass.dll","UnityEngine.Networking.dll"}){
                string file=Path.Combine(dir,name);
                using(var game=ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(file)),opts)){
                    Func<string,MethodReference> hook=key=>{
                        string[] parts=key.Split('.');
                        var type=src.GetType(parts.Length==1?"StoryProbe":parts[0]);
                        return game.ImportReference(type.Methods.Single(x=>x.Name==parts.Last()));
                    };
                    if(name=="Assembly-CSharp-firstpass.dll"){
                        hitEvent=ProjectileEvent(game);
                        QueuePressurePatch.ApplyGame(game,src);
                        MacePatch.Apply(game,src);
                        ImpactPatch.Apply(game,src);
                        Gameplay(game,hook);
                        CrewCounts(game,hook("CrewList"));
                        StoragePatch.Apply(game);
                        RtsControlsPatch.Apply(game,src);
                        RtsModePatch.Apply(game,src);
                        BuildClaimsPatch.Apply(game,src);
                        RtsLogisticsPatch.Apply(game,src);
                        EnemySearchPatch.Apply(game,src);
                        CongestionPatch.Apply(game);
                        FogPatch.Apply(game,src);
                        ObstaclePatch.Apply(game,src);
                        ForestOrderPatch.Apply(game,src);
                        ForestCutPatch.Apply(game,src);
                        ForestMenuPatch.Apply(game,src);
                        ForestGuardPatch.Apply(game,src);
                        ForestSavePatch.Apply(game,src);
                        ForestZonePatch.Apply(game,src);
                        MemoryPatch.Apply(game);
                        CompassCleanupPatch.Apply(game);
                        ImprintCleanupPatch.Apply(game,src);
                        AnimationMemoryPatch.Apply(game);
                        PathMemoryPatch.Apply(game);
                        PathCleanupPatch.Apply(game);
                        LocatorCleanupPatch.Apply(game);
                        SceneCleanupPatch.Apply(game);
                        VisionCleanupPatch.Apply(game);
                        RenderMemoryPatch.Apply(game,src);
                        HudPatch.Apply(game,src);
                    }
                    else {
                        Network(game,hook);
                        QueuePressurePatch.Apply(game,src);
                        ProjectileWarnings(game,hook,hitEvent.Value);
                        ObserversPatch.Apply(game);
                        LocatorCleanupPatch.ApplyNetworking(game);
                    }
                    FrameTimings(game,src);
                    game.Write(file);
                }
            }
        }
    }
    // Keep Project's predicates, selection and pooled list lifetimes intact.
    // Only the final conversion to a Lua value has a count-only alternative.
    static void CrewCounts(ModuleDefinition game,MethodReference encode){
        var type=game.GetType("Brix.Game.AI.Project");
        foreach(string name in new[]{"lua_GetIdlersInfo","lua_GetBuildersInfo"}){
            var method=type.Methods.Single(m=>m.Name==name);
            var il=method.Body.GetILProcessor();
            var calls=method.Body.Instructions.Where(i=>i.OpCode==OpCodes.Call &&
                ((MethodReference)i.Operand).Name=="FromObject").ToArray();
            if(calls.Length!=(name=="lua_GetIdlersInfo"?3:2) || method.Parameters.Count!=2 ||
               method.Parameters[1].ParameterType.FullName!=encode.Parameters[3].ParameterType.FullName)
                throw new InvalidDataException("Worker summary "+name);
            foreach(var call in calls){
                var original=(GenericInstanceMethod)call.Operand;
                if(original.DeclaringType.FullName!=encode.ReturnType.FullName ||
                   original.GenericArguments.Single().FullName!=encode.Parameters[1].ParameterType.FullName)
                    throw new InvalidDataException("Worker list "+name);
                il.InsertBefore(call,il.Create(OpCodes.Ldarg_1));
                call.Operand=encode;
            }
        }
    }

    // Omit both the calls and their references in ordinary releases.
    static void FrameTimings(ModuleDefinition target,ModuleDefinition runtime){
        var stats=runtime.GetType("PlusFrameTimings");
        if(stats==null)return;
        var start=target.ImportReference(stats.Methods.Single(m=>m.Name=="Start"));
        var stop=target.ImportReference(stats.Methods.Single(m=>m.Name=="Stop"));
        var clock=target.GetType("Brix.Game.GameClock");
        var owner=clock ?? target.GetType("UnityEngine.Networking.NetworkIdentity");
        foreach(string name in clock==null ? new[]{"UNetStaticUpdate"} : new[]{"Update","FixedUpdate","LateUpdate"}){
            var body=owner.Methods.Single(m=>m.Name==name).Body;
            var last=body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
            if(last!=body.Instructions.Last() || body.ExceptionHandlers.Count!=0 ||
               body.Instructions.Any(i=>i.Operand==last))throw new InvalidDataException("Profile section "+name);
            var stamp=new VariableDefinition(target.TypeSystem.Int64);
            body.Variables.Add(stamp);
            var il=body.GetILProcessor();
            var first=body.Instructions.First();
            il.InsertBefore(first,il.Create(OpCodes.Call,start));
            il.InsertBefore(first,il.Create(OpCodes.Stloc,stamp));
            il.InsertBefore(last,il.Create(OpCodes.Ldloc,stamp));
            il.InsertBefore(last,il.Create(clock==null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
            il.InsertBefore(last,il.Create(OpCodes.Call,stop));
        }
    }

    // Keep gameobjects.json on native component types. The factory has already
    // instantiated the weapon or station when the game populates its properties.
    static void SaveProperty(TypeDefinition owner, MethodReference attribute,
        MethodReference read, MethodReference write){
        const string key="CSP_Bolts";
        const MethodAttributes flags=MethodAttributes.Public|MethodAttributes.SpecialName|MethodAttributes.HideBySig;
        var getter=new MethodDefinition("get_"+key,flags,read.ReturnType);
        var setter=new MethodDefinition("set_"+key,flags,write.ReturnType);
        setter.Parameters.Add(new ParameterDefinition(read.ReturnType));
        owner.Methods.Add(getter);
        owner.Methods.Add(setter);
        foreach(var fn in new[]{getter,setter}){
            var body=fn.Body.GetILProcessor();
            body.Emit(OpCodes.Ldarg_0);
            if(fn==setter) body.Emit(OpCodes.Ldarg_1);
            body.Emit(OpCodes.Call,fn==getter ? read : write);
            body.Emit(OpCodes.Ret);
        }
        var prop=new PropertyDefinition(key,PropertyAttributes.None,read.ReturnType){GetMethod=getter,SetMethod=setter};
        prop.CustomAttributes.Add(new CustomAttribute(attribute));
        owner.Properties.Add(prop);
    }
    static void Icons(ModuleDefinition game,Func<string,MethodReference> hook){
        const string ns="Brix.UI.Icons.";
        var keys=game.GetType(ns+"IconKeys");
        var key=game.GetType(ns+"IconKey");
        var ctor=key.Methods.Single(m=>m.Name==".ctor" && m.Parameters.Count==2);
        var init=keys.Methods.Single(m=>m.Name==".cctor").Body;
        var end=init.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        var il=init.GetILProcessor();
        // Append after the game's last key to keep the original IDs unchanged.
        foreach(string name in new[]{"CSP_Ballista","CSP_WoodBolt","CSP_IronBolt","CSP_Auto","CSP_AnyBolt",
            "CSP_Mace","CSP_WarBelt","CSP_WarBoots","CSP_MaceKit","CSP_Maceman","CSP_MacemanSelected"}){
            var field=new FieldDefinition(name,FieldAttributes.Public|FieldAttributes.Static,key);
            keys.Fields.Add(field);
            il.InsertBefore(end,Instruction.Create(OpCodes.Ldstr,"CastleStoryPlus"));
            il.InsertBefore(end,Instruction.Create(OpCodes.Ldstr,name));
            il.InsertBefore(end,Instruction.Create(OpCodes.Newobj,ctor));
            il.InsertBefore(end,Instruction.Create(OpCodes.Stsfld,field));
        }
        var classes=game.GetType("Brix.Game.AI.Builder").Methods.Single(m=>m.Name==".cctor").Body;
        var assign=classes.Instructions.Single(i=>i.OpCode==OpCodes.Stsfld && ((FieldReference)i.Operand).Name=="classIcons");
        var add=classes.Instructions.Single(i=>i.OpCode==OpCodes.Ldsfld && ((FieldReference)i.Operand).Name=="_Knight").Next;
        int maceman=(int)game.GetType("Brix.Game.AI.Occupation/Job").Fields.Single(f=>f.Name=="Maceman").Constant;
        il=classes.GetILProcessor();
        il.InsertBefore(assign,Instruction.Create(OpCodes.Dup));
        il.InsertBefore(assign,Instruction.Create(OpCodes.Ldc_I4,maceman));
        il.InsertBefore(assign,Instruction.Create(OpCodes.Ldsfld,keys.Fields.Single(f=>f.Name=="CSP_Maceman")));
        il.InsertBefore(assign,Instruction.Create(OpCodes.Callvirt,(MethodReference)add.Operand));
        var get=game.GetType(ns+"IconDB").Methods.Single(m=>m.Name=="GetIcon" &&
            m.Parameters.Count==1 && m.Parameters[0].ParameterType.FullName==key.FullName);
        il=get.Body.GetILProcessor();
        var entry=get.Body.Instructions.First();
        var pop=Instruction.Create(OpCodes.Pop);
        il.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(entry,Instruction.Create(OpCodes.Call,hook("BallistaIcons.Lookup")));
        il.InsertBefore(entry,Instruction.Create(OpCodes.Dup));
        il.InsertBefore(entry,Instruction.Create(OpCodes.Brfalse,pop));
        il.InsertBefore(entry,Instruction.Create(OpCodes.Ret));
        il.InsertBefore(entry,pop);
    }
    static void BallistaInteractions(ModuleDefinition game,Func<string,MethodReference> hook){
        // UNetContextualCmd already checked ownership. Leave the package empty:
        // SendOrder(User) would immediately dismiss the newly hired operator.
        var actor=game.GetType("Brix.Input.ContextualOrders.ContextualActor");
        var click=game.GetType("Brix.Input.ContextualOrders.BuilderActor").Methods.Single(m=>m.Name=="ToCatapult");
        var il=click.Body.GetILProcessor();
        var first=click.Body.Instructions.First();
        il.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,Instruction.Create(OpCodes.Ldfld,actor.Fields.Single(f=>f.Name=="subject")));
        il.InsertBefore(first,Instruction.Create(OpCodes.Call,hook("BallistaCrew.Interact")));
        il.InsertBefore(first,Instruction.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,Instruction.Create(OpCodes.Ret));

        var station=click.DeclaringType.Methods.Single(m=>m.Name=="ToCraftingStation");
        var action=station.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="GetContextualAction");
        action.OpCode=OpCodes.Call;
        action.Operand=hook("BoltSupply.StationOrder");

        // Preserve the game's eligibility, faction and reachability checks. Rank
        // only candidates that already passed them, keeping distance as tie-breaker.
        var knowledge=game.GetType("Brix.Game.AI.KnowledgeSpace.KnowledgeUtility");
        foreach(bool pickup in new[]{true,false}){
            var distance=knowledge.Methods.Single(m=>m.Name==(pickup?"PickupDistance":"StorageDistance"));
            var bonus=distance.Body.Instructions.Single(i=>i.Operand is MethodReference &&
                ((MethodReference)i.Operand).Name==(pickup?"PickupDistanceBonus":"StoreDistanceBonusFor"));
            bonus.OpCode=OpCodes.Call;
            bonus.Operand=hook(pickup?"BoltSupply.PickupBonus":"BoltSupply.StorageBonus");
        }

        var transfer=game.GetType("Brix.Input.ContextualOrders.BuilderActor").Methods.Single(m=>m.Name=="ToTransferable");
        il=transfer.Body.GetILProcessor();
        foreach(var load in transfer.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldsfld &&
            ((FieldReference)i.Operand).Name.StartsWith("SmartTransfer")).ToArray()){
            var after=load.Next;
            il.InsertBefore(after,Instruction.Create(OpCodes.Ldarg_1));
            il.InsertBefore(after,Instruction.Create(OpCodes.Ldarg_0));
            il.InsertBefore(after,Instruction.Create(OpCodes.Ldfld,actor.Fields.Single(f=>f.Name=="subject")));
            il.InsertBefore(after,Instruction.Create(OpCodes.Call,hook("BoltSupply.TransferOrder")));
        }

        var cursor=game.GetType("Brix.Input.CursorController");
        var hand=cursor.Methods.Single(m=>m.Name=="HoveringTool_WithSelectedBricktron_WhoCanEquipTool");
        il=hand.Body.GetILProcessor();
        first=hand.Body.Instructions.First();
        foreach(var name in new[]{"get_GameObjectHovered","get_FirstSelectedCharacter"}){
            il.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first,Instruction.Create(OpCodes.Call,cursor.Methods.Single(m=>m.Name==name)));
        }
        il.InsertBefore(first,Instruction.Create(OpCodes.Call,hook("BallistaCrew.CanInteract")));
        il.InsertBefore(first,Instruction.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,Instruction.Create(OpCodes.Ldc_I4_1));
        il.InsertBefore(first,Instruction.Create(OpCodes.Ret));

        var update=game.GetType("Brix.Game.AI.Interaction").Methods.Single(m=>m.Name=="UpdateCarrying");
        il=update.Body.GetILProcessor();
        var next=update.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="CarryType").Next;
        il.InsertBefore(next,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(next,Instruction.Create(OpCodes.Call,hook("BoltSupply.CarryProp")));

        // ResetDescriptions rebuilds capacity AFTER calling DoExcludeAll.
        var regen=game.GetType("Brix.Game.Semantique.Recepteur").Methods.Single(m=>m.Name=="RegenerateDescriptionsWithExclusions");
        il=regen.Body.GetILProcessor();
        var end=regen.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        end.OpCode=OpCodes.Ldarg_0; // include direct branches to the return
        il.Emit(OpCodes.Call,hook("BoltSupply.ReserveCapacity"));
        il.Emit(OpCodes.Ret);
    }

    static void LabelUpdates(ModuleDefinition game,Func<string,MethodReference> hook){
        var type=game.GetType("Brix.NewUI.OverheadDisplay.OverheadDisplay");
        var close=type.Methods.Single(m=>m.Name=="CheckCloseEnough").Body;
        var update=type.Methods.Single(m=>m.Name=="BrixUpdate").Body;
        var pivot=type.Methods.Single(m=>m.Name=="get_pivot");
        var state=type.Fields.Single(f=>f.Name=="IsCloseEnough");
        // Keep the original transition check and ShowOrHide, as well as
        // BrixUpdate's base call and SortBasedOnCamera gate.
        var store=close.Instructions.Single(i=>i.OpCode==OpCodes.Stloc_0);
        var read=update.Instructions.Single(i=>i.Operand==pivot);
        var setter=update.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).FullName=="System.Void UnityEngine.Canvas::set_sortingOrder(System.Int32)");
        if(store.Offset!=0x3a || read.Offset!=0x18 || setter.Offset!=0x3d)
            throw new InvalidDataException("Overhead display version");
        var il=close.GetILProcessor();
        while(close.Instructions[0]!=store)il.Remove(close.Instructions[0]);
        il.InsertBefore(store,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(store,Instruction.Create(OpCodes.Call,pivot));
        il.InsertBefore(store,Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(store,Instruction.Create(OpCodes.Ldfld,state));
        il.InsertBefore(store,Instruction.Create(OpCodes.Call,hook("CloseEnough")));
        il=update.GetILProcessor();
        while(read.Next!=setter)il.Remove(read.Next);
        setter.OpCode=OpCodes.Call;
        setter.Operand=hook("SortLabel");
    }
    static void BridgeLifetime(MethodDefinition update,Func<string,MethodReference> hook){
        var type=update.DeclaringType;
        var collider=type.Fields.Single(f=>f.Name=="meshCollider" && f.FieldType.FullName=="UnityEngine.MeshCollider");
        var create=update.Body.Instructions.Single(i=>i.Offset==0x1bb);
        var parent=type.BaseType.Resolve().Methods.Single(m=>m.Name=="OnDestroy" && !m.HasParameters);
        if(create.OpCode!=OpCodes.Newobj || ((MethodReference)create.Operand).FullName!="System.Void UnityEngine.Mesh::.ctor()" ||
           !parent.IsVirtual || parent.IsFinal || !parent.IsFamily || type.Methods.Any(m=>m.Name=="OnDestroy"))
            throw new InvalidDataException("MagicBridge mesh lifetime");
        var acquire=hook("BridgeMesh");
        var mesh=new FieldDefinition("cspBridgeMesh",FieldAttributes.Private | FieldAttributes.NotSerialized,acquire.ReturnType);
        type.Fields.Add(mesh);
        // UpdateMesh fills the same buffers as before, then rebinds filter and collider.
        var il=update.Body.GetILProcessor();
        create.OpCode=OpCodes.Ldarg_0;
        create.Operand=null;
        var next=create.Next;
        il.InsertBefore(next,il.Create(OpCodes.Ldflda,mesh));
        il.InsertBefore(next,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(next,il.Create(OpCodes.Ldfld,collider));
        il.InsertBefore(next,il.Create(OpCodes.Call,acquire));

        var destroy=new MethodDefinition("OnDestroy",MethodAttributes.Family|MethodAttributes.Virtual|
            MethodAttributes.HideBySig,type.Module.TypeSystem.Void);
        type.Methods.Add(destroy);
        il=destroy.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda,mesh);
        il.Emit(OpCodes.Call,hook("ReleaseBridgeMesh"));
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,parent);
        il.Emit(OpCodes.Ret);
    }

    static void StationRemoval(Func<string,string,MethodDefinition> method,Func<string,MethodReference> hook){
        const string plans="Brix.Game.Network.UNetBlueprint";
        foreach(var name in new[]{"CmdDestroyBluePrint","_UnspawnBlueprint","CmdPlaceAnti"}){
            var fn=method(plans,name);
            var il=fn.Body.GetILProcessor();
            var first=fn.Body.Instructions.First();
            bool placing=name=="CmdPlaceAnti";
            foreach(int index in placing?new[]{1,2,4,5}:new[]{0})
                il.InsertBefore(first,il.Create(OpCodes.Ldarg,fn.Parameters[index]));
            il.InsertBefore(first,il.Create(OpCodes.Call,hook(placing?"BuildClaims.CanRemove":"BuildClaims.LivePlan")));
            il.InsertBefore(first,il.Create(OpCodes.Brtrue,first));
            il.InsertBefore(first,il.Create(OpCodes.Ret));
        }
        foreach(var fn in new[]{method("Brix.Game.Components.Blueprint","MorphToObject"),
                                 method("Brix.Game.Components.ValidatorComponent","UpdateBlueprintState")}){
            var release=fn.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call && i.Operand is MethodReference &&
                ((MethodReference)i.Operand).FullName=="System.Void Brix.Lifecycle.Pooling.ObjectPoolSingleton::Release(UnityEngine.GameObject)");
            release.Operand=hook("BuildClaims.ReleaseStation");
        }
    }

    static void Gameplay(ModuleDefinition game,Func<string,MethodReference> hook){
        LabelUpdates(game,hook);
        Icons(game,hook);
        BallistaInteractions(game,hook);
        Func<string,string,MethodDefinition> method=(t,n)=>game.GetType(t).Methods.Single(x=>x.Name==n);
        StationRemoval(method,hook);
        foreach(var cmd in new[]{"AddMoveToVolumeGoal:Move:2","AddMoveToGoal:MovePoint:4","AddCallToArmsGoal:Mobilize:1","AssignWorker:Assign:2","WorkOnCatapult:Assign:2"}){
            var parts=cmd.Split(':');
            var fn=method("Brix.Game.Network."+ (parts[1]=="Assign"?"UNetCatapult":"UNetProjectCmd"),"Cmd"+parts[0]);
            var at=fn.Body.Instructions.First(x=>x.Operand is MethodReference && ((MethodReference)x.Operand).Name=="IsOwnedBy").Next.Next;
            var prefixIL=fn.Body.GetILProcessor();
            for(int i=0;i<int.Parse(parts[2]);i++)prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ldarg,fn.Parameters[i]));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Call,hook("BallistaCrew."+parts[1])));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Brfalse,at));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ret));
        }
        var recall=method("UIGameObserver","lua_BackToWork");
        recall.Body.GetILProcessor().InsertBefore(recall.Body.Instructions.First(),Instruction.Create(OpCodes.Call,hook("BallistaCrew.Recall")));
        foreach(bool idle in new[]{true,false}){
            var fn=idle?method("IdleProject","PackageFor"):method("Brix.Game.AI.AutonomyStatus","GetIcon");
            var prefixIL=fn.Body.GetILProcessor();
            var at=fn.Body.Instructions.First();
            var pop=Instruction.Create(OpCodes.Pop);
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ldarg,fn.Parameters.Last()));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Call,hook(idle?"RtsMode.Errand":"BallistaCrew.WorkerIcon")));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Dup));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Brfalse,pop));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ret));
            prefixIL.InsertBefore(at,pop);
            if(idle){
                // IdleActions.None neither hires nor prepares a callback. Check
                // deliveries first, then avoid the unused captured worker state.
                var empty=fn.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldsfld &&
                    ((FieldReference)i.Operand).Name=="Empty");
                if(at.OpCode!=OpCodes.Newobj || !((MethodReference)at.Operand).DeclaringType.Name.StartsWith("<PackageFor>") ||
                   fn.Parameters[0].ParameterType.FullName!="IdleProject/IdleActions" ||
                   method("IdleProject","Hires").Body.CodeSize!=0x24)
                    throw new InvalidDataException("IdleProject.PackageFor version");
                prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ldarg_1));
                prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Brtrue,at));
                prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ldsfld,(FieldReference)empty.Operand));
                prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ret));
            }
        }
        {
            var fn=method("Brix.Game.Components.CraftingLabor","<ProcessQueue>m__3");
            var prefixIL=fn.Body.GetILProcessor();
            var at=fn.Body.Instructions.First();
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ldarg_0));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Call,hook("BoltSupply.Blocked")));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Brfalse,at));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ldc_I4_0));
            prefixIL.InsertBefore(at,Instruction.Create(OpCodes.Ret));
        }
        const string cat="Brix.Game.Components.CatapultSpace.Catapult";
        var damage=game.GetType("Brix.Game.AI.Damage.BricktronDamageReceiver");
        var ignored=Convert.ToInt32(game.GetType("Brix.Game.AI.Damage.DamageReaction").Fields.Single(f=>f.Name=="Ignored").Constant);
        foreach(var fn in damage.Methods.Where(m=>m.Name=="ReceiveAttack" || m.Name=="ApplyDamage")
            .Concat(new[]{method("Brix.Game.AI.Damage.DamageReceiver","get_IsInvincible"),
                method("Brix.Game.AI.Nodes.AttackInfo","IsEnemy")})){
            var shield=fn.Body.GetILProcessor();
            var firstCheck=fn.Body.Instructions.First();
            bool volume=fn.Name=="IsEnemy";
            shield.InsertBefore(firstCheck,Instruction.Create(volume?OpCodes.Ldarg_1:OpCodes.Ldarg_0));
            shield.InsertBefore(firstCheck,Instruction.Create(OpCodes.Call,hook(volume?"BallistaRack.ProtectedVolume":"BallistaRack.Shielded")));
            shield.InsertBefore(firstCheck,Instruction.Create(OpCodes.Brfalse,firstCheck));
            if(fn.Name=="ReceiveAttack")shield.InsertBefore(firstCheck,Instruction.Create(OpCodes.Ldc_I4,ignored));
            if(fn.Name=="get_IsInvincible")shield.InsertBefore(firstCheck,Instruction.Create(OpCodes.Ldc_I4_1));
            if(volume)shield.InsertBefore(firstCheck,Instruction.Create(OpCodes.Ldc_I4_0));
            shield.InsertBefore(firstCheck,Instruction.Create(OpCodes.Ret));
        }
        var radius=method("ObjectsHighlightDriver","CacheCirclesKeys");
        var radiusIL=radius.Body.GetILProcessor();
        var radiusEnd=radius.Body.Instructions.Last();
        radiusIL.InsertBefore(radiusEnd,Instruction.Create(OpCodes.Dup));
        radiusIL.InsertBefore(radiusEnd,Instruction.Create(OpCodes.Call,hook("BallistaUI.RegisterRadius")));
        var hire=method(cat+"Operations","Hire");
        var hireBody=hire.Body.GetILProcessor();
        var hireHead=hire.Body.Instructions.First();
        hireBody.InsertBefore(hireHead,Instruction.Create(OpCodes.Ldarg_0));
        hireBody.InsertBefore(hireHead,Instruction.Create(OpCodes.Ldarg_1));
        hireBody.InsertBefore(hireHead,Instruction.Create(OpCodes.Call,hook("BallistaCrew.LockOperator")));
        var hireEnd=hire.Body.Instructions.Last();
        hireBody.InsertBefore(hireEnd,Instruction.Create(OpCodes.Ldarg_0));
        hireBody.InsertBefore(hireEnd,Instruction.Create(OpCodes.Call,hook("BallistaCrew.EndHire")));
        foreach(var name in new[]{"OnHoverAny","OnLeaveAny"}){
            var hover=method("Brix.Input.CatapultTargetPicker",name);
            bool enter=name=="OnHoverAny";
            var change=hover.Body.Instructions.Single(i=>i.OpCode==OpCodes.Callvirt &&
                ((MethodReference)i.Operand).Name==(enter?"Viser":"ArreterDeViser"));
            change.OpCode=OpCodes.Call;
            if(enter){
                var preview=hover.Body.GetILProcessor();
                preview.InsertBefore(change,Instruction.Create(OpCodes.Ldarg_0));
                preview.InsertBefore(change,Instruction.Create(OpCodes.Ldfld,
                    game.GetType("Brix.Input.PickerComponent").Fields.Single(f=>f.Name=="_voxelRayHit")));
            }
            change.Operand=hook(enter?"BallistaFire.Preview":"BallistaFire.EndPreview");
        }
        const string pie="Brix.Legacy.PieContenu";
        var wheel=method(pie+"/Menu","Batir");
        var wheelEnd=wheel.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        var wheels=wheel.Body.GetILProcessor();
        wheels.InsertBefore(wheelEnd,Instruction.Create(OpCodes.Ldarg_0));
        foreach(var name in new[]{"boutons","boutonAbsent"})
            wheels.InsertBefore(wheelEnd,Instruction.Create(OpCodes.Ldsfld,game.GetType(pie).Fields.Single(f=>f.Name==name)));
        wheels.InsertBefore(wheelEnd,Instruction.Create(OpCodes.Call,hook("BallistaUI.Wheel")));
        var display=method("RecipeDisplay","ShowRecipe");
        var displayEnd=display.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        var di=display.Body.GetILProcessor();
        // A finished bolt occupies the output slot outside CraftingInventory.
        // Hide any queued recipe (including non-bolt recipes) until pickup.
        var show=display.Body.Instructions.First();
        di.InsertBefore(show,Instruction.Create(OpCodes.Ldarg_0));
        di.InsertBefore(show,Instruction.Create(OpCodes.Call,hook("BoltSupply.Blocked")));
        di.InsertBefore(show,Instruction.Create(OpCodes.Brfalse,show));
        di.InsertBefore(show,Instruction.Create(OpCodes.Ldnull));
        di.InsertBefore(show,Instruction.Create(OpCodes.Starg,display.Parameters[0]));
        di.InsertBefore(displayEnd,Instruction.Create(OpCodes.Ldarg_0));
        di.InsertBefore(displayEnd,Instruction.Create(OpCodes.Ldarg_1));
        foreach(var name in new[]{"Bow","Crossbow"}){
            di.InsertBefore(displayEnd,Instruction.Create(OpCodes.Ldarg_0));
            di.InsertBefore(displayEnd,Instruction.Create(OpCodes.Ldfld,display.DeclaringType.Fields.Single(f=>f.Name==name)));
        }
        di.InsertBefore(displayEnd,Instruction.Create(OpCodes.Call,hook("BallistaUI.Craft")));
        var disable=method("RecipeDisplay","DisableAll");
        var de=disable.Body.Instructions.First();
        disable.Body.GetILProcessor().InsertBefore(de,Instruction.Create(OpCodes.Ldarg_0));
        disable.Body.GetILProcessor().InsertBefore(de,Instruction.Create(OpCodes.Call,hook("BallistaUI.HideCraft")));
        foreach(var fn in new[]{method("CatapultOverheadDisplayDriver","NameTag"),method(cat+"Operations","get_Icon"),
            method(cat+"Body","AjusterRotationModele"),method(cat+"Body","AjusterGizmos")}) {
            var head=fn.Body.Instructions.First();
            var ui=fn.Body.GetILProcessor();
            ui.InsertBefore(head,Instruction.Create(OpCodes.Ldarg_0));
            if(fn.Name=="NameTag")
                ui.InsertBefore(head,Instruction.Create(OpCodes.Ldfld,fn.DeclaringType.Fields.Single(f=>f.Name=="operations")));
            ui.InsertBefore(head,Instruction.Create(OpCodes.Call,hook("BallistaRack.Present")));
            ui.InsertBefore(head,Instruction.Create(OpCodes.Brfalse,head));
            if(fn.Name=="NameTag"){
                ui.InsertBefore(head,Instruction.Create(OpCodes.Ldarg_0));
                ui.InsertBefore(head,Instruction.Create(OpCodes.Ldfld,fn.DeclaringType.Fields.Single(f=>f.Name=="operations")));
                ui.InsertBefore(head,Instruction.Create(OpCodes.Call,hook("BallistaUI.NameTag")));
            }
            if(fn.Name=="get_Icon")
                ui.InsertBefore(head,Instruction.Create(OpCodes.Ldsfld,game.GetType("Brix.UI.Icons.IconKeys").Fields.Single(f=>f.Name=="CSP_Ballista")));
            ui.InsertBefore(head,Instruction.Create(OpCodes.Ret));
        }
        var json=game.GetType(cat).Fields.Single(f=>f.Name=="control").CustomAttributes
            .Single(a=>a.AttributeType.FullName=="Newtonsoft.Json.JsonPropertyAttribute").Constructor;
        // The game saves Labor with its worker. No references to UI objects
        // or to session-specific UNet IDs belong in the map.
        var labor=game.GetType("Brix.Game.AI.Labor");
        // Unity must keep the original binary prefab layout. Only Json.NET
        // should see this field, via its explicit JsonProperty attribute.
        var membership=new FieldDefinition("CSP_Groups",FieldAttributes.Private,game.TypeSystem.String);
        membership.CustomAttributes.Add(new CustomAttribute(json));
        labor.Fields.Add(membership);
        var reset=method(labor.FullName,"ResetComponent").Body.GetILProcessor();
        var resetEntry=reset.Body.Instructions[0];
        reset.InsertBefore(resetEntry,Instruction.Create(OpCodes.Ldarg_0));
        reset.InsertBefore(resetEntry,Instruction.Create(OpCodes.Ldnull));
        reset.InsertBefore(resetEntry,Instruction.Create(OpCodes.Stfld,membership));
        var ready=method("Brix.Game.User","CmdSetLevelReady").Body.GetILProcessor();
        var readyEntry=ready.Body.Instructions[0];
        ready.InsertBefore(readyEntry,Instruction.Create(OpCodes.Ldarg_0));
        ready.InsertBefore(readyEntry,Instruction.Create(OpCodes.Call,hook("GroupSave.Ready")));
        ready.InsertBefore(readyEntry,Instruction.Create(OpCodes.Ldarg_0));
        ready.InsertBefore(readyEntry,Instruction.Create(OpCodes.Call,hook("ForestNetwork.Ready")));
        SaveProperty(game.GetType("Brix.Game.Semantique.Recepteur"),json,hook("BoltSupply.SaveDepot"),hook("BoltSupply.RestoreDepot"));
        SaveProperty(game.GetType(cat),json,hook("BallistaRack.Save"),hook("BallistaRack.Restore"));
        foreach(var name in new[]{"Workbench","MachineShop"})
            SaveProperty(game.GetType("Brix.Game.Components."+name),json,hook("BoltSupply.Save"),hook("BoltSupply.Restore"));
        var recipes=game.GetType("Brix.Lua.LuaCrafting/LuaRecipe");
        int next=PlusRecipes.WoodBolts;
        foreach(var key in new[]{"WoodBolts","IronBolts"}){
            if(recipes.Fields.Any(f=>f.HasConstant && (int)f.Constant==next))
                throw new InvalidDataException("LuaRecipe id collision");
            recipes.Fields.Add(new FieldDefinition(key,recipes.Fields.Single(f=>f.Name=="Bow").Attributes,recipes){Constant=next++});
        }
        var map=method("Brix.Lua.LuaCrafting","MapRecipes");
        var end=map.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        var recipeIL=map.Body.GetILProcessor();
        recipeIL.InsertBefore(end,Instruction.Create(OpCodes.Ldarg_0));
        recipeIL.InsertBefore(end,Instruction.Create(OpCodes.Ldarg_1));
        recipeIL.InsertBefore(end,Instruction.Create(OpCodes.Call,hook("BoltSupply.Register")));
        var produce=method("Brix.Game.Components.Recipe","ProduceInto");
        recipeIL=produce.Body.GetILProcessor();
        var produceEntry=produce.Body.Instructions.First();
        recipeIL.InsertBefore(produceEntry,Instruction.Create(OpCodes.Ldarg_0));
        recipeIL.InsertBefore(produceEntry,Instruction.Create(OpCodes.Ldarg_1));
        recipeIL.InsertBefore(produceEntry,Instruction.Create(OpCodes.Call,hook("BoltSupply.Produce")));
        recipeIL.InsertBefore(produceEntry,Instruction.Create(OpCodes.Brfalse,produceEntry));
        recipeIL.InsertBefore(produceEntry,Instruction.Create(OpCodes.Ret));
        // The native picker sends just a world position. Keep the actual clicked collider too.
        var targetPicker=method("Brix.Input.CatapultTargetPicker","OnFirstActionAny");
        var send=targetPicker.Body.Instructions.Single(i=>i.OpCode==OpCodes.Callvirt &&
            ((MethodReference)i.Operand).Name=="CallCmdSetTarget");
        var click=targetPicker.Body.GetILProcessor();
        click.InsertBefore(send,Instruction.Create(OpCodes.Ldarg_0));
        click.InsertBefore(send,Instruction.Create(OpCodes.Ldfld,
            game.GetType("Brix.Input.PickerComponent").Fields.Single(f=>f.Name=="_voxelRayHit")));
        send.OpCode=OpCodes.Call;
        send.Operand=hook("BallistaAim.Confirm");
        // Replace the command dispatch only after the game's ownership check.
        foreach (var command in new[]{"RequestFireAtWill","ClearTarget","RequestHoldFire"}) {
            var handler=method("Brix.Game.Network.UNetCatapult","Cmd"+command);
            var dispatch=handler.Body.Instructions.Single(i=>i.OpCode==OpCodes.Callvirt &&
                ((MethodReference)i.Operand).Name==command);
            dispatch.OpCode=OpCodes.Call;
            dispatch.Operand=hook("BallistaAim."+command);
        }
        // Keep the stock reachability and crew checks before choosing the loading job.
        var decide=method(cat+"Operations","DecideWhatToDo");
        var ammo=decide.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call &&
            ((MethodReference)i.Operand).Name=="CatapultHasAmmo");
        var job=decide.Body.GetILProcessor();
        job.InsertBefore(ammo,Instruction.Create(OpCodes.Dup));
        job.InsertBefore(ammo,Instruction.Create(OpCodes.Call,hook("BallistaRack.Present")));
        job.InsertBefore(ammo,Instruction.Create(OpCodes.Brfalse,ammo));
        job.InsertBefore(ammo,Instruction.Create(OpCodes.Ldarg_1));
        job.InsertBefore(ammo,Instruction.Create(OpCodes.Call,hook("BallistaRack.DirectJob")));
        job.InsertBefore(ammo,Instruction.Create(OpCodes.Ret));
        // Only autonomous job discovery requires a prior assignment. VerifyWorkFor
        // also runs before the hire step, so keep its eligibility check independent.
        var discover=method(cat+"Operations","_GetInstruction");
        var choose=discover.Body.Instructions.Single(i=>i.Operand==decide);
        var discovery=discover.Body.GetILProcessor();
        var begin=discover.Body.Instructions.First();
        var store=choose.Next;
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Ldarg_0));
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Call,hook("BallistaRack.Present")));
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Brfalse,begin));
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Ldarg_0));
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Ldarg_1));
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Call,hook("BallistaRack.Job")));
        discovery.InsertBefore(begin,Instruction.Create(OpCodes.Br,store));
        var context=method(cat+"Operations","ContextualActionFor");
        var orders=context.Body.GetILProcessor();
        var original=context.Body.Instructions.First();
        orders.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_0));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Call,hook("BallistaRack.Present")));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Brfalse,original));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_0));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_0));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Ldarg_1));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Call,hook("BallistaRack.DirectJob")));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Call,method(cat+"Operations","PackageInstruction")));
        orders.InsertBefore(original,Instruction.Create(OpCodes.Ret));
        foreach(var fn in new[]{method(cat+"Control","Piloter"),method(cat+"Control","Declancher"),
            method(cat+"Operations","CrankAndAimAutonomously"),method(cat+"Operations","<CrankAndAim>m__7"),
            method(cat+"Operations","HasWorkFor"),method(cat+"Operations","CatapultNeedsWork"),method(cat+"Operations","FetchAndLoadAmmo"),method(cat+"Operations","CanBeLoadedBy"),method(cat+"Operations","<CrankAndAim>m__9")}) {
            var bodyIL=fn.Body.GetILProcessor();
            var entry=fn.Body.Instructions.First();
            bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
            bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,hook("BallistaRack.Present")));
            bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Brfalse,entry));
            if(fn.Name=="Piloter"){
                bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
                bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_1));
                bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Callvirt,method(cat+"Control","set_Networkouvrier")));
                bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Br,entry));
            } else {
                // The stock instruction points at an empty autonomous wrapper.
                // Run the real walk, hire, work and wait sequence only for ballistas.
                if(fn.Name=="CrankAndAimAutonomously"){
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_1));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,method(cat+"Operations","CrankAndAim")));
                }
                if(fn.Name=="<CrankAndAim>m__7"){
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_1));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,hook("BallistaCrew.Arrive")));
                }
                if(fn.Name=="FetchAndLoadAmmo"){
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_1));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,hook("BoltSupply.Fetch")));
                }
                if(fn.Name=="CatapultNeedsWork")bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldc_I4_1));
                if(fn.Name=="HasWorkFor"){
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_1));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,hook("BallistaRack.Assigned")));
                }
                if(fn.Name=="CanBeLoadedBy") bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldc_I4_0));
                if(fn.Name=="<CrankAndAim>m__9"){
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ldarg_0));
                    bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Call,hook("BallistaRack.Done")));
                }
                bodyIL.InsertBefore(entry,Instruction.Create(OpCodes.Ret));
            }
        }
        var factories=method("Brix.Utils.Factories.FactoryLoader/<WaitForFactoriesLoaded>c__Iterator2","MoveNext");
        var processors=factories.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call &&
            ((MethodReference)i.Operand).FullName.EndsWith(" UnityEngine.Component::GetComponents<Brix.External.Factories.IFactoryPostProcessor>()"));
        factories.Body.GetILProcessor().InsertBefore(processors,Instruction.Create(OpCodes.Call,hook("Ballista.Register")));
        var loader=method("Brix.Lua.BrixScriptLoader","MoonSharp.Interpreter.Loaders.IScriptLoader.LoadFile");
        var ret=loader.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        if(ret.Previous.OpCode!=OpCodes.Ldfld || ((FieldReference)ret.Previous.Operand).Name!="code")
            throw new InvalidDataException("Lua loader");
        loader.Body.GetILProcessor().InsertBefore(ret,Instruction.Create(OpCodes.Ldarg_1));
        loader.Body.GetILProcessor().InsertBefore(ret,Instruction.Create(OpCodes.Call,hook("Ballista.Menu")));
        int replaced=0;
        foreach(var fn in new[]{method("Brix.Legacy.LookAt","Refresh"),method("Brix.Legacy.Facing","Face"),method("Brix.Legacy.Vidangeur","FixedUpdate")}) {
            foreach(var i in fn.Body.Instructions) {
                if(i.OpCode==OpCodes.Call && ((MethodReference)i.Operand).FullName=="UnityEngine.Camera UnityEngine.Camera::get_main()") {
                    i.Operand=hook("MainCamera"); replaced++;
                }
            }
        }
        if(replaced!=11) throw new InvalidDataException("Camera");
        Action<MethodDefinition,string> prefix=(fn,name)=>fn.Body.GetILProcessor().InsertBefore(fn.Body.Instructions[0],Instruction.Create(OpCodes.Call,hook(name)));
        prefix(method("Brix.Input.CameraScript","Update"),"UnitBars.Tick");
        prefix(method("Brix.Input.InputModeController","Update"),"BricktronGroups.Tick");
        prefix(method("Brix.Input.InputModeController","Update"),"MapPings.Tick");
        prefix(method("Brix.Game.User","CallCmdSetLevelReady"),"PingNetwork.Listen");
        prefix(method("Brix.Game.User","CmdSetLevelReady"),"PingNetwork.Listen");
        prefix(method("Brix.Game.User","CallCmdSetLevelReady"),"GroupSave.Listen");
        prefix(method("Brix.Game.User","CallCmdSetLevelReady"),"ForestNetwork.Listen");
        prefix(method("Brix.Game.User","CallCmdSetLevelReady"),"RtsNetwork.Listen");
        prefix(method("Brix.Game.User","CmdSetLevelReady"),"RtsNetwork.PeerReady");
        prefix(method("Brix.Legacy.Vidangeur","Update"),"UnitBars.Tick");
        prefix(method("GA_Queue","SubmitError"),"Failed");
        var loop=method("GA_Queue/<SubmitQueue>c__Iterator0","MoveNext");
        var pause=loop.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld && ((FieldReference)i.Operand).Name=="SubmitInterval");
        loop.Body.GetILProcessor().InsertAfter(pause,Instruction.Create(OpCodes.Call,hook("Interval")));
        Action<MethodDefinition,int,string,string> buffer=(fn,offset,kind,name)=>{
            var i=fn.Body.Instructions.Single(ins=>ins.Offset==offset);
            if(i.OpCode!=OpCodes.Newarr || ((TypeReference)i.Operand).FullName!=kind)
                throw new InvalidDataException(fn.Name);
            i.OpCode=OpCodes.Call;
            i.Operand=hook(name);
        };
        buffer(method("BlurEffect","DownSample4x"),15,"UnityEngine.Vector2","Taps");
        buffer(method("BlurEffect","FourTapCone"),25,"UnityEngine.Vector2","Taps");
        buffer(method("GlowEffect","FourTapCone"),25,"UnityEngine.Vector2","Taps");
        var bridge=method("Brix.Game.Components.MagicBridge","UpdateMesh");
        buffer(bridge,0x5f,"UnityEngine.Vector3","Vertices");
        buffer(bridge,0x68,"System.Int32","Indices");
        buffer(bridge,0x1d7,"UnityEngine.Vector3","Normals");
        BridgeLifetime(bridge,hook);
        var ray=method("Brix.NewUI.Tooltips.TooltipPositioner","RayCastPoint");
        if(ray.IsStatic || ray.Parameters.Count!=3 || ray.Body.ExceptionHandlers.Count!=0)
            throw new InvalidDataException("Ray");
        ray.Body=new MethodBody(ray);
        var il=ray.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call,hook("Ray"));
        il.Emit(OpCodes.Ret);
        var anim=method("Brix.Game.Components.AnimatedProgression","Update");
        foreach(var i in anim.Body.Instructions.Where(ins=>ins.Offset>=0x9c && ins.Offset<0xcb)) {
            if(i.Offset==0x9c) {
                i.OpCode=OpCodes.Call;
                i.Operand=hook("PlayEffects");
            } else { i.OpCode=OpCodes.Nop; i.Operand=null; }
        }

        CacheOffsets(method("Brix.Game.AI.FloorPicker","GetNearestFreePosition"));
        var start=method("Brix.Game.AI.Damage.BricktronDamageReceiver","Start");
        var first=start.Body.Instructions[0];
        var reg=start.Body.GetILProcessor();
        reg.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_0));
        reg.InsertBefore(first,Instruction.Create(OpCodes.Call,hook("UnitBars.Register")));
        const string menu="Brix.UI.Builder.Menu.LegacyGeneralOptionsMenu";
        prefix(method(menu,"OnEnable"),"PlusSettings.Enter");
        prefix(method(menu,"OnDisable"),"PlusSettings.Leave");
        foreach(string t in new[]{"Brix.UI.MainMenu.MainMenuMusic","Brix.Game.GameClock","Brix.Legacy.Vidangeur"})
            prefix(method(t,"Update"),"PlusSettings.Hotkey");

        var box=method("Brix.Input.BoxDragPicker","TryHoverEndBoxDrag");
        var picker=box.Body.GetILProcessor();
        first=box.Body.Instructions[0];
        picker.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_1));
        picker.InsertBefore(first,Instruction.Create(OpCodes.Call,(MethodReference)box.Body.Instructions.Single(i=>i.Offset==8).Operand));
        picker.InsertBefore(first,Instruction.Create(OpCodes.Brtrue,first));
        picker.InsertBefore(first,Instruction.Create(OpCodes.Ret));
        var icon=method("Brix.Game.AI.Labor","GetAssignationIcon");
        var icons=icon.Body.GetILProcessor();
        foreach(var call in icon.Body.Instructions.Where(i=>i.OpCode==OpCodes.Callvirt).ToArray()){
            icons.InsertBefore(call,Instruction.Create(OpCodes.Dup));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Brtrue,call));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Pop));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Ldnull));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Ret));
        }
    }
    // The game's UNet weaver assigns this ID. Read the actual constant and
    // verify that the projectile sender writes that same field to the wire.
    static int ProjectileEvent(ModuleDefinition game){
        var type=game.GetType("Brix.Game.AI.KinematicProjectile");
        var field=type.Fields.Single(f=>f.Name=="kEventEventHitTarget" && f.IsStatic);
        var store=type.Methods.Single(m=>m.Name==".cctor").Body.Instructions
            .Single(i=>i.OpCode==OpCodes.Stsfld && i.Operand==field);
        var read=type.Methods.Single(m=>m.Name=="CallEventHitTarget").Body.Instructions
            .Single(i=>i.OpCode==OpCodes.Ldsfld && i.Operand==field);
        if(store.Previous.OpCode!=OpCodes.Ldc_I4 || read.Next.OpCode!=OpCodes.Callvirt ||
           ((MethodReference)read.Next.Operand).Name!="WritePackedUInt32")
            throw new InvalidDataException("KinematicProjectile.EventHitTarget");
        return (int)store.Previous.Operand;
    }

    static void ProjectileWarnings(ModuleDefinition net,Func<string,MethodReference> hook,int hitEvent){
        const string ns="UnityEngine.Networking.";
        var body=net.GetType(ns+"ClientScene").Methods.Single(m=>m.Name=="OnSyncEventMessage").Body;
        var warning=body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr &&
            (string)i.Operand=="Did not find target for SyncEvent message for ");
        var end=body.Instructions.Last();
        if(end.OpCode!=OpCodes.Ret || warning.Previous.OpCode!=OpCodes.Brfalse_S ||
           warning.Previous.Operand!=end || warning.Previous.Previous.OpCode!=OpCodes.Call ||
           ((MethodReference)warning.Previous.Previous.Operand).Name!="get_logWarn" ||
           body.Variables[0].VariableType.MetadataType!=MetadataType.Int32 ||
           body.Variables[1].VariableType.FullName!=ns+"NetworkInstanceId" ||
           warning.Next.OpCode!=OpCodes.Ldloc_1)
            throw new InvalidDataException("ClientScene.OnSyncEventMessage warning");
        var il=body.GetILProcessor();
        var conn=net.GetType(ns+"NetworkMessage").Fields.Single(f=>f.Name=="conn");
        var value=net.GetType(ns+"NetworkInstanceId").Methods.Single(m=>m.Name=="get_Value");
        // Only the missing-object warning reaches this point, after logWarn.
        // The loopback connection type is internal to the networking assembly.
        il.InsertBefore(warning,il.Create(OpCodes.Ldloc_0));
        il.InsertBefore(warning,il.Create(OpCodes.Ldc_I4,hitEvent));
        il.InsertBefore(warning,il.Create(OpCodes.Bne_Un_S,warning));
        il.InsertBefore(warning,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(warning,il.Create(OpCodes.Ldfld,conn));
        il.InsertBefore(warning,il.Create(OpCodes.Isinst,net.GetType(ns+"ULocalConnectionToServer")));
        il.InsertBefore(warning,il.Create(OpCodes.Ldloca_S,body.Variables[1]));
        il.InsertBefore(warning,il.Create(OpCodes.Call,value));
        il.InsertBefore(warning,il.Create(OpCodes.Call,hook("HostProjectileLog.Allow")));
        il.InsertBefore(warning,il.Create(OpCodes.Brfalse_S,end));
    }

    static void Network(ModuleDefinition game,Func<string,MethodReference> hook){
        int total=0;
        foreach(string side in new[]{"NetworkClient","NetworkServerSimple"}) {
            var type=game.GetType("UnityEngine.Networking."+side);
            foreach(var fn in type.Methods.Where(m=>m.HasBody && (m.Name=="Configure" || m.Name==(side=="NetworkClient"?"PrepareForConnect":"Initialize")))) {
                var il=fn.Body.GetILProcessor();
                foreach(var call in fn.Body.Instructions.Where(i=>i.OpCode==OpCodes.Newobj &&
                    ((MethodReference)i.Operand).DeclaringType.FullName=="UnityEngine.Networking.HostTopology").ToArray()) {
                    var limit=call.Previous;
                    if(limit.OpCode!=OpCodes.Ldarg_2 && limit.OpCode!=OpCodes.Ldc_I4_8) throw new InvalidDataException();
                    // Leave the original configuration on the stack for HostTopology.
                    il.InsertBefore(limit,Instruction.Create(OpCodes.Dup));
                    il.InsertBefore(limit,Instruction.Create(OpCodes.Call,hook("PlusSettings.Network")));
                    total++;
                }
            }
        }
        if(total!=4) throw new InvalidDataException("Состав сетевой библиотеки отличается.");
    }
    static void CacheOffsets(MethodDefinition fn) {
        var type=fn.DeclaringType;
        var list=fn.Body.Instructions;
        var init=list.TakeWhile(i=>i.Offset<0xdc).ToArray();
        if(init[1].OpCode!=OpCodes.Newarr || init.Count(i=>i.OpCode==OpCodes.Stobj)!=9 ||
           list[init.Length].OpCode!=OpCodes.Stloc_0 || type.Methods.Any(m=>m.Name==".cctor"))
            throw new InvalidOperationException("FloorPicker");
        var data=new FieldDefinition("StoryFixOffsets",FieldAttributes.Private | FieldAttributes.Static |
            FieldAttributes.InitOnly,fn.Body.Variables[0].VariableType);
        type.Fields.Add(data);
        var ctor=new MethodDefinition(".cctor",MethodAttributes.Private | MethodAttributes.Static |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,fn.Module.TypeSystem.Void);
        type.Methods.Add(ctor);
        var il=ctor.Body.GetILProcessor();
        foreach(var i in init) { list.RemoveAt(0);il.Append(i); }
        il.Emit(OpCodes.Stsfld,data);il.Emit(OpCodes.Ret);
        list.Insert(0,Instruction.Create(OpCodes.Ldsfld,data));
    }
}
