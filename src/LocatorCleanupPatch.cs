using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class LocatorCleanupPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        RestoreLobbyUnsubscribe(game);
        var owner=game.GetType("Brix.Transactions.Transactor");
        var locator=game.GetType("Brix.Game.Network.NetworkLocator`1");
        var init=game.GetType("Brix.Game.AI.BaseLabor").Methods.Single(m=>m.Name=="Initialize").Body;
        var ctor=(MethodReference)init.Instructions.Single(i=>i.Offset==0x14).Operand;
        var lookup=locator.Methods.Single(m=>m.Name=="GetOrCreateLocator" && m.Parameters.Count==1);
        var field=(FieldReference)lookup.Body.Instructions[0].Operand;
        var map=(GenericInstanceType)field.FieldType;
        if(owner.BaseType.FullName!="UnityEngine.MonoBehaviour" || owner.Methods.Any(m=>m.Name=="OnDestroy") ||
           ctor.FullName!="System.Void Brix.Game.Network.NetworkSignal`1<Brix.Game.AI.TaskResult>::.ctor(Brix.Transactions.Transactor)" ||
           lookup.Body.Instructions[0].OpCode!=OpCodes.Ldsfld || field.Name!="transactor2locator" ||
           map.FullName!="System.Collections.Generic.Dictionary`2<Brix.Transactions.Transactor,Brix.Game.Network.NetworkLocator`1<T>>" ||
           locator.Methods.Any(m=>m.Name=="CspReleaseOwner"))
            throw new InvalidDataException("Labor signal locator version");

        // The protected map roots the registry, signal and its public handle.
        // Leave registry contents and IDs intact for any outstanding handles.
        var release=new MethodDefinition("CspReleaseOwner",MethodAttributes.Assembly |
            MethodAttributes.Static | MethodAttributes.HideBySig,game.TypeSystem.Void);
        release.Parameters.Add(new ParameterDefinition(owner));
        locator.Methods.Add(release);
        var remove=new MethodReference("Remove",game.TypeSystem.Boolean,map){HasThis=true};
        remove.Parameters.Add(new ParameterDefinition(map.ElementType.GenericParameters[0]));
        var il=release.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld,field);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt,remove);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);

        // Several labor components can share one Transactor. Detach this key
        // only on its final Unity callback, never on a disconnect or disable.
        var concrete=new GenericInstanceType(locator);
        concrete.GenericArguments.Add(ctor.DeclaringType);
        var call=new MethodReference(release.Name,game.TypeSystem.Void,concrete);
        call.Parameters.Add(new ParameterDefinition(owner));
        var destroy=new MethodDefinition("OnDestroy",MethodAttributes.Private |
            MethodAttributes.HideBySig,game.TypeSystem.Void);
        owner.Methods.Add(destroy);
        il=destroy.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,call);
        il.Emit(OpCodes.Ret);
    }

    const string LobbyBase="UnityEngine.Networking.NetworkLobbyPlayer";

    internal static void ApplyNetworking(ModuleDefinition network)
    {
        var type=network.GetType(LobbyBase);
        var enable=type.Methods.Single(m=>m.Name=="OnEnable");
        var disable=type.Methods.Single(m=>m.Name=="OnDisable");
        if(!disable.IsPrivate || disable.IsStatic || disable.IsVirtual || disable.HasParameters ||
           enable.Body.CodeSize!=18 || disable.Body.CodeSize!=18 ||
           enable.Body.Instructions[1].OpCode!=OpCodes.Ldftn || disable.Body.Instructions[1].OpCode!=OpCodes.Ldftn ||
           enable.Body.Instructions[1].Operand!=disable.Body.Instructions[1].Operand ||
           ((MethodReference)disable.Body.Instructions[1].Operand).Name!="OnSceneLoaded" ||
           ((MethodReference)enable.Body.Instructions[3].Operand).Name!="add_sceneLoaded" ||
           ((MethodReference)disable.Body.Instructions[3].Operand).Name!="remove_sceneLoaded")
            throw new InvalidDataException("NetworkLobbyPlayer scene events version");
        disable.IsFamily=true;
        DisconnectLocalObservers(network);
        ReleaseStoppedServer(network);
    }

    static void ReleaseStoppedServer(ModuleDefinition network)
    {
        var type=network.GetType("UnityEngine.Networking.NetworkServer");
        var instance=type.Fields.Single(f=>f.Name=="s_Instance" && f.IsStatic);
        var scene=type.Fields.Single(f=>f.Name=="m_NetworkScene" && !f.IsStatic);
        var sceneType=network.GetType("UnityEngine.Networking.NetworkScene");
        var objects=sceneType.Methods.Single(m=>m.Name=="get_localObjects");
        var clear=sceneType.Methods.Single(m=>m.Name=="ClearLocalObjects").Body.Instructions;
        var call=(MethodReference)clear[2].Operand;
        if(scene.FieldType!=sceneType || !objects.IsAssembly || objects.Body.Instructions[1].Operand!=clear[1].Operand ||
           ((FieldReference)clear[1].Operand).Name!="m_LocalObjects" || call.Name!="Clear" ||
           call.DeclaringType.FullName!=objects.ReturnType.FullName || !(instance.FieldType is RequiredModifierType))
            throw new InvalidDataException("Server scene storage version");

        foreach(var name in new[]{"Shutdown","Reset"}){
            var body=type.Methods.Single(m=>m.Name==name && m.IsStatic).Body;
            var end=body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
            if(body.CodeSize!=(name=="Shutdown"?0x42:0x19) || end.Previous.OpCode!=OpCodes.Stsfld ||
               ((FieldReference)end.Previous.Operand).Name!="s_Active" ||
               body.Instructions.Single(i=>i.OpCode==OpCodes.Stsfld && i.Operand==instance).Previous.OpCode!=OpCodes.Volatile)
                throw new InvalidDataException("Server teardown version");
            // Capture the original server before transport shutdown. Never use
            // NetworkServer.objects here: its getter creates a fresh singleton.
            var server=new VariableDefinition(type);
            body.Variables.Add(server);
            var il=body.GetILProcessor();
            var start=body.Instructions[0];
            il.InsertBefore(start,il.Create(OpCodes.Volatile));
            il.InsertBefore(start,il.Create(OpCodes.Ldsfld,instance));
            il.InsertBefore(start,il.Create(OpCodes.Stloc,server));
            il.InsertBefore(end,il.Create(OpCodes.Ldloc,server));
            il.InsertBefore(end,il.Create(OpCodes.Brfalse_S,end));
            il.InsertBefore(end,il.Create(OpCodes.Ldloc,server));
            il.InsertBefore(end,il.Create(OpCodes.Volatile));
            il.InsertBefore(end,il.Create(OpCodes.Ldsfld,instance));
            il.InsertBefore(end,il.Create(OpCodes.Beq_S,end));
            il.InsertBefore(end,il.Create(OpCodes.Ldloc,server));
            il.InsertBefore(end,il.Create(OpCodes.Ldfld,scene));
            il.InsertBefore(end,il.Create(OpCodes.Callvirt,objects));
            il.InsertBefore(end,il.Create(OpCodes.Callvirt,call));
        }
    }

    static void DisconnectLocalObservers(ModuleDefinition network)
    {
        var connection=network.GetType("UnityEngine.Networking.NetworkConnection");
        var local=network.GetType("UnityEngine.Networking.ULocalConnectionToClient");
        var body=connection.Methods.Single(m=>m.Name=="Disconnect" && !m.HasParameters).Body;
        var early=body.Instructions.Single(i=>i.Offset==0x21);
        var cleanup=body.Instructions.Single(i=>i.Offset==0x36);
        if(local.BaseType.FullName!=connection.FullName || body.CodeSize!=0x3d ||
           early.OpCode!=OpCodes.Ret || early.Previous.OpCode!=OpCodes.Bne_Un_S ||
           early.Previous.Operand!=early.Next || early.Previous.Previous.OpCode!=OpCodes.Ldc_I4_M1 ||
           ((FieldReference)early.Previous.Previous.Previous.Operand).Name!="hostId" ||
           cleanup.OpCode!=OpCodes.Ldarg_0 || cleanup.Next.OpCode!=OpCodes.Call ||
           ((MethodReference)cleanup.Next.Operand).FullName!="System.Void UnityEngine.Networking.NetworkConnection::RemoveObservers()")
            throw new InvalidDataException("Local observer disconnect version");

        // The server's local connection has no transport host. Reuse just the
        // normal observer cleanup after the transport call, without sending.
        var il=body.GetILProcessor();
        il.InsertBefore(early,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(early,il.Create(OpCodes.Isinst,local));
        il.InsertBefore(early,il.Create(OpCodes.Brtrue_S,cleanup));
    }

    static void RestoreLobbyUnsubscribe(ModuleDefinition game)
    {
        var player=game.GetType("Brix.Network.LobbyPlayer");
        var disable=player.Methods.Single(m=>m.Name=="OnDisable");
        var first=disable.Body.Instructions[0];
        if(player.BaseType.FullName!=LobbyBase || player.Methods.Any(m=>m.Name=="OnEnable") ||
           disable.IsStatic || disable.HasParameters || disable.Body.CodeSize!=0x48 ||
           first.OpCode!=OpCodes.Call || ((MethodReference)first.Operand).Name!="get_instance")
            throw new InvalidDataException("LobbyPlayer.OnDisable version");

        // Unity finds the derived OnDisable instead of the inherited callback.
        // Unsubscribe before the lobby notifies listeners or destroys the object.
        var unsubscribe=new MethodReference("OnDisable",game.TypeSystem.Void,player.BaseType){HasThis=true};
        var il=disable.Body.GetILProcessor();
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Call,unsubscribe));
    }
}
