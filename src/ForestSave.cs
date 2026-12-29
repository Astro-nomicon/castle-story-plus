using System;
using System.IO;
using Brix.Engine;
using Brix.Game;
using Brix.Legacy;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class ForestGrowth
{
    const byte SaveVersion=1;
    // Version 1 (1.4.3) stores six units per stage. Preserve progress in
    // both directions, including fractional and temporarily blocked stages.
    const double SaveUnitsPerHour=6d/HoursPerStage;
    const int Header=5, Row=13, MaxSites=1024*1024;
    internal static bool ValidKey(int key)
    {
        var p=XYZ.FromScalaire(key);
        const int limit=Brix.Engine.Abstract.Voxel.PG;
        return p.ToScalaire()==key && p.x>=2 && p.z>=2 && p.y>=2 &&
            p.x<=limit-2 && p.z<=limit-2 && p.y<=limit-11;
    }

    // Called alongside the native tree snapshot, not by a serializer thread.
    // Keep an immutable string on the existing day/night component. No new
    // save file, network identity, or dependency on a worker or order.
    public static string Capture()
    {
        var map=current;
        if(!NetworkServer.active || !map || !ReferenceEquals(map.owner,TreeRegistry.Instance) ||
           map.growing.Count==0)return null;
        using(var stream=new MemoryStream(Header+map.growing.Count*Row))
        using(var writer=new BinaryWriter(stream)){
            writer.Write(SaveVersion);
            writer.Write(map.clock.Phase);
            foreach(var pair in map.growing){
                var plant=pair.Value;
                if(plant.tree==null ? !ForestTree.SeedIntact(pair.Key) : !plant.tree.Intact)continue;
                double age=double.IsNaN(plant.born) ? 0 : map.hours-plant.born;
                writer.Write(pair.Key.ToScalaire());
                writer.Write((byte)plant.stage);
                // A blocked stem can be overdue even at full age.
                writer.Write(Math.Min(Mature*HoursPerStage,age)*SaveUnitsPerHour);
            }
            if(stream.Length==Header)return null;
            return Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length);
        }
    }

    public static void Restore(Journee sky,string payload)
    {
        if(!NetworkServer.active || !ReferenceEquals(Journee.instance,sky) ||
           string.IsNullOrEmpty(payload) || !TreeRegistry.Instance)return;
        if(payload.Length>((Header+MaxSites*Row+2)/3)*4)return;
        byte[] bytes;
        try{bytes=Convert.FromBase64String(payload);}
        catch(FormatException){Debug.LogWarning("[Plus] Invalid forest save");return;}
        if(bytes.Length<=Header || (bytes.Length-Header)%Row!=0 || bytes[0]!=SaveVersion)return;
        using(var reader=new BinaryReader(new MemoryStream(bytes))){
            reader.ReadByte();
            float phase=reader.ReadSingle();
            if(phase!=-1 && !(phase>=0 && phase<=24))return;
            var map=ForMap();
            if(!map || map.growing.Count!=0 || map.loading)return;
            while(reader.BaseStream.Position<bytes.Length){
                int key=reader.ReadInt32();
                int stage=reader.ReadByte();
                double age=reader.ReadDouble()/SaveUnitsPerHour;
                if(!ValidKey(key) || stage>=Mature || !(age>=stage*HoursPerStage &&
                   age<=Mature*HoursPerStage) || (stage<NativeStage-1 && age>=(stage+1)*HoursPerStage))continue;
                var p=XYZ.FromScalaire(key);
                if(map.growing.ContainsKey(p))continue;
                var plant=new Plant{stage=stage,born=map.hours-age};
                if(stage<NativeStage){
                    if(!ForestTree.SeedIntact(p))continue;
                    map.seedlings.Set(p,stage);
                }else{
                    plant.tree=ForestTree.Adopt(p,NativeSize(stage));
                    if(plant.tree==null)continue;
                }
                map.growing.Add(p,plant);
                map.sync.Change(p,stage);
            }
            if(map.growing.Count==0)return;
            map.clock.Resume(phase);
            map.loading=true;
            map.nextChange=0;
            // Install protection at LevelLoaded but do not age trees while
            // the host waits for pathfinding or multiplayer peers.
            GameSignals.LateConnectOnce(GameSignals.LevelReady,map.ResumeGrowth,null);
        }
    }
    void ResumeGrowth(){loading=false;}
}
