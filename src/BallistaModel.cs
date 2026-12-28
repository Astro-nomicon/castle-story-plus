using System;
using System.IO;
using UnityEngine;

// Reuse the stock renderer hierarchy so selection, placement and traverse still work.
internal static class BallistaModel
{
    internal const float Ground = -.50f;

    // Both atlases store only mip 0. LoadRawTextureData would require the
    // entire mip chain. Upload level zero and let Unity build the rest.
    static Texture2D ReadAtlas(BinaryReader input, Color32[] pixels, string name, bool linear)
    {
        var bytes = input.ReadBytes(pixels.Length * 4);
        if (bytes.Length != pixels.Length * 4) throw new InvalidDataException(name);
        for (int i = 0, j = 0; i < pixels.Length; i++, j += 4)
            pixels[i] = new Color32(bytes[j], bytes[j+1], bytes[j+2], bytes[j+3]);
        var texture = new Texture2D(512, 512, TextureFormat.RGBA32, true, linear);
        texture.name = name;
        texture.SetPixels32(pixels, 0);
        texture.Apply(true, true);
        return texture;
    }

    public static void Install(GameObject weapon, GameObject plan)
    {
        var frame = weapon.transform.Find("Catapulte_Frame");
        var ghost = plan.transform.Find("CatapultFrame");
        using (var input = new BinaryReader(typeof(BallistaModel).Assembly.GetManifestResourceStream("Ballista.mesh")))
        {
            var pixels = new Color32[512 * 512];
            var palette = ReadAtlas(input, pixels, "Ballista oak and iron", false);
            var finish = ReadAtlas(input, pixels, "CSP iron and bronze", true);
            var material = new Material(Shader.Find("Standard"));
            material.name = "CSP Ballista";
            material.mainTexture = palette;
            material.SetTexture("_MetallicGlossMap", finish);
            material.EnableKeyword("_METALLICGLOSSMAP");
            material.SetFloat("_GlossMapScale", 1f);

            var footing = ReadMesh(input, Ground, "Ballista base");
            var turret = ReadMesh(input, Ground - frame.localPosition.y, "Ballista frame");
            Replace(weapon.transform, footing, material);
            Replace(frame, turret, material);
            var rack = weapon.AddComponent<BallistaRack>();
            rack.slots = new MeshFilter[7];
            rack.variants = new Mesh[14];
            var bow = Child(frame, "Bow", material);
            bow.transform.localPosition = Vector3.up * (2.34f + Ground - frame.localPosition.y);
            for (int slot = 0; slot < 4; slot++)
            {
                int i=slot==3 ? 6 : slot;
                var bolt = Child(i == 6 ? bow.transform : frame, i == 6 ? "Chamber" : "Reserve" + i, material);
                rack.slots[i] = bolt;
                foreach (var type in new[] { BoltKind.Wood, BoltKind.Iron })
                    rack.variants[2*i+(int)type-1] = ReadMesh(input, i == 6 ? -2.34f : Ground - frame.localPosition.y, bolt.name + type);
            }
            bow.sharedMesh = ReadMesh(input, -2.34f, "Bow");
            var cord = Child(bow.transform, "String", material);
            cord.sharedMesh = ReadMesh(input, -2.34f, "String");
            for(int i=3;i<6;i++) {
                rack.slots[i]=Child(frame,"Reserve"+i,material);
                for(int v=0;v<2;v++)rack.variants[2*i+v]=ReadMesh(input,Ground-frame.localPosition.y,"Left bolt");
            }
            // Only the native root participates in blueprint passes and Show(false).
            // Bake the pivot offsets once so the animator cannot move the ghost.
            var stages = plan.AddComponent<BallistaConstruction>();
            var upper = Combine(turret,frame.localPosition.y,bow.sharedMesh,Ground+2.34f,cord.sharedMesh,Ground+2.34f);
            stages.ghosts = new[]{Combine(footing,0,upper,0), upper,
                Combine(bow.sharedMesh,Ground+2.34f,cord.sharedMesh,Ground+2.34f)};
            stages.solids = new[]{footing,Combine(footing,0,turret,frame.localPosition.y)};
            stages.surface = material;
            plan.GetComponent<Brix.Game.Components.StateRenderer>().NormalMap=GhostNormals(stages.ghosts);
            Replace(plan.transform,stages.ghosts[0],null);
            Hide(ghost);
            Hide(plan.transform.Find("OperatorCube"));
            var trajectories=weapon.transform.Find("Trajectoires");
            if (trajectories) trajectories.gameObject.SetActive(false);
            var gizmos=frame.Find("Catapulte_Gizmos");
            if (gizmos) gizmos.gameObject.SetActive(false);
            weapon.AddComponent<BallistaAim>();
            weapon.AddComponent<BallistaFire>().cord = cord;
            weapon.AddComponent<BallistaNetwork>();
            // Keep the original firing transforms and network components.
            Hide(frame.Find("Catapulte_Bras/Catapulte_Weight"));
            Hide(frame.Find("Catapulte_Bras"));
            Hide(ghost.Find("CatapultArm"));
            // Combine and GhostNormals have finished reading the vertex buffers.
            // Keep the string and ammunition readable for animation and copies.
            foreach (var mesh in stages.ghosts) mesh.UploadMeshData(true);
            foreach (var mesh in stages.solids) mesh.UploadMeshData(true);
            turret.UploadMeshData(true);
            bow.sharedMesh.UploadMeshData(true);
        }
    }

