using System;
using System.Collections.Generic;
using System.Reflection;
using Brix.Game.Components;
using UnityEngine;

// Test native Unity Mesh lifetime in an isolated menu. Keep the synthetic
// volume inactive so it never registers with a live world or network.
public sealed class BridgeCheck : MonoBehaviour {
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    Mesh released;
    int step;
    void Start(){Application.runInBackground=true;}
    void Update(){
        try {
            if(step++==0){Exercise();return;}
            if(released)throw new Exception("Runtime mesh was not destroyed");
            Debug.Log("[Cycle] PASS bridge");
        }catch(Exception e){Debug.Log("[Cycle] FAIL "+e);}
        enabled=false;
        Application.Quit();
    }
    void Exercise(){
        var host=new GameObject("Test bridge");
        host.SetActive(false);
        var filter=host.AddComponent<MeshFilter>();
        var collider=host.AddComponent<MeshCollider>();
        var bridge=host.AddComponent<MagicBridge>();
        var a=new GameObject("Start").transform;
        var b=new GameObject("End").transform;
        a.parent=b.parent=host.transform;
        var original=filter.sharedMesh=new Mesh();
        var t=typeof(MagicBridge);
        t.GetField("meshFilter",Fields).SetValue(bridge,filter);
        t.GetField("meshCollider",Fields).SetValue(bridge,collider);
        t.GetField("start",Fields).SetValue(bridge,a);
        t.GetField("end",Fields).SetValue(bridge,b);
        t.GetField("width",Fields).SetValue(bridge,2f);
        var update=t.GetMethod("UpdateMesh",Fields);
        var field=t.GetField("cspBridgeMesh",Fields);
        var unique=new HashSet<Mesh>();
        for(int i=0;i<1000;i++){
            int length=2+(i*17)%47;
            b.position=new Vector3(length,i%5,0);
            update.Invoke(bridge,null);
            var mesh=filter.sharedMesh;
            if(!mesh || mesh==original || collider.sharedMesh!=mesh || mesh.vertexCount!=4*length ||
               mesh.GetIndexCount(0)!=6*length || Mathf.Abs(mesh.bounds.size.x-length)>.001f)
                throw new Exception("Unexpected geometry at "+i);
            unique.Add(mesh);
        }
        Debug.Log("[Cycle] bridge updates 1000 unique "+unique.Count+" vertices "+filter.sharedMesh.vertexCount);
        if(field==null){
            if(unique.Count!=1000)throw new Exception("Unexpected baseline");
            foreach(var mesh in unique)Destroy(mesh);
        }else{
            if(unique.Count!=1 || (Mesh)field.GetValue(bridge)!=filter.sharedMesh)
                throw new Exception("Per-bridge mesh was not reused");
            // Inactive objects never receive Unity OnDestroy. Call the injected
            // release helper only, without invoking the uninitialized base volume.
            released=filter.sharedMesh;
            object[] arg={released};
            Type.GetType("StoryProbe, CastleStoryPlus",true).GetMethod("ReleaseBridgeMesh").Invoke(null,arg);
            if(arg[0]!=null || !original || original.vertexCount!=0)throw new Exception("Ownership");
        }
        Destroy(original);
        Destroy(host);
    }
}
