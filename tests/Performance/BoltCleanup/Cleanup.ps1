# PowerShell 7. Run the actual cleanup methods without Unity or game assemblies.
$ErrorActionPreference='Stop'
$src=Get-Content -Raw -LiteralPath "$PSScriptRoot\..\..\..\src\BoltSupply.cs"
function Get-BoltCleanupCode([string]$from,[string]$to){
    $start=$src.IndexOf($from)
    if($start -lt 0){throw $from}
    $end=$src.IndexOf($to,$start)
    if($end -lt 0){throw $to}
    $src.Substring($start,$end-$start)
}
$release=Get-BoltCleanupCode '    void ReleaseManual()' '    public static Key CarryProp'
$disabled=Get-BoltCleanupCode '    void OnDisable()' '    public override void OnStartServer'
$held=Get-BoltCleanupCode '    static readonly Dictionary<Labor,BoltSupply> held' '    static BoltSupply HeldBy'
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using Key=System.Object;
using NetworkInstanceId=System.Int32;
public class BoltSupply {
    static class NetworkServer { public static bool active=true; }
    class Labor {}
    class Interaction {
        public bool isActiveAndEnabled=true;
        public int updates;
        public void UpdateCarrying(){updates++;}
        public static implicit operator bool(Interaction hands){return hands!=null;}
    }
    enum BoltKind { Empty }
    static readonly List<BoltSupply> sources=new List<BoltSupply>(),stocked=new List<BoltSupply>(),cleanup=new List<BoltSupply>();
    Labor collecting,sorting,courier;
    Interaction manualHands,display;
    bool manual,picked,isActiveAndEnabled,misplaced;
    object receiver;
    BoltKind kind,filter;
    int count,retry,reviewAt,changes;
    void Lock(){changes++;}
    void Changed(){changes++;}
    void Destroy(Interaction value){}
    void ClearShipments(){}
    void ResetPreview(){}
    $held
    $release
    $disabled
    static BoltSupply PickUp(){
        var s=new BoltSupply{manual=true,picked=true,courier=new Labor(),manualHands=new Interaction(),hauler=42};
        sources.Add(s); stocked.Add(s); cleanup.Add(s);
        held.Add(s.courier,s); cargo.Add(s.manualHands,new Key());
        return s;
    }
    public static void Check(){
        var first=PickUp(); var second=PickUp();
        var hands=first.manualHands; var other=second.manualHands;
        first.OnDisable();
        if(held.Count!=1 || held[second.courier]!=second || cargo.Count!=1 || !cargo.ContainsKey(other) ||
           hands.updates!=1 || first.changes!=0)throw new Exception("Active host released another courier");
        NetworkServer.active=false;
        second.isActiveAndEnabled=true;
        second.OnDisable();
        if(second.courier!=null || second.manualHands!=null || second.hauler!=0 || second.manual || second.picked ||
           second.collecting!=null || second.sorting!=null || second.receiver!=null || second.misplaced ||
           second.count!=0 || second.retry!=0 || second.reviewAt!=0 || second.filter!=0 || second.kind!=0 ||
           held.Count!=0 || cargo.Count!=0 || sources.Count!=0 || stocked.Count!=0 || cleanup.Count!=0 ||
           other.updates!=0 || second.changes!=0)throw new Exception("Manual pickup retained or notified after shutdown");
        cargo.Add(new Interaction(),new Key());
        var auto=new BoltSupply{picked=true,hauler=17};
        auto.OnDisable(); auto.OnDisable();
        if(cargo.Count!=0 || auto.hauler!=0)throw new Exception("Interrupted automatic delivery retained");
        var client=new BoltSupply{manual=true,picked=true,hauler=23};
        client.OnDisable();
        if(client.manual || client.picked || client.hauler!=0)throw new Exception("Stale client snapshot");
    }
}
"@
[BoltSupply]::Check()
'PASS BoltSupply cleanup on active host, stopped server, interrupted delivery and client'
