using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class RenderMemoryPatch
{
    internal static void Apply(ModuleDefinition game, ModuleDefinition runtime)
    {
        // Generated batches can also be requested later by a damaged resource.
        // Use the owning LOD pool's prefix, not a Unity name lookup per mesh.
        var type=game.GetType("Brix.Engine.Environment.NaturePooler");
        var builders=type.Methods.Where(m=>m.Name=="GetCombinedMesh").ToArray();
        if(builders.Length!=2)throw new InvalidDataException("Nature pool overloads");
        var prefix=type.Fields.Single(f=>f.Name=="_namePrefix" && f.FieldType.MetadataType==MetadataType.String);
        var upload=game.ImportReference(runtime.GetType("StoryProbe").Methods.Single(m=>m.Name=="UploadNatureMesh"));
        foreach(var method in builders)
        {
            var body=method.Body;
            var ins=body.Instructions;
            var store=ins[ins.Count-3];
            var call=store.Operand as MethodReference;
            var bounds=ins[ins.Count-8].Operand as MethodReference;
            if((body.CodeSize!=0xd9 && body.CodeSize!=0x1a7) ||
               store.OpCode!=OpCodes.Callvirt || call==null || call.Name!="set_Item" ||
               call.DeclaringType.FullName!="System.Collections.Generic.Dictionary`2<System.Int32,UnityEngine.Mesh>" ||
               bounds==null || bounds.FullName!="System.Void UnityEngine.Mesh::set_bounds(UnityEngine.Bounds)" ||
               ins.Count(i=>i.OpCode==OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.FullName=="UnityEngine.Mesh")!=1)
                throw new InvalidDataException("Nature pool mesh creation");
            // Only cache misses pass this point. Preserve the dictionary, key and mesh.
            var il=body.GetILProcessor();
            il.InsertBefore(store,il.Create(OpCodes.Dup));
            il.InsertBefore(store,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(store,il.Create(OpCodes.Ldfld,prefix));
            il.InsertBefore(store,il.Create(OpCodes.Call,upload));
        }
    }
}
