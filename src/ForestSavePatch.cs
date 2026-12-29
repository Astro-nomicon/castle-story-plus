using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ForestSavePatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var sky=game.GetType("Journee");
        var instance=sky.Fields.Single(f=>f.Name=="instance" && f.IsStatic);
        var json=sky.Fields.Single(f=>f.Name=="Heure").CustomAttributes.Single(
            a=>a.AttributeType.FullName=="Newtonsoft.Json.JsonPropertyAttribute");
        // The game omits integer zero, but TreeInfo's constructor defaults
        // a missing size to 15. Explicitly write s=0 for the smallest trunk.
        // Old maps with a missing s still use the vanilla default.
        var size=game.GetType("Brix.Assets.Asset_Map/TreeInfo").Fields.Single(f=>f.Name=="s");
        var sizeAttr=new CustomAttribute(json.Constructor);
        var handling=json.AttributeType.Resolve().Properties.Single(p=>p.Name=="DefaultValueHandling").PropertyType;
        sizeAttr.Properties.Add(new CustomAttributeNamedArgument("DefaultValueHandling",
            new CustomAttributeArgument(game.ImportReference(handling),handling.Resolve().Fields.Single(f=>f.Name=="Include").Constant)));
        size.CustomAttributes.Add(sizeAttr);
        var field=new FieldDefinition("CSP_Forest",FieldAttributes.Assembly,game.TypeSystem.String);
        field.CustomAttributes.Add(new CustomAttribute(json.Constructor));
        sky.Fields.Add(field);
        Func<string,MethodReference> growth=name=>game.ImportReference(
            runtime.GetType("ForestGrowth").Methods.Single(m=>m.Name==name));
        var save=game.GetType("Brix.Assets.Asset_Map").Methods.Single(m=>m.Name=="Disk_Save");
        var il=save.Body.GetILProcessor();
        var entry=save.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name=="ListAllTreePositionAndSize").Previous;
        if(!(entry.Operand is MethodReference) || ((MethodReference)entry.Operand).Name!="get_Instance")
            throw new InvalidOperationException("Unexpected tree save path");
        il.InsertBefore(entry,il.Create(OpCodes.Ldsfld,instance));
        il.InsertBefore(entry,il.Create(OpCodes.Brfalse,entry));
        il.InsertBefore(entry,il.Create(OpCodes.Ldsfld,instance));
        il.InsertBefore(entry,il.Create(OpCodes.Call,growth("Capture")));
        il.InsertBefore(entry,il.Create(OpCodes.Stfld,field));

        // LevelLoaded runs after the native tree list and GameObject JSON.
        // Drop the input after reading it, including for non-host instances.
        var load=sky.Methods.Single(m=>m.Name=="Initialize");
        il=load.Body.GetILProcessor();
        entry=load.Body.Instructions.First();
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(entry,il.Create(OpCodes.Ldfld,field));
        il.InsertBefore(entry,il.Create(OpCodes.Call,growth("Restore")));
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(entry,il.Create(OpCodes.Ldnull));
        il.InsertBefore(entry,il.Create(OpCodes.Stfld,field));
    }
}
