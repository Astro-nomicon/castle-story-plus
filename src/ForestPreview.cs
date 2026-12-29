using System.Collections.Generic;
using Brix.Engine;
using UnityEngine;
using UnityEngine.Rendering;

// No scene objects or colliders. Submit only during placement or selection.
public sealed class ForestPreview
{
    const int Sides=8;
    readonly Vector3[] spokes=new Vector3[Sides];
    readonly List<Vector3> vertices=new List<Vector3>();
    readonly List<Color32> colors=new List<Color32>();
    readonly List<int> indices=new List<int>();
    readonly List<Mesh> batches=new List<Mesh>();
    struct Marker { public XYZ position; public bool stump; }
    readonly List<Marker> markers=new List<Marker>();
    Material material;
    int count;

    public ForestPreview()
    {
        for(int i=0;i<Sides;i++){
            float angle=i*(2*Mathf.PI/Sides);
            spokes[i]=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
        }
    }

    void Triangle(int a,int b,int c){indices.Add(a);indices.Add(b);indices.Add(c);}

    void Ring(Vector3 center,float y,float radius,Color32 color,bool join=true)
    {
        int first=vertices.Count;
        center.y+=y;
        for(int i=0;i<Sides;i++){
            vertices.Add(center+spokes[i]*radius);
            colors.Add(color);
            if(!join)continue;
            int a=first+i,b=first+(i+1)%Sides;
            Triangle(a-Sides,a,b-Sides);
            Triangle(b-Sides,a,b);
        }
    }

    void Tree(Vector3 p,bool stump)
    {
        var rim=stump ? new Color32(255,182,32,220) : new Color32(78,255,215,155);
        var edge=stump ? new Color32(255,148,15,99) : new Color32(0,193,166,95);
        var light=stump ? new Color32(255,236,108,136) : new Color32(98,255,218,122);
        Ring(p,.15f,stump ? .95f : .65f,rim,false);
        Ring(p,.15f,stump ? .77f : .58f,rim);
        Ring(p,-.16f,.14f,edge,false);
        Ring(p,.62f,.10f,light);
        Ring(p,.52f,.82f,edge,false);
        Ring(p,1.13f,.37f,light);
        Ring(p,1.13f,.64f,edge);
        Ring(p,1.65f,.26f,light);
        Ring(p,1.65f,.46f,edge);
        int tip=vertices.Count;
        vertices.Add(p+Vector3.up*2.52f);
        colors.Add(light);
        for(int i=0;i<Sides;i++)Triangle(tip-Sides+i,tip,tip-Sides+(i+1)%Sides);
    }

    void Flush()
    {
        if(vertices.Count==0)return;
        if(count==batches.Count){
            var mesh=new Mesh{name="Plus forest preview",hideFlags=HideFlags.HideAndDontSave};
            mesh.MarkDynamic();
            batches.Add(mesh);
        }
        var batch=batches[count++];
        batch.Clear();
        batch.SetVertices(vertices);
        batch.SetColors(colors);
        batch.SetTriangles(indices,0);
        vertices.Clear();
        colors.Clear();
        indices.Clear();
    }

    public void Rebuild(List<XYZ> sites)
    {
        if(sites==null || sites.Count==0){count=0;markers.Clear();return;}
        if(!material){
            count=0;
            var shader=Shader.Find("Sprites/Default");
            if(!shader)return;
            material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
        }
        // The planner reuses its list across polls. Compare the actual cells
        // and stump colours before regenerating and uploading the same mesh.
        bool dirty=count==0 || markers.Count!=sites.Count;
        if(dirty)markers.Clear();
        for(int i=0;i<sites.Count;i++){
            XYZ p=sites[i];
            bool stump=ForestTree.IsStump(p);
            if(i==markers.Count)markers.Add(new Marker{position=p,stump=stump});
            else if(markers[i].position!=p || markers[i].stump!=stump){
                markers[i]=new Marker{position=p,stump=stump};
                dirty=true;
            }
        }
        if(!dirty)return;
        count=0;
        foreach(var marker in markers){
            // Unity 5.6 supports only 16-bit mesh indices.
            if(vertices.Count+9*Sides+1>65535)Flush();
            Tree(marker.position.ToVector3(),marker.stump);
        }
        Flush();
    }

    public void Draw()
    {
        if(count==0 || !material)return;
        var camera=StoryProbe.MainCamera();
        if(!camera)return;
        for(int i=0;i<count;i++)
            Graphics.DrawMesh(batches[i],Matrix4x4.identity,material,0,camera,0,null,ShadowCastingMode.Off,false);
    }

    public void Dispose()
    {
        count=0;
        markers.Clear();
        foreach(var mesh in batches)if(mesh)Object.Destroy(mesh);
        batches.Clear();
        if(material)Object.Destroy(material);
        material=null;
    }
}
