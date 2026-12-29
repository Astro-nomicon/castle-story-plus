using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Register new functions through the game's own LuaDrivable discovery. Existing
// harvest commands and enum conversions stay untouched.
internal static class ForestMenuPatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var ui=runtime.GetType("ForestMenu");
        var observer=game.GetType("UIGameObserver");
        var project=game.GetType("Brix.Game.AI.HarvestProject");
        Bridge(game,ui,observer,"NewHarvestTask_Trees","CspNewForest","CspPlacingForest");
        Bridge(game,ui,project,"GetNatureTypeFlag","CspIsForest","CspForestEnabled","CspToggleForest");

        var icon=project.Methods.Single(m=>m.Name=="get_BeaconSpriteOverride");
        var il=icon.Body.GetILProcessor();
        var entry=icon.Body.Instructions[0];
        var special=ui.Methods.Single(m=>m.Name=="BeaconIcon");
        if(icon.IsStatic || icon.HasParameters || icon.ReturnType.FullName!=special.ReturnType.FullName)
            throw new InvalidDataException("Harvest beacon icon");
        il.InsertBefore(entry,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(entry,il.Create(OpCodes.Call,game.ImportReference(special)));
        il.InsertBefore(entry,il.Create(OpCodes.Dup));
        var drop=il.Create(OpCodes.Pop);
        il.InsertBefore(entry,il.Create(OpCodes.Brfalse,drop));
        il.InsertBefore(entry,il.Create(OpCodes.Ret));
        il.InsertBefore(entry,drop);

        var badge=game.ImportReference(ui.Methods.Single(m=>m.Name=="OrderIcon"));
        Badge(game.GetType("Brix.Game.AI.Labor"),"GetAssignationIcon",badge);
        Badge(game.GetType("Brix.Game.Beacons.BeaconDriver"),"SetMeta",badge);
        Badge(game.GetType("BaliseOverheadDisplayDriver"),"InitValues",badge);

        var pie=game.GetType("Brix.Legacy.PieContenu");
        // Start -> Game -> New Task/Project share the same button list.
        // Batir runs once per level, GenerateButtonData only once per wheel.
        var build=pie.Methods.Single(m=>m.Name=="GenerateButtonData" && m.IsStatic &&
            m.Parameters[0].ParameterType.FullName==pie.FullName+"/Menu");
        var end=build.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        il=build.Body.GetILProcessor();
        il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
        foreach(string name in new[]{"boutons","boutonAbsent"})
            il.InsertBefore(end,il.Create(OpCodes.Ldsfld,pie.Fields.Single(f=>f.Name==name)));
        il.InsertBefore(end,il.Create(OpCodes.Call,game.ImportReference(ui.Methods.Single(m=>m.Name=="Wheel"))));
    }

    static void Badge(TypeDefinition type,string name,MethodReference hook)
    {
        var method=type.Methods.Single(m=>m.Name==name);
        var get=method.Body.Instructions.Single(i=>i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName=="Brix.Game.Beacons.BeaconMeta" &&
            ((MethodReference)i.Operand).Name=="get_sprite");
        var il=method.Body.GetILProcessor();
        var next=get.Next;
        il.InsertBefore(next,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(next,il.Create(OpCodes.Call,hook));
    }

    static void Bridge(ModuleDefinition game,TypeDefinition ui,TypeDefinition type,string exemplar,params string[] names)
    {
        var original=type.Methods.Single(m=>m.Name=="lua_"+exemplar);
        var tag=original.CustomAttributes.Single(a=>a.AttributeType.FullName=="Brix.Lua.LuaDrivable");
        if(!original.IsStatic || original.Parameters.Count!=2 || tag.ConstructorArguments.Count!=1 ||
           (string)tag.ConstructorArguments[0].Value!=exemplar)
            throw new InvalidDataException("Lua bridge "+exemplar);
        foreach(var name in names){
            var callback=ui.Methods.Single(m=>m.Name==name);
            if(!callback.IsStatic || !callback.IsPublic || callback.Parameters.Count!=1 ||
               callback.Parameters[0].ParameterType.FullName!=original.Parameters[1].ParameterType.FullName ||
               callback.ReturnType.FullName!=original.ReturnType.FullName)
                throw new InvalidDataException("Forest callback "+name);
            var method=new MethodDefinition("lua_"+name,original.Attributes,original.ReturnType);
            foreach(var p in original.Parameters)method.Parameters.Add(new ParameterDefinition(p.Name,p.Attributes,p.ParameterType));
            var link=new CustomAttribute(tag.Constructor);
            link.ConstructorArguments.Add(new CustomAttributeArgument(game.TypeSystem.String,name));
            method.CustomAttributes.Add(link);
            type.Methods.Add(method);
            var il=method.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call,game.ImportReference(callback));
            il.Emit(OpCodes.Ret);
        }
    }
}
