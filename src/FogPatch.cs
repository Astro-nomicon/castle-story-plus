using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class FogPatch {
    internal static void Apply(ModuleDefinition game, ModuleDefinition src) {
        var renderer = game.GetType("FogOfWarRenderer");
        var populate = renderer.Methods.Single(m => m.Name == "PopulateVisionArray");
        var hook = src.GetType("FogVision").Methods.Single(m => m.Name == "Populate");
        if (populate.IsStatic || populate.HasParameters || populate.ReturnType.MetadataType != MetadataType.Int32 ||
            populate.Body.CodeSize != 713 || (int)renderer.Fields.Single(f => f.Name == "NVisionArray").Constant != 128 ||
            (int)renderer.Fields.Single(f => f.Name == "NDistanceClasses").Constant != 20)
            throw new InvalidOperationException("Unsupported fog renderer");

        // Leave faction registration, clearing unused slots and shader uploads intact.
        populate.Body = new MethodBody(populate);
        var il = populate.Body.GetILProcessor();
        int arg = 0;
        foreach (string name in new[] { "_allVisions", "_visionArray", "_distanceClasses", "cameraFadeoutDistanceMax" }) {
            var field = renderer.Fields.Single(f => f.Name == name);
            if (field.IsStatic || field.FieldType.FullName != hook.Parameters[arg++].ParameterType.FullName)
                throw new InvalidOperationException("Unexpected fog field " + name);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
        }
        foreach (string name in new[] { "cspExcess", "cspBands" }) {
            var type = ((ByReferenceType)hook.Parameters[arg++].ParameterType).ElementType;
            var field = new FieldDefinition(name, FieldAttributes.Private | FieldAttributes.NotSerialized,
                game.ImportReference(type));
            renderer.Fields.Add(field);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldflda, field);
        }
        il.Emit(OpCodes.Call, game.ImportReference(hook));
        il.Emit(OpCodes.Ret);
    }
}
