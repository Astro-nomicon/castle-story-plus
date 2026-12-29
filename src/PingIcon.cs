using UnityEngine;
using UnityEngine.UI;

// Draw in HUD space so the point stays visible at any zoom. Only active
// markers animate. These graphics never take part in pointer picking.
public sealed class PingIcon:Graphic
{
    const int Steps=36;
    static readonly Vector2[] circle=Circle();
    static readonly Color32 Ink=new Color32(20,14,7,244);
    static readonly Color32 Gold=new Color32(255,209,23,255);
    internal bool small;
    internal float halfWidth;
    float time,opacity;
    public PingIcon(){useLegacyMeshGeneration=false;}

    static Vector2[] Circle()
    {
        var points=new Vector2[Steps+1];
        for(int i=0;i<Steps;i++){
            float a=2*Mathf.PI*i/Steps;
            points[i]=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
        }
        points[Steps]=points[0];
        return points;
    }

    internal void Draw(bool show,float age,float alpha)
    {
        if(gameObject.activeSelf!=show)gameObject.SetActive(show);
        if(!show)return;
        time=age;
        opacity=alpha;
        SetVerticesDirty();
    }

    void Vertex(VertexHelper mesh,float x,float y,Color32 tint)
    {
        tint.a=(byte)(tint.a*opacity);
        mesh.AddVert(new Vector3(x,y,0),tint,Vector2.zero);
    }
    void Quad(VertexHelper mesh,float x,float y,float a,float b,float height,Color32 tint)
    {
        int j=mesh.currentVertCount;
        Vertex(mesh,x-a,y,tint);
        Vertex(mesh,x-b,y+height,tint);
        Vertex(mesh,x+b,y+height,tint);
        Vertex(mesh,x+a,y,tint);
        mesh.AddTriangle(j,j+1,j+2);
        if(a>0)mesh.AddTriangle(j,j+2,j+3);
    }
    void Ring(VertexHelper mesh,float x,float y,float radius,float aspect,float width,Color32 tint)
    {
        int j=mesh.currentVertCount;
        for(int i=0;i<=Steps;i++){
            var n=circle[i];
            n.y*=aspect;
            Vertex(mesh,x+radius*n.x,y+radius*n.y,tint);
            Vertex(mesh,x+(radius-width)*n.x,y+(radius-width)*n.y,tint);
            if(i==0)continue;
            mesh.AddTriangle(j,j+1,j+2);
            if(width<radius)mesh.AddTriangle(j+1,j+3,j+2);
            j+=2;
        }
    }
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        float wave=Mathf.Repeat(time,1.1f)/1.1f;
        float r=small ? 5+12*wave : 10+28*wave;
        float aspect=small ? 1f : .52f;
        Ring(mesh,0,0,r+1,aspect,small?3:5,new Color32(16,10,5,(byte)(162*(1-wave))));
        Ring(mesh,0,0,r,aspect,small?1.8f:3,new Color32(255,226,76,(byte)(255*(1-wave))));
        Ring(mesh,0,0,5,aspect,5,Ink);
        Ring(mesh,0,0,3.5f,aspect,3.5f,Gold);
        if(small)return;
        float h=24+3*Mathf.Cos(time*5);
        Quad(mesh,0,h-19,0,11,15,Ink);
        Ring(mesh,0,h,13,1,13,Ink);
        Quad(mesh,0,h-16,0,9,13,Gold);
        Ring(mesh,0,h,11,1,11,Gold);
        Quad(mesh,0,h-2,1.3f,2.1f,9,Ink);
        Ring(mesh,0,h-5.5f,1.9f,1,1.9f,Ink);
        float w=Mathf.Max(4,halfWidth-6);
        Quad(mesh,0,41,w,w,20,Ink);
        Ring(mesh,-w,51,10,1,10,Ink);
        Ring(mesh,w,51,10,1,10,Ink);
    }
}
