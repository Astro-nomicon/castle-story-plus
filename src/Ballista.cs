using System;
using UnityEngine;
using Brix.External.Factories;
using Brix.Game.Components;
using Brix.Game.AI;
using Key = Brix.External.Factories.Factory.AssetKey;

public static class Ballista
{
    const string Name = "CSP_Ballista";
    static bool ready;

    // Run before FactoryLoader initializes components and BlueprintMapper indexes them.
    public static void Register()
    {
        ready = false;
        var plan = new Key("Blueprints", Name);
        var original = Factory.Peek(new Key("Blueprints", "Catapult"));
        var source = original.GetComponent<Blueprint>().BlueprintResult;
        var result = new Key(source.Factory, Name);
        if (Factory.Exist(plan) || Factory.Exist(result)) {
            Debug.LogError("[Plus] Duplicate ballista keys");
            return;
        }
        var weapon = Clone(Factory.Peek(source), result);
        var blueprint = Clone(original, plan);
        blueprint.GetComponent<Blueprint>().BlueprintResult = result;
        var capacity = blueprint.GetComponent<Brix.Game.Semantique.Recepteur>().BaseCapacity;
        capacity.Remove(new StoneBlock());
        capacity.Remove(new PlankBlock());
        capacity.Remove(new Cog());
        capacity.Add(new WoodBlock { valeur = 2 });
        capacity.Add(new PlankBlock { valeur = 16 });
        capacity.Add(new Cog { valeur = 4 });
        capacity.Add(new Iron { valeur = 8 });
        capacity.Add(new Rope { valeur = 2 });
        BallistaModel.Install(weapon, blueprint);
        RegisterTemplate(weapon, result);
        RegisterTemplate(blueprint, plan);
        RegisterCarryProps(weapon.GetComponent<BallistaRack>());
        foreach(string name in new[]{"Pallet","Workbench","MachineShop"}){
            var key=new Key("Blueprints",name);
            if(!Factory.Exist(key))continue;
            var bp=Factory.Peek(key).GetComponent<Blueprint>();
            if(!bp || !Factory.Exist(bp.BlueprintResult))continue;
            var prefab=Factory.Peek(bp.BlueprintResult);
            if(prefab && !prefab.GetComponent<BoltSupply>())prefab.AddComponent<BoltSupply>().depot=name=="Pallet";
        }
        ready = Factory.Peek(plan) == blueprint && Factory.Peek(result) == weapon;
    }

    // Keep the single ingot's Tool, Grip, slot and animation. Only the visible
    // mesh changes. Toolbag spawns the prop for all peers and returns it to its pool.
    internal static readonly Key[] carried=new Key[2];
    static void RegisterCarryProps(BallistaRack rack)
    {
        var key=Accessories.HeldIron1;
        if(!Factory.Exist(key))return;
        var source=Factory.Peek(key);
        var original=source.GetComponentInChildren<MeshFilter>(true);
        if(!original || !original.sharedMesh || !original.GetComponent<MeshRenderer>() ||
            !source.GetComponent<Grip>() || !source.GetComponent<FactoryImprint>())return;
        for(int i=0;i<2;i++){
            var id=new Key(key.Factory,i==0?"CSP_HeldWoodBolt":"CSP_HeldIronBolt");
            var copy=Clone(source,id);
            var filter=copy.GetComponentInChildren<MeshFilter>(true);
            var mesh=UnityEngine.Object.Instantiate(rack.variants[i]);
            var center=mesh.bounds.center;
            var grip=original.sharedMesh.bounds.center;
            var vertices=mesh.vertices;
            var across=Quaternion.AngleAxis(90f,Vector3.up);
            var normals=mesh.normals;
            for(int j=0;j<vertices.Length;j++)vertices[j]=grip+across*(vertices[j]-center)*.46f;
            for(int j=0;j<normals.Length;j++)normals[j]=across*normals[j];
            mesh.normals=normals;
            mesh.vertices=vertices;
            mesh.RecalculateBounds();
            filter.sharedMesh=mesh;
            filter.GetComponent<MeshRenderer>().sharedMaterial=rack.slots[0].GetComponent<MeshRenderer>().sharedMaterial;
            RegisterTemplate(copy,id);
            carried[i]=id;
        }
    }

    static GameObject Clone(GameObject source, Key key)
    {
        var copy = UnityEngine.Object.Instantiate(source);
        copy.name = key.Name;
        copy.GetComponent<FactoryImprint>().AssetKey = key;
        return copy;
    }

    static void RegisterTemplate(GameObject copy, Key key)
    {
        var factory = Factory.GetFactory(key.Factory);
        copy.transform.SetParent(factory.transform, false);
        factory.ResetTemplateCache();
    }

    // Presets can override config.lua before the mode initializes its rules.
    internal static string ModeLimit(string code, string path)
    {
        int start=path.LastIndexOf("Gamemodes/",StringComparison.OrdinalIgnoreCase);
        if(start<0 || (start>0 && path[start-1]!='/'))return code;
        string file=path.Substring(start+10).ToLowerInvariant();
        int split=file.IndexOf('/');
        if(split<0)return code;
        string mode=file.Substring(0,split);
        if(mode!="conquest" && mode!="invasion" && mode!="grabthegems")return code;
        file=file.Substring(split+1);
        if(file=="config.lua")
            return System.Text.RegularExpressions.Regex.Replace(code,@"(?m)^([ \t]*bricktronCap\s*=\s*)\d+", "${1}100");
        if(file==(mode=="grabthegems"?"data/data_clientside.lua":"clientside.lua"))
            return code.Replace("Rules.bricktronCap = sv_Settings.bricktronCap",
                "sv_Settings.bricktronCap = 100\nRules.bricktronCap = 100");
        return code;
    }

    public static string Menu(string code, string path)
    {
        path=path.Replace('\\','/');
        if(path.IndexOf("Gamemodes/",StringComparison.OrdinalIgnoreCase)>=0)return ModeLimit(code,path);
        code = TutorialCleanup.Menu(code, path);
        code = ForestMenu.Menu(code, path);
        code = CrewRefresh.Menu(code, path);
        code = BoltSupply.Menu(code, path);
        if (!ready || !path.EndsWith("/LUI/Meta/Meta_Structure.lua", StringComparison.OrdinalIgnoreCase))
            return code;
        int pos = code.IndexOf("AssetKey.New(\"Blueprints\", \"Catapult\")", StringComparison.Ordinal);
        int end = pos < 0 ? -1 : code.IndexOf('\n', pos);
        if (end < 0 || code.Contains(Name)) return code;
        string label = Application.systemLanguage == SystemLanguage.Russian ? "Баллиста" : "Ballista";
        return code.Insert(end + 1, "_t.Add(AssetKey.New(\"Blueprints\", \"" + Name +
            "\"), { Name = ||\"" + label + "\", Icon = ||IconKeys.CSP_Ballista:Get64(), Hotkey = \"\", groupId = 4 })\n");
    }
}
