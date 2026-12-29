using System.Collections.Generic;
using Brix.Engine;
using UnityEngine;
using UnityEngine.Rendering;

// The first four stages are visual only. Keep the soil, stems and leaves in the same
// opaque, lit mesh. An edit only invalidates the 16 x 16 area containing it.
public sealed class ForestSeedlings : System.IDisposable
{
    sealed class Patch
    {
        public readonly Dictionary<XYZ,int> plants=new Dictionary<XYZ,int>();
        public readonly List<Mesh> meshes=new List<Mesh>();
        public bool dirty;
        public void Trim(int keep)
        {
            for(int i=meshes.Count-1;i>=keep;i--){
                if(meshes[i])Object.Destroy(meshes[i]);
                meshes.RemoveAt(i);
            }
        }
    }

    readonly Dictionary<int,Patch> patches=new Dictionary<int,Patch>();
    readonly List<Vector3> vertices=new List<Vector3>();
    readonly List<Vector2> uv=new List<Vector2>();
    readonly List<int> indices=new List<int>();
    Texture2D palette;
    Material material;

    static int Key(XYZ root){return ((root.x>>4)<<16)|(root.z>>4);}
    public void Set(XYZ root,int stage)
    {
        if(stage<0 || stage>3){Remove(root);return;}
        int key=Key(root),previous;
        Patch patch;
        if(!patches.TryGetValue(key,out patch))patches.Add(key,patch=new Patch());
        if(patch.plants.TryGetValue(root,out previous) && previous==stage)return;
        patch.plants[root]=stage;
        patch.dirty=true;
    }
    public void Remove(XYZ root)
    {
        int key=Key(root);
        Patch patch;
        if(!patches.TryGetValue(key,out patch) || !patch.plants.Remove(root))return;
        if(patch.plants.Count==0){
            patch.Trim(0);
            patches.Remove(key);
        }else patch.dirty=true;
    }

    // The fir swatches have a small overlapping needle pattern. One atlas
    // for the whole map keeps the foliage in the same draw as the soil.
    const int Bark=0, Soil=1, Seed=4, Shade=8, Fir=9, Shoot=13;
    const int Tile=48;
    static Color32[] Paint(Color32[] shades)
    {
        var pixels=new Color32[Tile*Tile*shades.Length];
        uint state=716531;
        for(int i=0;i<shades.Length;i++){
            int start=i*Tile*Tile;
            for(int j=0;j<Tile*Tile;j++)pixels[start+j]=shades[i];
            if(i<Fir || i>=Shoot)continue;
            for(int y=1;y<Tile+8;y+=4)
                for(int x=0;x<Tile;x+=3){
                    state=unchecked(state*1664525u+1013904223u);
                    int height=5+(int)(state&7),offset=(int)((state>>8)%3);
                    float tint=.65f+((state>>12)&31)*.021f;
                    var shade=shades[i];
                    for(int j=0;j<height && y-j>=0;j++){
                        if(y-j>=Tile)continue;
                        int w=j>height-3?1:3;
                        for(int k=0;k<w;k++){
                            float light=tint*(k==0?.86f:1f);
                            int column=(x+offset+j/5+k)%Tile;
                            pixels[start+(y-j)*Tile+column]=new Color32(
                                (byte)(shade.r*light),(byte)(shade.g*light),(byte)(shade.b*light),255);
                        }
                    }
                }
        }
        return pixels;
    }

    bool PrepareMaterial()
    {
        if(material)return true;
        var shader=Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Standard");
        if(!shader)return false;
        palette=new Texture2D(Tile,16*Tile,TextureFormat.RGBA32,false){
            name="Plus sapling palette",hideFlags=HideFlags.HideAndDontSave,
            filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
        };
        palette.SetPixels32(Paint(new[]{
            new Color32(68,39,17,255), new Color32(70,43,22,255),
            new Color32(81,50,24,255), new Color32(91,58,29,255),
            new Color32(118,62,18,255),new Color32(147,81,20,255),
            new Color32(177,111,27,255),new Color32(195,145,67,255),
            new Color32(7,51,19,255),  new Color32(11,92,31,255),
            new Color32(16,103,34,255),new Color32(18,115,38,255),
            new Color32(20,128,40,255),new Color32(47,113,22,255),
            new Color32(76,136,20,255),new Color32(96,151,28,255)
        }));
        palette.Apply(false,true);
        material=new Material(shader){
            name="Plus saplings",hideFlags=HideFlags.HideAndDontSave,mainTexture=palette
        };
        if(material.HasProperty("_Glossiness"))material.SetFloat("_Glossiness",.06f);
        return true;
    }

