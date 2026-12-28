using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VisionCleanupPatch
{
    internal static void Apply(ModuleDefinition game)
    {
        var vision=game.GetType("Brix.Game.SharedFactionVision");
        var faction=game.GetType("Brix.Game.Faction");
        var awake=vision.Methods.Single(m=>m.Name=="Awake").Body;
        var marker=game.GetType("Brix.Lua.LuaMarker").Methods.Single(m=>m.Name=="Start").Body;
        var signal=marker.Instructions.Single(i=>i.Offset==0x60);
        var destroy=vision.Methods.Single(m=>m.Name=="OnDestroy").Body;
        var factionDestroy=faction.Methods.Single(m=>m.Name=="OnDestroy").Body;
        var update=vision.Methods.Single(m=>m.Name=="BrixUpdate").Body.Instructions;
        var hooks=awake.Instructions.Where(i=>i.OpCode==OpCodes.Pop).ToArray();
        if(awake.CodeSize!=0x5a || hooks.Length!=2 ||
           ((MethodReference)hooks[0].Previous.Operand).Name!="Connect" ||
           ((MethodReference)hooks[1].Previous.Operand).Name!="LateConnectOnce" ||
           ((MethodReference)signal.Operand).Name!="get_OnDestroySignal" ||
           ((MethodReference)signal.Next.Operand).Name!="DisconnectWhen" ||
           destroy.CodeSize!=0x19 || factionDestroy.CodeSize!=0x13 ||
           ((MethodReference)destroy.Instructions.Last().Previous.Previous.Operand).Name!="Remove" ||
           ((MethodReference)factionDestroy.Instructions.Last().Previous.Previous.Operand).Name!="Remove" ||
           ((MethodReference)update.Last().Previous.Operand).Name!="Start")
            throw new InvalidDataException("Shared vision lifetime version");

        // Both Awake subscriptions are for the lifetime of the component. Use
        // Brix's own disconnector, including for a level closed before LevelReady.
        var il=awake.GetILProcessor();
        foreach(var pop in hooks){
            il.InsertBefore(pop,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(pop,il.Create(OpCodes.Call,(MethodReference)signal.Operand));
            il.InsertBefore(pop,il.Create(OpCodes.Call,(MethodReference)signal.Next.Operand));
        }

        // Base destruction has run all subscribers and removed this vision
        // from Common.SharedVisions. Detach the owner, leaving the lists usable
        // if another faction's incremental scan still references this instance.
        var owner=vision.Fields.Single(f=>f.Name=="Faction" && !f.IsStatic);
        var link=faction.Fields.Single(f=>f.Name=="SharedVision" && f.IsPublic && !f.IsStatic);
        var common=vision.Fields.Single(f=>f.Name=="_common");
        var all=common.FieldType.Resolve().Fields.Single(f=>f.Name=="SharedVisions");
        var cursor=common.FieldType.Resolve().Fields.Single(f=>f.Name=="Enumerator");
        il=destroy.GetILProcessor();
        var end=destroy.Instructions.Last();
        var check=il.Create(OpCodes.Ldarg_0);
        il.Remove(end);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,owner);
        il.Emit(OpCodes.Brfalse,check);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,owner);
        il.Emit(OpCodes.Ldfld,link);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Bne_Un,check);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,owner);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Stfld,link);
        il.Append(check);
        il.Emit(OpCodes.Ldfld,common);
        il.Emit(OpCodes.Ldfld,all);
        il.Emit(OpCodes.Callvirt,new MethodReference("get_Count",game.TypeSystem.Int32,all.FieldType){HasThis=true});
        il.Emit(OpCodes.Brtrue,end);
        // Start drops the two suspended scans, preserving the shared list.
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,common);
        il.Emit(OpCodes.Ldflda,cursor);
        il.Emit(OpCodes.Call,(MethodReference)update.Last().Previous.Operand);
        il.Append(end);

        // Late OnDestroy must not remove replacements from a subsequent match.
        il=factionDestroy.GetILProcessor();
        end=factionDestroy.Instructions.Last();
        foreach(var name in new[]{"_defaultEnemy","_defaultNeutral","_spectator"}){
            var field=faction.Fields.Single(f=>f.IsStatic && f.Name==name && f.FieldType==faction);
            var next=il.Create(OpCodes.Nop);
            il.InsertBefore(end,il.Create(OpCodes.Ldsfld,field));
            il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(end,il.Create(OpCodes.Bne_Un,next));
            il.InsertBefore(end,il.Create(OpCodes.Ldnull));
            il.InsertBefore(end,il.Create(OpCodes.Stsfld,field));
            il.InsertBefore(end,next);
        }
    }
}
