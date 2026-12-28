using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Brix.Game.Components;
using UnityEngine;

public static class FogProbe {
    class Identity : IEqualityComparer<LocalFactionVision> {
        public bool Equals(LocalFactionVision a, LocalFactionVision b) { return ReferenceEquals(a,b); }
        public int GetHashCode(LocalFactionVision a) { return RuntimeHelpers.GetHashCode(a); }
    }
    static readonly Identity identity = new Identity();
    static readonly HashSet<LocalFactionVision> sources = new HashSet<LocalFactionVision>(identity);
    static readonly Dictionary<LocalFactionVision,Vector3> positions = new Dictionary<LocalFactionVision,Vector3>(identity);
    static readonly LocalFactionVision[] units = new LocalFactionVision[1025];
    static readonly Vector4[] output = new Vector4[128];
    static readonly Type type = typeof(FogOfWarRenderer);
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly MethodInfo update = type.GetMethod("UpdateVisionArray", Flags);
    static object fog, current;
    static Vector3 camera;
    static int reads, distances, cameraReads, frames;
    static bool patched;
    static BinaryWriter data;

    public static bool Missing(object a, object b) { return ReferenceEquals(a,b) || ReferenceEquals(a,units[1024]); }
    public static Camera MainCamera() { ++cameraReads; return null; }
    public static Transform TransformOf(object source) { current = source; return null; }
    public static Vector3 Position(object unused) {
        if (current == null) return camera;
        ++reads;
        return positions[(LocalFactionVision)current];
    }
    public static float Distance(ref Vector3 offset) { ++distances; return offset.magnitude; }
    static void Set(string name, object value) { type.GetField(name, Flags).SetValue(fog,value); }
    static void Frame(int n, bool report) {
        int valid = 0;
        sources.Clear();
        sources.Add(null);
        sources.Add(units[1024]); // Unity object destroyed before this update
        for (int i = 0; i < n; ++i) {
            sources.Add(units[i]);
            if (units[i].LineOfSightRange > 0 && !LocalFactionVision.AllVisible) ++valid;
        }
        reads = distances = cameraReads = 0;
        update.Invoke(fog,null);
        int count = (int)type.GetField("currentVisionCount",Flags).GetValue(fog);
        if (count != Math.Min(valid,128)) throw new Exception("Invalid count at frame " + frames);
        if (patched && (reads != valid || distances != (valid > 128 ? valid : 0) ||
            cameraReads != (valid > 128 ? 1 : 0))) throw new Exception("Redundant operations at frame " + frames);
        if (!ReferenceEquals(output,type.GetField("_visionArray",Flags).GetValue(fog))) throw new Exception("Lost minimap array");
        data.Write(count);
        foreach (var v in output) {
            data.Write(v.x); data.Write(v.y); data.Write(v.z); data.Write(v.w);
        }
        if (report) Console.WriteLine("{0}: {1} sources, {2} position reads, {3} distances",patched?"Plus":"Game",valid,reads,distances);
        ++frames;
    }
    static int Main(string[] args) {
        try {
            patched = args[0] == "patched";
            fog = FormatterServices.GetUninitializedObject(type);
            Set("_allVisions",sources);
            Set("_visionArray",output);
            Set("_distanceClasses",new int[21]);
            Set("cameraFadeoutDistanceMax",200f);
            for (int i = 0; i < units.Length; ++i) {
                var u = (LocalFactionVision)FormatterServices.GetUninitializedObject(typeof(LocalFactionVision));
                units[i] = u;
                u.LineOfSightRange = 7;
                positions[u] = new Vector3(206-i,0,0);
            }
            using (data = new BinaryWriter(File.Create(args[1]))) {
                foreach (int n in new[]{0,1,100,127,128,129,200,257,513,1024,23,0}) Frame(n,n==100 || n==200);
                for (int i = 0; i < 200; ++i) positions[units[i]] = new Vector3(42f,i*0.001f,0f);
                Frame(200,false); // partial band with 200 ties
                units[11].LineOfSightRange = 0;
                Frame(129,false);
                units[12].LineOfSightRange = -10;
                Frame(129,false);
                var rng = new System.Random(1905);
                for (int frame = 0; frame < 360; ++frame) {
                    LocalFactionVision.AllVisible = frame % 17 == 0;
                    camera = new Vector3(rng.Next(-30,30),rng.Next(0,30),rng.Next(-30,30));
                    float fade = frame % 2 == 0 ? 200f : 71.75f;
                    Set("cameraFadeoutDistanceMax",fade);
                    int n = rng.Next(1,1025);
                    for (int i = 0; i < n; ++i) {
                        var u = units[i];
                        u.LineOfSightRange = rng.Next(-2,33);
                        float edge = (i%21) * fade / 20f + u.LineOfSightRange + (i%5-2)*0.00001f;
                        positions[u] = i%2==0 ? camera + new Vector3(edge,0,0)
                            : new Vector3(rng.Next(-145,145),rng.Next(0,90),rng.Next(-145,145));
                    }
                    Frame(n,false);
                    camera.x += 50f;
                    Frame(n,false);
                }
            }
            Console.WriteLine("{0}: {1} updates",args[0],frames);
            return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
