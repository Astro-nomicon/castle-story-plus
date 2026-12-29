param([string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
# Use the runtime helper verbatim with deterministic clocks and no Unity player.
$runtime=Get-Content "$repo\src\PlusSettings.cs" -Raw
$helper=[regex]::Match($runtime,'(?ms)^public static class HostProjectileLog \{.*?^\}').Value
if(!$helper){throw 'Missing HostProjectileLog'}
Add-Type -TypeDefinition (@'
namespace ProjectileLogTest {
static class NetworkServer { public static bool active; }
static class Time { public static float realtimeSinceStartup; }
static class Debug {
    public static int calls;
    public static string last;
    public static void LogWarning(string s){calls++;last=s;}
}
public static class Check {
    public static void Run(){
        var host=new object();
        if(!HostProjectileLog.Allow(host,1))throw new System.Exception("Not hosting");
        NetworkServer.active=true;
        if(!HostProjectileLog.Allow(host,2))throw new System.Exception("First native warning");
        Time.realtimeSinceStartup=9.99f;
        for(uint i=0;i<42000;i++){
            if(HostProjectileLog.Allow(host,i))throw new System.Exception("Repeat");
            if(!HostProjectileLog.Allow(null,i))throw new System.Exception("Remote warning");
        }
        if(Debug.calls!=0)throw new System.Exception("Early summary");
        Time.realtimeSinceStartup=10f;
        if(HostProjectileLog.Allow(host,4000000000U) || Debug.calls!=1 ||
           !Debug.last.EndsWith("repeats=42001 last netId=4000000000"))throw new System.Exception("Summary");
        Time.realtimeSinceStartup=19.99f;
        if(HostProjectileLog.Allow(host,3) || Debug.calls!=1)throw new System.Exception("Rate limit");
        Time.realtimeSinceStartup=20f;
        if(HostProjectileLog.Allow(host,4) || Debug.calls!=2 ||
           !Debug.last.EndsWith("repeats=2 last netId=4"))throw new System.Exception("Counter reset");
        if(!HostProjectileLog.Allow(new object(),5))throw new System.Exception("Reconnected");
    }
}
'@ + $helper + '}')
[ProjectileLogTest.Check]::Run()
'PASS host warning, 42000 repeats, remote warnings, 10 s summaries and reconnect'
if(!$Managed){return}
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$game=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $Managed 'Assembly-CSharp-firstpass.dll'))
$net=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $Managed 'UnityEngine.Networking.dll'))
try{
    $t=$game.GetType('Brix.Game.AI.KinematicProjectile')
    $code=($t.Methods|Where-Object Name -eq '.cctor').Body.Instructions
    $stored=$code|Where-Object {$_.OpCode.Name -eq 'stsfld' -and $_.Operand.Name -eq 'kEventEventHitTarget'}
    $c=$net.GetType('UnityEngine.Networking.ClientScene')
    $il=($c.Methods|Where-Object Name -eq 'OnSyncEventMessage').Body.Instructions
    $call=$il|Where-Object {$_.OpCode.Name -eq 'call' -and $_.Operand.DeclaringType.Name -eq 'HostProjectileLog'}
    $i=$il.IndexOf($call)
    if($i -lt 13 -or $call.Operand.Name -ne 'Allow' -or
       ($il[($i-12)..($i+2)].OpCode.Name -join ' ') -ne
       'callvirt ret call brfalse.s ldloc.0 ldc.i4 bne.un.s ldarg.0 ldfld isinst ldloca.s call call brfalse.s ldstr' -or
       $il[$i-12].Operand.Name -ne 'HandleSyncEvent' -or $il[$i-10].Operand.Name -ne 'get_logWarn' -or
       $il[$i-7].Operand -ne $stored.Previous.Operand -or $il[$i-6].Operand -ne $il[$i+2] -or
       $il[$i-4].Operand.Name -ne 'conn' -or $il[$i-3].Operand.Name -ne 'ULocalConnectionToServer' -or
       $il[$i-2].Operand.Index -ne 1 -or $il[$i-1].Operand.Name -ne 'get_Value' -or
       $il[$i+1].Operand -ne $il[$i-9].Operand -or $il[$i+1].Operand.OpCode.Name -ne 'ret' -or
       $il[$i+2].Operand -ne 'Did not find target for SyncEvent message for '){throw 'Unexpected SyncEvent hook'}
    'PASS only missing local projectile warnings after HandleSyncEvent and the log level check'
}finally{$net.Dispose();$game.Dispose()}