    // StateRenderer samples a normal atlas to outline edges in its striped pass.
    // Ghost meshes are independent copies. Their UVs never affect finished wood or metal.
    static Texture2D GhostNormals(Mesh[] stages)
    {
        const int side=256;
        var pixels=new Color32[side*side];
        int offset=0;
        foreach(var mesh in stages){
            var points=mesh.vertices;
            var faces=mesh.triangles;
            var vertices=new Vector3[faces.Length];
            var uv=new Vector2[faces.Length];
            if(offset+faces.Length/3>pixels.Length || faces.Length>=65535)throw new InvalidDataException("Blueprint normal atlas");
            for(int i=0;i<faces.Length;i+=3,offset++){
                var a=points[faces[i]];
                var n=Vector3.Cross(points[faces[i+1]]-a,points[faces[i+2]]-a).normalized;
                pixels[offset]=new Color(.5f+.5f*n.x,.5f+.5f*n.y,.5f+.5f*n.z,1);
                var center=new Vector2(((offset%side)+.5f)/side,((offset/side)+.5f)/side);
                for(int j=i;j<i+3;j++){
                    vertices[j]=points[faces[j]];
                    faces[j]=j;
                    uv[j]=center;
                }
            }
            mesh.Clear();
            mesh.vertices=vertices;
            mesh.triangles=faces;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.uv=uv;
        }
        var atlas=new Texture2D(side,side,TextureFormat.RGBA32,false,true);
        atlas.filterMode=FilterMode.Point;
        atlas.SetPixels32(pixels);
        atlas.Apply(false,true);
        return atlas;
    }

    static Mesh Combine(Mesh a,float ay,Mesh b,float by,Mesh c=null,float cy=0)
    {
        var parts = new CombineInstance[c ? 3 : 2];
        parts[0].mesh=a; parts[0].transform=Matrix4x4.TRS(Vector3.up*ay, Quaternion.identity,Vector3.one);
        parts[1].mesh=b; parts[1].transform=Matrix4x4.TRS(Vector3.up*by, Quaternion.identity,Vector3.one);
        if(c) { parts[2].mesh=c; parts[2].transform=Matrix4x4.TRS(Vector3.up*cy,Quaternion.identity,Vector3.one); }
        var mesh = new Mesh();
        mesh.CombineMeshes(parts,true,true);
        return mesh;
    }

    static MeshFilter Child(Transform parent, string name, Material material)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        obj.layer = parent.gameObject.layer;
        obj.AddComponent<MeshRenderer>().sharedMaterial = material;
        return obj.AddComponent<MeshFilter>();
    }

    static void Hide(Transform t)
    {
        if (!t || !t.GetComponent<MeshFilter>()) return;
        t.GetComponent<MeshRenderer>().enabled = false;
        t.GetComponent<MeshFilter>().sharedMesh = null;
    }

    static void Replace(Transform t, Mesh mesh, Material material)
    {
        t.GetComponent<MeshFilter>().sharedMesh = mesh;
        if (material != null) t.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    static Mesh ReadMesh(BinaryReader input, float height, string name)
    {
        int count = input.ReadInt32();
        var faces = new int[input.ReadInt32()];
        var vertices = new Vector3[count];
        var uv = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            vertices[i] = new Vector3(input.ReadSingle(), input.ReadSingle() + height, input.ReadSingle());
            uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
        }
        for (int i = 0; i < faces.Length; i++) faces[i] = input.ReadUInt16();
        var mesh = new Mesh();
        mesh.name = name;
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = faces;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}

public sealed class BallistaConstruction : MonoBehaviour
{
    [HideInInspector] public Mesh[] ghosts, solids;
    [HideInInspector] public Material surface;
    MeshFilter shape;
    MeshRenderer visible;
    Brix.Game.Semantique.Recepteur stock;
    static readonly Brix.Game.AI.Ressource[] inputs = {
        new Brix.Game.AI.WoodBlock(), new Brix.Game.AI.PlankBlock(), new Brix.Game.AI.Iron(),
        new Brix.Game.AI.Cog(), new Brix.Game.AI.Rope()
    };

    void Start()
    {
        shape=GetComponent<MeshFilter>();
        visible=GetComponent<MeshRenderer>();

        stock=GetComponent<Brix.Game.Semantique.Recepteur>();
    }
    void LateUpdate()
    {
        if (!stock || !visible) return;
        int supplied=0, total=0;
        foreach(var resource in inputs) {
            supplied+=stock.ContentDescription.Value(resource);
            total+=stock.BaseCapacity.Value(resource);
        }
        int stage=total==0 ? 0 : supplied*3>=total*2 ? 2 : supplied*3>=total ? 1 : 0;
        if(shape.sharedMesh!=ghosts[stage]) shape.sharedMesh=ghosts[stage];
        if(stage>0) Graphics.DrawMesh(solids[stage-1],transform.localToWorldMatrix,surface,gameObject.layer);
    }
}