    void Face(int color,Vector3 a,Vector3 b,Vector3 c)
    {
        int first=vertices.Count;
        var texel=new Vector2(.5f,(color+.5f)/16);
        vertices.Add(a);vertices.Add(b);vertices.Add(c);
        uv.Add(texel);uv.Add(texel);uv.Add(texel);
        indices.Add(first);indices.Add(first+1);indices.Add(first+2);
    }
    void Quad(int color,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
    {
        int first=vertices.Count;
        Face(color,a,b,c);
        vertices.Add(d);uv.Add(uv[first]);
        indices.Add(first);indices.Add(first+2);indices.Add(first+3);
    }
    static Vector3 Ray(float angle){return new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));}

    // Keep the perimeter inside this terrain cell and bury it on the downhill
    // side too. The seed and stem stay upright even on a sloping surface.
    static Vector3 Rim(Vector3 ground,int levels,Vector3 direction)
    {
        var offset=direction*.49f;
        // A straight edge can cross the diagonal of a saddle-shaped tile.
        // Leave enough depth between the samples as well as at the ends.
        offset.y=Voxel.ComputeSurfaceHeightFromNiveaux(levels,offset.x,offset.z)-.20f;
        return ground+offset;
    }

    void Mound(Vector3 p,Vector3 ground,int levels,float yaw,bool seed)
    {
        var up=Vector3.up;
        var first=Rim(ground,levels,Ray(yaw));
        var edge=first;
        for(int i=0;i<12;i++){
            var a=Ray(yaw+i*Mathf.PI/6);
            var b=Ray(yaw+(i+1)*Mathf.PI/6);
            var lipA=p+a*(.31f+.03f*((i*5)%4))+up*(.07f+.012f*(i%3));
            var lipB=p+b*(.31f+.03f*(((i+1)*5)%4))+up*(.07f+.012f*((i+1)%3));
            var next=i==11 ? first : Rim(ground,levels,b);
            Quad(Soil+(i&1),edge,lipA,lipB,next);
            edge=next;
            Face(Soil+1+(i%3==0?1:0),lipA,p+up*.175f,lipB);
            if(!seed)continue;
            var shoulder=p+up*.35f;
            var rimA=shoulder+a*.175f;
            var rimB=shoulder+b*.175f;
            Quad(Seed+(i&1),p+up*.15f+a*.12f,rimA,rimB,p+up*.15f+b*.12f);
            var crown=p+up*.495f+Ray(yaw)*.05f;
            var capA=crown+a*.112f;
            var capB=crown+b*.112f;
            Quad(Seed+(i%4==0?3:2),rimA,capA,capB,rimB);
            Face(Seed+3,capA,crown+up*.057f+Ray(yaw)*.044f,capB);
        }
    }

    void Stem(Vector3 p,float yaw,float radius,float height,bool green)
    {
        var foot=p-Vector3.up*.12f;
        var top=p+Vector3.up*height;
        for(int i=0;i<5;i++){
            var a=Ray(yaw+i*2*Mathf.PI/5)*radius;
            var b=Ray(yaw+(i+1)*2*Mathf.PI/5)*radius;
            Quad((green?Shoot:Bark)+(i&1),foot+a,top+a*.67f,top+b*.67f,foot+b);
        }
    }

    // Each cotyledon folds along a central ridge, with a darker underside.
    void Leaf(Vector3 origin,float angle,float length,float width,float rise,int color)
    {
        var dir=Ray(angle);
        var side=new Vector3(-dir.z,0,dir.x)*width;
        var tip=origin+dir*length+Vector3.up*rise;
        var middle=origin+dir*(length*.49f)+Vector3.up*(rise*.64f);
        var ridge=middle+Vector3.up*(width*.45f);
        Quad(color,ridge,tip,middle-side,origin);
        Quad(color+1,ridge,origin,middle+side,tip);
        Quad(color-1,origin,middle-side,tip,middle+side);
    }

    void Bough(int color,Vector3 edge,Vector3 high,Vector3 fold,Vector3 low,bool reverse)
    {
        int first=uv.Count;
        if(reverse)Quad(color,edge,low,fold,high);
        else Quad(color,edge,high,fold,low);
        uv[first]=new Vector2(.04f,(color+.22f)/16);
        uv[first+1]=new Vector2(.52f,(color+(reverse?.04f:.96f))/16);
        uv[first+2]=new Vector2(.84f,(color+.49f)/16);
        uv[first+3]=new Vector2(.52f,(color+(reverse?.96f:.04f))/16);
    }

    // Overlap staggered whorls. The notches between boughs and the dark
    // lower faces keep the tiers readable from the normal gameplay camera.
    void Whorl(Vector3 p,float yaw,int count,float radius,float baseY,float height,int color)
    {
        var axis=p+Vector3.up*baseY;
        var apex=axis+Vector3.up*height;
        var notch=axis+Vector3.up*(height*.11f);
        float step=2*Mathf.PI/count;
        for(int i=0;i<count;i++){
            var a=notch+Ray(yaw+i*step)*(radius*.85f);
            var b=notch+Ray(yaw+(i+1)*step)*(radius*.85f);
            var outwards=Ray(yaw+(i+.5f)*step)*radius;
            var tip=axis+outwards*((i&1)==0?1:.93f)+Vector3.up*(height*.035f*(i%3));
            var fold=axis+outwards*.61f+Vector3.up*(height*.49f);
            Bough(color,a,apex,fold,tip,false);
            Bough(color+1,b,apex,fold,tip,true);
            Quad(Shade,axis,a,tip,b);
        }
    }

    void Plant(XYZ root,int stage)
    {
        // Uprooting can remove the crust. Read the actual supporting voxel
        // only when rebuilding this patch, without changing the saved root.
        var soil=root;
        if(!Voxel.IsTerrain(soil)){
            soil-=XYZ.up;
            if(!Voxel.IsTerrain(soil))return;
        }
        int levels=Voxel.GetNiveaux(soil);
        var ground=soil.ToVector3();
        var p=ground+Vector3.up*(Voxel.ComputeSurfaceHeightFromNiveaux(levels,0,0)-.055f);
        uint hash=unchecked((uint)root.x*73856093u ^ (uint)root.z*19349663u);
        float yaw=(hash&255)*(Mathf.PI/128);
        if(stage<2)Mound(p,ground,levels,yaw,stage==0);
        if(stage==0)return;
        if(stage==1){
            Stem(p,yaw,.055f,.62f,true);
            var bud=p+Vector3.up*.59f;
            Leaf(bud,yaw,.49f,.165f,.24f,Shoot);
            Leaf(bud,yaw+Mathf.PI,.43f,.15f,.31f,Shoot);
            Leaf(bud,yaw+1.5f,.32f,.11f,.36f,Shoot+1);
            Leaf(bud,yaw-1.6f,.28f,.10f,.40f,Shoot+1);
            return;
        }
        float scale=.96f+((hash>>8)&15)*.005f;
        Stem(p,yaw,stage==2?.082f:.115f,1.3f,false);
        if(stage==2){
            Whorl(p,yaw,10,.62f,.20f,1.27f,Fir);
            Whorl(p,yaw+.48f,8,.45f,.77f,1.22f*scale,Fir+2);
        }else{
            Whorl(p,yaw,12,.99f,.14f,1.85f,Fir);
            Whorl(p,yaw+.36f,10,.81f,.94f,1.63f,Fir+1);
            Whorl(p,yaw+.79f,9,.58f,1.68f,1.66f*scale,Fir+2);
        }
    }

    void Flush(Patch patch,int index)
    {
        if(index==patch.meshes.Count){
            var page=new Mesh{name="Plus forest seedlings",hideFlags=HideFlags.HideAndDontSave};
            page.MarkDynamic();
            patch.meshes.Add(page);
        }
        var mesh=patch.meshes[index];
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetUVs(0,uv);
        mesh.SetTriangles(indices,0);
        mesh.RecalculateNormals();
        vertices.Clear();uv.Clear();indices.Clear();
    }
    void Rebuild(Patch patch)
    {
        int count=0;
        foreach(var plant in patch.plants){
            // Unity 5.6 indices are 16-bit. The largest sapling has 392 vertices.
            if(vertices.Count+392>65535)Flush(patch,count++);
            Plant(plant.Key,plant.Value);
        }
        Flush(patch,count++);
        patch.Trim(count);
        patch.dirty=false;
    }

    public void Draw()
    {
        if(patches.Count==0)return;
        var camera=StoryProbe.MainCamera();
        if(!camera || !PrepareMaterial())return;
        foreach(var patch in patches.Values){
            if(patch.dirty)Rebuild(patch);
            foreach(var mesh in patch.meshes)
                Graphics.DrawMesh(mesh,Matrix4x4.identity,material,0,camera,0,null,ShadowCastingMode.On,true);
        }
    }
    public void Dispose()
    {
        foreach(var patch in patches.Values)patch.Trim(0);
        patches.Clear();
        if(material)Object.Destroy(material);
        if(palette)Object.Destroy(palette);
        material=null;
        palette=null;
    }
}
