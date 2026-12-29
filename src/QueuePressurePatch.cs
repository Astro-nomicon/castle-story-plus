using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class QueuePressurePatch {
    const string Ns="UnityEngine.Networking.";

    internal static void ApplyGame(ModuleDefinition game,ModuleDefinition runtime) {
        // The relay client creates its topology outside the UNet wrappers.
        Configure(game.GetType("Brix.Network.UNetManager"),runtime,"ConnectToServerViaRelay");
    }

    internal static void Apply(ModuleDefinition net,ModuleDefinition runtime) {
        Configure(net.GetType(Ns+"NetworkServerSimple"),runtime,"Configure","Initialize");
        Configure(net.GetType(Ns+"NetworkClient"),runtime,"Configure","PrepareForConnect");
        var packet=net.GetType(Ns+"ChannelPacket");
        var send=packet.Methods.Single(m=>m.Name=="SendToTransport");
        var test=send.Body.Instructions.Single(i=>i.OpCode==OpCodes.Bne_Un_S);
        // Only a reliable NoResources returns false before clearing m_Position.
        if(test.Previous.OpCode!=OpCodes.Ldc_I4_4 || test.Previous.Previous.OpCode!=OpCodes.Ldloc_0 ||
           test.Next.OpCode!=OpCodes.Ldc_I4_0 || test.Next.Next.OpCode!=OpCodes.Ret ||
           send.Body.Instructions.Count(i=>i.OpCode==OpCodes.Ret)!=2 ||
           send.Body.Instructions.Last().Previous.Previous.Operand!=packet.Fields.Single(f=>f.Name=="m_Position"))
            throw new InvalidDataException("ChannelPacket retry state");

        var flush=net.GetType(Ns+"ChannelBuffer").Methods.Single(m=>m.Name=="SendInternalBuffer");
        var code=flush.Body.Instructions;
        var take=code.Single(i=>i.OpCode==OpCodes.Callvirt && ((MethodReference)i.Operand).Name=="Dequeue");
        var queue=(MethodReference)take.Operand;
        var sent=code.First(i=>i.Operand==send).Next;
        var retry=code.Single(i=>i.OpCode==OpCodes.Callvirt && ((MethodReference)i.Operand).Name=="Enqueue");
        var done=retry.Next.Operand as Instruction;
        if(take.Previous.OpCode!=OpCodes.Ldfld || ((FieldReference)take.Previous.Operand).Name!="m_PendingPackets" ||
           take.Next.OpCode!=OpCodes.Stloc_0 || !packet.IsValueType || flush.Body.Variables[0].VariableType!=packet ||
           sent.OpCode!=OpCodes.Brtrue_S || sent.Next.Next.Next.Next!=retry || retry.Next.OpCode!=OpCodes.Br_S ||
           done==null || done.OpCode!=OpCodes.Ldc_I4_1 || done.Next.OpCode!=OpCodes.Ret)
            throw new InvalidDataException("ChannelBuffer pending queue");

        // UNet dequeues before attempting to send and moves a rejected head
        // behind all later packets. Peek a value copy instead. On transient
        // failure keep the original in place and leave the loop immediately.
        // Success and permanent errors consume the head and use native handling.
        take.Operand=new MethodReference("Peek",queue.ReturnType,queue.DeclaringType){HasThis=true};
        foreach(var jump in code.Where(i=>i.OpCode==OpCodes.Br_S))jump.OpCode=OpCodes.Br;
        var il=flush.Body.GetILProcessor();
        var consume=il.Create(OpCodes.Ldarg_0);
        il.InsertBefore(sent,il.Create(OpCodes.Dup));
        il.InsertBefore(sent,il.Create(OpCodes.Brtrue_S,consume));
        il.InsertBefore(sent,il.Create(OpCodes.Ldloca_S,flush.Body.Variables[0]));
        il.InsertBefore(sent,il.Create(OpCodes.Call,packet.Methods.Single(m=>m.Name=="IsEmpty")));
        il.InsertBefore(sent,il.Create(OpCodes.Brtrue_S,consume));
        il.InsertBefore(sent,il.Create(OpCodes.Pop));
        il.InsertBefore(sent,il.Create(OpCodes.Br,done));
        il.InsertBefore(sent,consume);
        il.InsertBefore(sent,il.Create(OpCodes.Ldfld,(FieldReference)take.Previous.Operand));
        il.InsertBefore(sent,il.Create(OpCodes.Callvirt,queue));
        il.InsertBefore(sent,il.Create(OpCodes.Pop));

        var report=runtime.GetType("QueuePressure").Methods.SingleOrDefault(m=>m.Name=="Refused");
        if(report==null)return;
        var after=send.Body.Instructions.Single(i=>i.OpCode==OpCodes.Callvirt &&
            ((MethodReference)i.Operand).Name=="TransportSend").Next;
        il=send.Body.GetILProcessor();
        il.InsertBefore(after,il.Create(OpCodes.Ldloc_0));
        il.InsertBefore(after,il.Create(OpCodes.Ldc_I4_4));
        il.InsertBefore(after,il.Create(OpCodes.Bne_Un_S,after));
        il.InsertBefore(after,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(after,il.Create(OpCodes.Ldarg_2));
        il.InsertBefore(after,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(after,il.Create(OpCodes.Ldfld,packet.Fields.Single(f=>f.Name=="m_IsReliable")));
        il.InsertBefore(after,il.Create(OpCodes.Call,net.ImportReference(report)));
    }

    static void Configure(TypeDefinition owner,ModuleDefinition runtime,params string[] methods) {
        var hook=owner.Module.ImportReference(runtime.GetType("QueuePressure").Methods.Single(m=>m.Name=="Configure"));
        foreach(string name in methods){
            var create=owner.Methods.Where(m=>m.HasBody && m.Name==name).SelectMany(m=>m.Body.Instructions)
                .Single(i=>i.OpCode==OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName==Ns+"HostTopology");
            var il=owner.Methods.Single(m=>m.HasBody && m.Name==name && m.Body.Instructions.Contains(create)).Body.GetILProcessor();
            il.InsertAfter(create,il.Create(OpCodes.Dup));
            il.InsertAfter(create.Next,il.Create(OpCodes.Call,hook));
        }
    }
}
