using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class RtsModePatch {
    // The runtime builds against the stock game, before our private save fields
    // exist. Emit static, strongly typed accessors on the owner alongside them.
    static void Accessors(FieldDefinition field) {
        var owner=field.DeclaringType;
        const MethodAttributes flags=MethodAttributes.Static|MethodAttributes.Public|MethodAttributes.HideBySig;
        var read=new MethodDefinition("Read_"+field.Name,flags,field.FieldType);
        var write=new MethodDefinition("Write_"+field.Name,flags,owner.Module.TypeSystem.Void);
        read.Parameters.Add(new ParameterDefinition(owner));
        write.Parameters.Add(new ParameterDefinition(owner));
        write.Parameters.Add(new ParameterDefinition(field.FieldType));
        owner.Methods.Add(read);
        owner.Methods.Add(write);
        var il=read.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,field);
        il.Emit(OpCodes.Ret);
        il=write.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld,field);
        il.Emit(OpCodes.Ret);
    }

    public static void Apply(ModuleDefinition game,ModuleDefinition src) {
        Func<string,TypeDefinition> type=name=>game.Types.Single(t=>t.Name==name);
        Func<string,string,MethodDefinition> method=(t,n)=>type(t).Methods.Single(m=>m.Name==n);
        Func<string,MethodReference> hook=name=>game.ImportReference(src.GetType("RtsMode").Methods.Single(m=>m.Name==name));
        var term=Call(method("LuaMenuUtility","<lua_loc>m__0").Body.GetILProcessor(),"TryGet");
        term.Operand=game.ImportReference(src.GetType("PlusSettings").Methods.Single(m=>m.Name=="CrewTerm"));
        var labor=type("Labor");
        var save=labor.Fields.Single(f=>f.Name=="CSP_Groups").CustomAttributes.Single().Constructor;
        Action<TypeDefinition,string,TypeReference,bool> field=(t,n,kind,persist)=>{
            var f=new FieldDefinition(n,FieldAttributes.Private,kind);
            if(persist)f.CustomAttributes.Add(new CustomAttribute(save));
            t.Fields.Add(f);
            Accessors(f);
        };
        field(type("Faction"),"CSP_Rules",game.TypeSystem.Int32,true);
        field(labor,"CSP_Duty",game.TypeSystem.Int32,true);
        field(labor,"CSP_Post",type("CharacterState").Fields.Single(f=>f.Name=="operable").FieldType,true);
        field(labor,"CSP_EmptySince",game.TypeSystem.Single,false);
        field(labor,"CSP_Reason",game.TypeSystem.Int32,false);
        var proc=method("Labor","ResetComponent").Body.GetILProcessor();
        var start=proc.Body.Instructions[0];
        foreach(var f in labor.Fields.Where(x=>new[]{"CSP_Duty","CSP_Post","CSP_EmptySince","CSP_Reason"}.Contains(x.Name))){
            proc.InsertBefore(start,Instruction.Create(OpCodes.Ldarg_0));
            proc.InsertBefore(start,f.Name=="CSP_Post" ? Instruction.Create(OpCodes.Ldnull) :
               f.Name=="CSP_EmptySince" ? Instruction.Create(OpCodes.Ldc_R4,0f) : Instruction.Create(OpCodes.Ldc_I4_0));
            proc.InsertBefore(start,Instruction.Create(OpCodes.Stfld,f));
        }
        // Every native path, including a branch to ret, must see the filter.
        var body=method("Labor","RefreshAvailableProjects").Body;
        var end=body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        end.OpCode=OpCodes.Ldarg_0;
        proc=body.GetILProcessor();
        proc.Emit(OpCodes.Ldarg_1);
        proc.Emit(OpCodes.Call,hook("Filter"));
        proc.Emit(OpCodes.Ret);
        // Only the autonomous scan reaches this callback. The candidate has
        // passed VerifyWorkFor, but GetInstruction has not hired the worker yet.
        proc=method("Labor","<SendProjectInstruction>m__18").Body.GetILProcessor();
        var nextJob=Call(proc,"GetInstruction");
        nextJob.OpCode=OpCodes.Call;
        nextJob.Operand=hook("NextInstruction");
        proc=method("Labor","SendOrder").Body.GetILProcessor();
        var before=Call(proc,"get_OnPlayerOrder");
        proc.InsertBefore(before,Instruction.Create(OpCodes.Ldarg_0));
        proc.InsertBefore(before,Instruction.Create(OpCodes.Call,hook("Direct")));
        proc=method("Labor","OnOccupationChange").Body.GetILProcessor();
        end=proc.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        end.OpCode=OpCodes.Ldarg_0;
        proc.Emit(OpCodes.Call,hook("ProfessionChanged"));
        proc.Emit(OpCodes.Ret);
        foreach(string name in new[]{"CmdChangeProject","CmdCraftingAssignWorker"}){
            var cmd=method("UNetProjectCmd",name);
            if(name=="CmdCraftingAssignWorker"){
                var il=cmd.Body.GetILProcessor();
                var hire=Call(il,"Hire");
                if(hire.Next.OpCode!=OpCodes.Pop || il.Body.Instructions.Last().OpCode!=OpCodes.Ret)
                    throw new InvalidOperationException("Unexpected station assignment");
                hire.OpCode=OpCodes.Call;hire.Operand=hook("AssignStation");
                hire.Next.OpCode=OpCodes.Brfalse;hire.Next.Operand=il.Body.Instructions.Last();
                var entry=il.Body.Instructions[0];
                foreach(var op in new[]{OpCodes.Ldarg_1,OpCodes.Ldarg_2}){
                    il.InsertBefore(entry,Instruction.Create(op));
                    il.InsertBefore(entry,Instruction.Create(OpCodes.Brfalse,il.Body.Instructions.Last()));
                }
            }else{
                var il=cmd.Body.GetILProcessor();
                var full=Call(il,"IsFull");
                if(cmd.Body.Variables[0].VariableType!=labor)throw new InvalidOperationException("Project worker");
                var accepted=il.Body.Instructions.Single(i=>i.OpCode==OpCodes.Stloc_1).Next;
                il.InsertBefore(accepted,Instruction.Create(OpCodes.Ldloc_0));
                il.InsertBefore(accepted,Instruction.Create(OpCodes.Ldloc_1));
                il.InsertBefore(accepted,Instruction.Create(OpCodes.Call,hook("MissingProject")));
                il.InsertBefore(accepted,Instruction.Create(OpCodes.Brtrue,il.Body.Instructions.Last()));
                full.OpCode=OpCodes.Ldloc_0;
                full.Operand=null;
                il.InsertAfter(full,Instruction.Create(OpCodes.Call,hook("NeedsSlot")));
            }
            foreach(var i in cmd.Body.Instructions.Where(i=>IsCall(i,"set_Autonomy"))){
                i.OpCode=OpCodes.Call;i.Operand=hook("Ordered");
            }
        }
        proc=method("UIGameActor","MakeSelectionFreeAgents").Body.GetILProcessor();
        start=proc.Body.Instructions[0];
        proc.InsertBefore(start,Instruction.Create(OpCodes.Call,hook("ReturnCrew")));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Brfalse,start));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Ret));
        proc=method("UIGameActor","AssignCharacterToProject").Body.GetILProcessor();
        before=Call(proc,"Contains").Next;
        proc.InsertBefore(before,Instruction.Create(OpCodes.Ldarg_1));
        proc.InsertBefore(before,Instruction.Create(OpCodes.Call,hook("AlreadyIn")));

        proc=method("IdleProject","_GetInstruction").Body.GetILProcessor();
        before=Call(proc,"DecideWhatToDo").Next;
        proc.InsertBefore(before,Instruction.Create(OpCodes.Ldarg_1));
        proc.InsertBefore(before,Instruction.Create(OpCodes.Call,hook("Idle")));
        proc=method("Project","GoalNeedsEvaluation").Body.GetILProcessor();
        start=proc.Body.Instructions[0];
        foreach(var op in new[]{OpCodes.Ldarg_0,OpCodes.Ldarg_1,OpCodes.Ldarg_2})proc.InsertBefore(start,Instruction.Create(op));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Call,hook("Evaluate")));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Brtrue,start));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Ldc_I4_0));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Ret));

        // Project deletion, reducing crew size, and dismissing the whole crew
        // are deliberate releases. Temporary idle transfers still rebind.
        foreach(var dismiss in new[]{method("WorkForceProvider","<ResetComponent>m__1"),
            method("WorkForceProvider","FireSomeone"),method("UNetProjectCmd","CmdRemoveAllLabor")}){
            var il=dismiss.Body.GetILProcessor();
            var idle=Call(il,"AssignToIdle");
            if(((MethodReference)idle.Operand).DeclaringType!=labor ||
                ((MethodReference)idle.Operand).Parameters.Count!=0)
                throw new InvalidOperationException("Unexpected crew dismissal");
            il.InsertBefore(idle,Instruction.Create(OpCodes.Dup));
            il.InsertBefore(idle,Instruction.Create(OpCodes.Call,hook("DismissHarvest")));
        }

        proc=method("ConflictResolver","HasValidTransfer").Body.GetILProcessor();
        end=proc.Body.Instructions.Last();
        if(end.Previous.OpCode!=OpCodes.Ldc_I4_1)throw new InvalidOperationException("Transfer result changed");
        end.Previous.OpCode=OpCodes.Ldarg_1;
        proc.InsertBefore(end,Instruction.Create(OpCodes.Ldarg_2));
        proc.InsertBefore(end,Instruction.Create(OpCodes.Call,hook("Transfer")));
        // Hiring sends HaltWhatever. Swap crews before resending the orders,
        // so the hand-off wins over the stop instruction, including at capacity.
        proc=method("ConflictResolver","SolveItNOW").Body.GetILProcessor();
        before=Call(proc,"HasValidTransfer").Next;
        proc.InsertBefore(before,Instruction.Create(OpCodes.Ldarg_1));
        proc.InsertBefore(before,Instruction.Create(OpCodes.Ldarg_2));
        proc.InsertBefore(before,Instruction.Create(OpCodes.Call,hook("Exchange")));

        proc=method("AIErrorsStore","AddDecisionError").Body.GetILProcessor();
        start=proc.Body.Instructions[0];
        proc.InsertBefore(start,Instruction.Create(OpCodes.Ldarg_1));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Ldarg_2));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Call,hook("Detect")));
        proc=method("Labor","<AssignInstruction>m__1C").Body.GetILProcessor();
        start=proc.Body.Instructions[0];
        proc.InsertBefore(start,Instruction.Create(OpCodes.Ldarg_0));
        proc.InsertBefore(start,Instruction.Create(OpCodes.Call,hook("ClearError")));
    }
    static bool IsCall(Instruction i,string name){
        var m=i.Operand as MethodReference;
        return (i.OpCode==OpCodes.Call || i.OpCode==OpCodes.Callvirt) && m!=null && m.Name==name;
    }
    static Instruction Call(ILProcessor il,string name) {
        return il.Body.Instructions.Single(i=>IsCall(i,name));
    }
}
