using System.Linq;
using Mono.Cecil;

internal static class ForestZonePatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition runtime)
    {
        var data=game.GetType("HarvestData");
        var json=data.Fields.Single(f=>f.Name=="acceptedTypes").CustomAttributes
            .Single(a=>a.AttributeType.FullName=="Newtonsoft.Json.JsonPropertyAttribute").Constructor;
        var sites=runtime.GetType("ForestZone").Fields.Single(f=>f.Name=="completed").FieldType;
        var properties=json.DeclaringType.Resolve().Properties;
        // Keep the save contract on the native project component. A zone
        // can also be just a client-side placement preview without an order.
        foreach(string name in new[]{"CSP_ForestSown","CSP_ForestReclaimed"}){
            var field=new FieldDefinition(name,FieldAttributes.Private,game.ImportReference(sites));
            var attr=new CustomAttribute(json);
            // Replace even a set bound during Awake. Do not append to a
            // previous instance, or write new null fields to logging orders.
            foreach(var setting in new[]{"ObjectCreationHandling","NullValueHandling"}){
                var type=properties.Single(p=>p.Name==setting).PropertyType;
                string option=setting=="ObjectCreationHandling" ? "Replace" : "Ignore";
                var value=type.Resolve().Fields.Single(f=>f.Name==option).Constant;
                attr.Properties.Add(new CustomAttributeNamedArgument(setting,
                    new CustomAttributeArgument(game.ImportReference(type),value)));
            }
            field.CustomAttributes.Add(attr);
            data.Fields.Add(field);
        }
    }
}
