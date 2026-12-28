using System;
using System.Collections.Generic;
using Brix.Game.Components;
using UnityEngine;

public static class FogVision {
    // Keep the renderer's public array and iteration order. Only excess sources
    // need temporary storage. Neither scratch array retains scene objects.
    public static int Populate(HashSet<LocalFactionVision> sources, Vector4[] output,
        int[] counts, float fadeMax, ref Vector4[] excess, ref byte[] bands) {
        if (LocalFactionVision.AllVisible) return 0;
        int limit = output.Length, n = 0;
        foreach (var source in sources) {
            if (source == null) continue;
            int range = source.LineOfSightRange;
            if (range <= 0) continue;
            Vector4 point = source.transform.position;
            point.w = range;
            if (n < limit) output[n] = point;
            else {
                int index = n - limit;
                if (excess == null) excess = new Vector4[limit];
                else if (index == excess.Length) Array.Resize(ref excess, index * 2);
                excess[index] = point;
            }
            ++n;
        }
        if (n <= limit) return n;

        if (bands == null || bands.Length < n) bands = new byte[limit + excess.Length];
        Vector3 camera = Camera.main.transform.position;
        Array.Clear(counts, 0, counts.Length);
        for (int i = 0; i < n; ++i) {
            Vector4 point = i < limit ? output[i] : excess[i - limit];
            // Same rounding and far band as the game, including the radius.
            float d = (camera - (Vector3)point).magnitude - point.w;
            if (d >= fadeMax) d = fadeMax + 0.01f;
            int band = Mathf.FloorToInt(Mathf.Max(d, 0f) * 20f / fadeMax);
            bands[i] = (byte)band;
            ++counts[band];
        }
        int left = limit, cut = 0;
        while (counts[cut] <= left) left -= counts[cut++];

        // Take all nearer bands and the first 'left' entries of the cutoff
        // band, in source order. Writes never overtake the current read.
        int written = 0;
        for (int i = 0; i < n && written < limit; ++i) {
            int band = bands[i];
            if (band > cut || (band == cut && left-- <= 0)) continue;
            if (written != i) output[written] = i < limit ? output[i] : excess[i - limit];
            ++written;
        }
        return written;
    }
}
