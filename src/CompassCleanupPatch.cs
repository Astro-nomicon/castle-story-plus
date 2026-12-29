using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class CompassCleanupPatch
{
    const string Ui="Brix.NewUI.Compass.";

    internal static void Apply(ModuleDefinition game)
    {
        var driver=game.GetType(Ui+"CompassDriverBricktron");
        var field=game.GetType(Ui+"CompassDriver").Fields.Single(f=>f.Name=="dispenser");
        var dispenser=game.GetType(Ui+"CompassDispenser");
        var registered=dispenser.Methods.Single(m=>m.Name=="IsSoloCompassRegistered" &&
            m.Parameters[0].ParameterType.FullName=="UnityEngine.GameObject");
        var get=dispenser.Methods.Single(m=>m.Name=="GetSoloCompass");
        var kill=driver.Methods.Single(m=>m.Name=="KillCompass");
        var hide=driver.Methods.Single(m=>m.Name=="DisableCompass");
        var create=driver.Methods.Single(m=>m.Name=="GetOrCreateCompass");
        var remove=driver.Methods.Single(m=>m.Name=="RemoveFromGroup");
        var discard=dispenser.Methods.Single(m=>m.Name=="DiscardSoloCompass" && m.Parameters.Count==2);
        var toggle=game.GetType(Ui+"SoloCompass").Methods.Single(m=>m.Name=="CullingToggle");
        var icon=game.GetType(Ui+"Compass").Methods.Single(m=>m.Name=="get_icon");
        var owner=kill.Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>()
            .Single(m=>m.FullName=="UnityEngine.GameObject UnityEngine.Component::get_gameObject()");
        var equal=driver.Methods.Single(m=>m.Name=="ValidateSignal").Body.Instructions
            .Select(i=>i.Operand).OfType<MethodReference>().First(m=>m.DeclaringType.FullName=="UnityEngine.Object" &&
                m.Name=="op_Equality");
        // A hover may end after scene teardown destroyed the target. Stock
        // code guards the box lookup, then dereferences it for both zones.
        var leave=game.GetType("Brix.Input.BoxDragPicker").Methods.Single(m=>m.Name=="OnLeaveGameObject");
        if(leave.IsStatic || leave.Parameters.Count!=1 || leave.Parameters[0].ParameterType.FullName!="UnityEngine.GameObject" ||
            leave.ReturnType.MetadataType!=MetadataType.Void ||
            !leave.Body.Instructions.Any(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="TryHoverEndCircle"))
            throw new InvalidDataException("Hover cleanup version");
        var picker=leave.Body.GetILProcessor();
        var entry=leave.Body.Instructions.First();
        picker.InsertBefore(entry,picker.Create(OpCodes.Ldarg_1));
        picker.InsertBefore(entry,picker.Create(OpCodes.Ldnull));
        picker.InsertBefore(entry,picker.Create(OpCodes.Call,equal));
        picker.InsertBefore(entry,picker.Create(OpCodes.Brfalse,entry));
        picker.InsertBefore(entry,picker.Create(OpCodes.Ret));

        if(field.FieldType!=dispenser || get.ReturnType!=toggle.DeclaringType ||
           get.Parameters[0].ParameterType.FullName!=owner.ReturnType.FullName ||
           kill.Body.CodeSize!=0x23 || hide.Body.CodeSize!=0x21 ||
           !kill.Body.Instructions.Any(i=>i.Operand==discard) || !hide.Body.Instructions.Any(i=>i.Operand==toggle) ||
           !hide.Body.Instructions.Any(i=>i.Operand==kill) ||
           new[]{kill,hide}.Any(m=>!m.Body.Instructions.Any(i=>i.Operand==create) ||
              !m.Body.Instructions.Any(i=>i.Operand==remove)))
            throw new InvalidDataException("Bricktron compass cleanup version");

        // Use the dispenser's private lookup without changing its visibility.
        // Removing a worker without a marker used to instantiate and enable one
        // during scene teardown, when Camera.main could already be gone.
        var find=new MethodDefinition("CspFindSoloCompass",MethodAttributes.Assembly,get.ReturnType);
        find.Parameters.Add(new ParameterDefinition(owner.ReturnType));
        dispenser.Methods.Add(find);
        var lookup=find.Body.GetILProcessor();
        var found=lookup.Create(OpCodes.Ldarg_0);
        lookup.Emit(OpCodes.Ldarg_0);
        lookup.Emit(OpCodes.Ldarg_1);
        lookup.Emit(OpCodes.Call,registered);
        lookup.Emit(OpCodes.Brtrue,found);
        lookup.Emit(OpCodes.Ldnull);
        lookup.Emit(OpCodes.Ret);
        lookup.Append(found);
        lookup.Emit(OpCodes.Ldarg_1);
        lookup.Emit(OpCodes.Call,get);
        lookup.Emit(OpCodes.Ret);

        // Keep the original culling notification on hide. Detach from the group
        // for the displayed icon, even if the worker has since changed jobs.
        foreach(var method in new[]{hide,kill}){
            var body=method.Body=new MethodBody(method){InitLocals=true};
            body.Variables.Add(new VariableDefinition(owner.ReturnType));
            body.Variables.Add(new VariableDefinition(get.ReturnType));
            var il=body.GetILProcessor();
            var done=il.Create(OpCodes.Ret);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld,field);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call,equal);
            il.Emit(OpCodes.Brtrue,done);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt,owner);
            il.Emit(OpCodes.Stloc_0);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld,field);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Callvirt,find);
            il.Emit(OpCodes.Stloc_1);
            il.Emit(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call,equal);
            il.Emit(OpCodes.Brtrue,done);
            if(method==hide){
                il.Emit(OpCodes.Ldloc_1);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Callvirt,toggle);
            }
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Callvirt,icon);
            il.Emit(OpCodes.Call,remove);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld,field);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Callvirt,discard);
            il.Append(done);
        }
    }
}
