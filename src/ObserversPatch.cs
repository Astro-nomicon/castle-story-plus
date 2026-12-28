using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ObserversPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        var identity=module.GetType("UnityEngine.Networking.NetworkIdentity");
        var server=module.GetType("UnityEngine.Networking.NetworkServer");
        var field=identity.Fields.Single(f=>f.Name=="m_Observers");
        var getter=identity.Methods.Single(m=>m.Name=="get_observers");
        var body=getter.Body.Instructions;
        // The public property returns null or a new read-only wrapper. Leave it
        // unchanged for scripts and consumers that may keep the wrapper.
        if(!field.IsPrivate || field.IsStatic || getter.IsVirtual ||
           field.FieldType.FullName!="System.Collections.Generic.List`1<UnityEngine.Networking.NetworkConnection>" ||
           !body.Select(i=>i.OpCode.Code).SequenceEqual(new[]{ Code.Ldarg_0,Code.Ldfld,Code.Brtrue_S,
               Code.Ldnull,Code.Ret,Code.Ldarg_0,Code.Ldfld,Code.Newobj,Code.Ret }) ||
           body[1].Operand!=field || body[2].Operand!=body[5] || body[6].Operand!=field ||
           ((MethodReference)body[7].Operand).DeclaringType.FullName!=getter.ReturnType.FullName)
            throw new InvalidDataException("NetworkIdentity.observers");

        // Read the field again at every original access. A Send callback can
        // replace or mutate the list between the count and the next index.
        var live=new MethodDefinition("CspObservers",MethodAttributes.Assembly |
            MethodAttributes.HideBySig,field.FieldType);
        identity.Methods.Add(live);
        var il=live.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,field);
        il.Emit(OpCodes.Ret);

        var methods=module.GetMemberReferences().OfType<MethodReference>()
            .Where(m=>m.DeclaringType.FullName==field.FieldType.FullName).ToArray();
        var count=methods.Single(m=>m.Name=="get_Count");
        var item=methods.Single(m=>m.Name=="get_Item");
        foreach(var name in new[]{"SendToObservers","SendToReady","SendBytesToReady",
                                    "SendUnreliableToReady","SendByChannelToReady"}){
            var send=server.Methods.Single(m=>m.Name==name);
            var reads=send.Body.Instructions.Where(i=>i.OpCode==OpCodes.Callvirt && i.Operand==getter).ToArray();
            int n=(name=="SendBytesToReady" || name=="SendUnreliableToReady")?2:3;
            if(reads.Length!=n || (n==3 && reads[0].Next.OpCode!=OpCodes.Brtrue_S) ||
               (reads[n-1].Next.OpCode!=OpCodes.Ldloc_3 && reads[n-1].Next.OpCode!=OpCodes.Ldloc_S))
                throw new InvalidDataException("Observer reads in "+name);
            // Only calls immediately consuming this getter change. Null-context
            // broadcasts in the same methods still use NetworkServer.connections.
            Replace(reads[n-2].Next,getter.ReturnType,count);
            Replace(reads[n-1].Next.Next,getter.ReturnType,item);
            foreach(var read in reads)read.Operand=live;
        }
    }

    static void Replace(Instruction instruction,TypeReference original,MethodReference target)
    {
        var call=instruction.Operand as MethodReference;
        if(instruction.OpCode!=OpCodes.Callvirt || call==null ||
           call.DeclaringType.FullName!=original.FullName || call.Name!=target.Name ||
           call.Parameters.Count!=target.Parameters.Count || call.ReturnType.FullName!=target.ReturnType.FullName)
            throw new InvalidDataException("Observer list "+target.Name);
        instruction.Operand=target;
    }
}
