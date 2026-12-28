using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class MemoryPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        ReuseSequence(game);
        DeferSoundCallback(game);
        StopShareNodeRegistrationOnExit(game);
    }

    // ShareNode returns itself to a pool and requests another finalizer for
    // its next use. Mono drains that queue at shutdown, even for rooted nodes.
    // Keep Release and the existing finally, but let the queue empty on exit.
    static void StopShareNodeRegistrationOnExit(ModuleDefinition game)
    {
        var type=game.GetType("Motus.Behavior.Sharer/ShareNode");
        var body=type.Methods.Single(m=>m.Name=="Finalize").Body;
        var register=body.Instructions.Single(i=>i.OpCode==OpCodes.Call &&
            ((MethodReference)i.Operand).FullName=="System.Void System.GC::ReRegisterForFinalize(System.Object)");
        var load=register.Previous;
        if(load.OpCode!=OpCodes.Ldarg_0 || load.Previous.OpCode!=OpCodes.Call ||
           load.Previous.Operand!=type.Methods.Single(m=>m.Name=="Release") ||
           register.Next.OpCode!=OpCodes.Leave || body.ExceptionHandlers.Count!=1 ||
           body.ExceptionHandlers[0].HandlerType!=ExceptionHandlerType.Finally)
            throw new InvalidDataException("ShareNode finalizer version");
        // Bind to the game's mscorlib, not the patch builder's .NET runtime.
        var env=new TypeReference("System","Environment",game,((MethodReference)register.Operand).DeclaringType.Scope);
        var shuttingDown=new MethodReference("get_HasShutdownStarted",game.TypeSystem.Boolean,env);
        var il=body.GetILProcessor();
        il.InsertBefore(load,il.Create(OpCodes.Call,shuttingDown));
        il.InsertBefore(load,il.Create(OpCodes.Brtrue,register.Next));
    }

    // Brancher returns each sequence (including its child list) to the same
    // pool as Sequencer, but was always constructing another one on demand.
    static void ReuseSequence(ModuleDefinition game)
    {
        var sequence=game.GetType("Motus.Behavior.Sequencer/SequenceNode");
        var builder=game.GetType("Motus.Behavior.Sequencer/Builder");
        var init=builder.Methods.Single(m=>m.Name=="Init");
        var request=(MethodReference)init.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call).Operand;
        var branch=game.GetType("Motus.Behavior.Brancher/Builder");
        var append=branch.Methods.Single(m=>m.Name=="AppendNode").Body;
        var create=append.Instructions.Single(i=>i.OpCode==OpCodes.Newobj);
        if(append.CodeSize!=0x4b || create.Offset!=0x32 ||
           ((MethodReference)create.Operand).DeclaringType!=sequence ||
           request.Name!="Request" || request.HasThis || request.Parameters.Count!=0 ||
           request.DeclaringType.FullName!=sequence.BaseType.FullName ||
           !sequence.Methods.Single(m=>m.Name=="Clear").Body.Instructions.Any(i=>
               i.OpCode==OpCodes.Callvirt && ((MethodReference)i.Operand).Name=="Clear"))
            throw new InvalidDataException("Sequence pool version");
        create.OpCode=OpCodes.Call;
        create.Operand=request;
    }

    // Most footsteps have no tracker. Only allocate the callback's capture if
    // it will be used. The existing sound API calls and callback stay intact.
    static void DeferSoundCallback(ModuleDefinition game)
    {
        var sound=game.GetType("Brix.Audio.SoundEngine");
        var body=sound.Methods.Single(m=>m.Name=="_Play" && m.Parameters.Count==2 &&
            m.Parameters[0].ParameterType.FullName=="System.String" &&
            m.Parameters[1].ParameterType.FullName=="UnityEngine.GameObject").Body;
        var code=body.Instructions;
        var capture=code.Single(i=>i.Offset==0x0d);
        var tracker=(FieldReference)capture.Operand;
        var check=code.Single(i=>i.Offset==0x19);
        var branch=code.Single(i=>i.Offset==0x1e);
        var first=code.Single(i=>i.Offset==0x23);
        if(body.CodeSize!=0x52 || body.Variables.Count!=1 || code[0].OpCode!=OpCodes.Newobj ||
           tracker.FieldType.FullName!="AudioGameObjectTracker" || capture.OpCode!=OpCodes.Stfld ||
           check.OpCode!=OpCodes.Call || ((MethodReference)check.Operand).Name!="op_Inequality" ||
           branch.OpCode!=OpCodes.Brfalse || ((Instruction)branch.Operand).Offset!=0x49)
            throw new InvalidDataException("Sound tracker version");
        var il=body.GetILProcessor();
        var local=new VariableDefinition(tracker.FieldType);
        body.Variables.Add(local);
        var ctor=(MethodReference)code[0].Operand;
        // Keep the original GetComponent and the overloaded Unity null check.
        while(code[0].Offset<7)il.Remove(code[0]);
        capture.OpCode=OpCodes.Stloc;
        capture.Operand=local;
        capture.Next.OpCode=OpCodes.Ldloc;
        capture.Next.Operand=local;
        il.Remove(capture.Next.Next);
        il.InsertBefore(first,il.Create(OpCodes.Newobj,ctor));
        il.InsertBefore(first,il.Create(OpCodes.Stloc_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldloc_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldloc,local));
        il.InsertBefore(first,il.Create(OpCodes.Stfld,tracker));
    }
}
