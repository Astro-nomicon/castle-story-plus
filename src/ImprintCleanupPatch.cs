using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ImprintCleanupPatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var quitter=game.GetType("Brix.Utils.ApplicationQuitter");
        var destroy=quitter.Methods.Single(m=>m.Name=="DestroyEverything");
        var entry=destroy.Body.Instructions[0];
        var watch=runtime.GetType("ImprintCleanup").Methods.Single(m=>m.Name=="Watch");
        if(!destroy.IsStatic || destroy.HasParameters || destroy.ReturnType.MetadataType!=MetadataType.Void ||
           entry.OpCode!=OpCodes.Call || entry.Operand!=quitter.Methods.Single(m=>m.Name=="GetAllScenes") ||
           quitter.Methods.Single(m=>m.Name=="Quit").Body.Instructions[0].Operand!=destroy ||
           !watch.IsStatic || !watch.IsPublic || watch.HasParameters || watch.ReturnType.MetadataType!=MetadataType.Void)
            throw new InvalidDataException("Imprint registry lifetime version");
        var il=destroy.Body.GetILProcessor();
        il.InsertBefore(entry,il.Create(OpCodes.Call,game.ImportReference(watch)));
    }
}
