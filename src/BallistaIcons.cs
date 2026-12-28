using System.Collections.Generic;
using System.IO;
using Brix.UI.Icons;
using UnityEngine;

public static class BallistaIcons
{
    static readonly Dictionary<string,MetaIcon> icons = new Dictionary<string,MetaIcon>();
    static readonly string[] gear={"CSP_Mace","CSP_WarBelt","CSP_WarBoots","CSP_MaceKit","CSP_Maceman","CSP_MacemanSelected"};

    public static MetaIcon Lookup(IconKey key)
    {
        if (key == null || key.Database != "CastleStoryPlus") return null;
        MetaIcon result;
        if (icons.TryGetValue(key.Name, out result) && result.Image64 && result.Image32) return result;
        int part=System.Array.IndexOf(gear,key.Name);
        if(part>=0){
            var sprite=MaceKit.Icon(part);
            return icons[key.Name]=new MetaIcon { Name=key.Name, Image64=sprite, Image32=sprite };
        }
        using (var stream = typeof(BallistaIcons).Assembly.GetManifestResourceStream("Ballista.icons"))
        using (var input = new BinaryReader(stream)) {
            foreach (var name in new[]{"CSP_Ballista","CSP_WoodBolt","CSP_IronBolt","CSP_Auto","CSP_AnyBolt"})
                icons[name] = new MetaIcon { Name = name, Image64 = Read(input,name,64), Image32 = Read(input,name,32) };
        }
        return icons[key.Name];
    }

    static Sprite Read(BinaryReader input, string name, int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.name = name + size;
        tex.hideFlags = HideFlags.HideAndDontSave;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.LoadRawTextureData(input.ReadBytes(size * size * 4));
        tex.Apply(false, true);
        var sprite = Sprite.Create(tex, new Rect(0,0,size,size), new Vector2(.5f,.5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = tex.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
