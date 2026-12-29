using System;
using System.IO;
using Brix.Engine.Environment;
using Brix.Legacy;
using UnityEngine;

// Menu-only test in an isolated player. Exercise both real batch builders
// and the PhysX collider using a synthetic mesh instead of a saved map.
public static class MatchProbe {
    public static void Boot() {
        if (!File.Exists("../match.lab") || !File.Exists("nature.flag")) return;
        try {
            var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var shape = new BuiltinMeshInfo(source.GetComponent<MeshFilter>().sharedMesh);
            source.SetActive(false);
            int errors = 0;
            foreach (var kind in new[]{"Crystal","Boulder","Tree","Plant"}) {
                var variants = new MeshModifiable[]{shape,shape};
                var pool = new NatureLodPooler(kind,Matrix4x4.identity,new[]{variants,variants});
                try {
                    for (int lod=0;lod<2;lod++) {
                        var mesh = pool.GetCombinedMesh(4,lod,4,0);
                        if (mesh != pool.GetCombinedMesh(4,lod,4,0)) throw new Exception("Cache miss");
                        errors += Check(mesh,lod==0 && (kind=="Crystal" || kind=="Boulder"));
                        var counts = new[]{1,2};
                        var mixed = pool.GetCombinedMesh(counts,lod,4);
                        if (mixed != pool.GetCombinedMesh(counts,lod,4)) throw new Exception("Mixed cache miss");
                        errors += Check(mixed,lod==0 && (kind=="Crystal" || kind=="Boulder"));
                    }
                } finally { pool.Destroy(); }
            }
            Debug.Log("[Nature] "+(errors==0 ? "PASS" : "FAIL errors="+errors));
        } catch (Exception ex) { Debug.LogError("[Nature] FAIL "+ex); }
        Application.Quit();
    }

    static int Check(Mesh mesh,bool physics) {
        if (!mesh || mesh.vertexCount==0) throw new Exception("Empty batch");
        bool hit = false;
        if (physics) {
            var go = new GameObject("Damaged resource");
            try {
                var collider = go.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                RaycastHit contact;
                hit = collider.Raycast(new Ray(Vector3.up*3f,Vector3.down),out contact,6f);
            } finally { UnityEngine.Object.Destroy(go); }
        }
        Debug.Log("[Nature] "+mesh.name+" readable="+mesh.isReadable+" colliderHit="+hit);
        return mesh.isReadable==physics && hit==physics ? 0 : 1;
    }
}
