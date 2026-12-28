param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$root=(New-Item -ItemType Directory -Path "$repo\build\enemies-$([Guid]::NewGuid())").FullName
Add-Type -Path "$repo\build\Mono.Cecil.dll"
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','MoonSharp.Interpreter'){
    Copy-Item "$Managed\$name.dll" $root
}
$s=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Smooth.Foundations.dll")
try {
    # Use synchronous IDisposable.Dispose() for the local probe without Unity's SmoothDisposer.
    $queue=$s.GetType('Smooth.Dispose.DisposalQueue')
    $cctor=$queue.Methods.Where({$_.Name -eq '.cctor'})[0]
    $il=$cctor.Body.GetILProcessor()
    while($cctor.Body.Instructions[-1].Offset -ge 30){$il.Remove($cctor.Body.Instructions[-1])}
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $enqueue=$queue.Methods.Where({$_.Name -eq 'Enqueue'})[0]
    $enqueue.Body.Instructions.Clear()
    $enqueue.Body.ExceptionHandlers.Clear()
    $il=$enqueue.Body.GetILProcessor()
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $dispose=$queue.Methods.Where({$_.Name -eq 'Dispose'})[0].Body.Instructions.Where({$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Dispose'})[0].Operand
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Callvirt,$dispose)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    foreach($ins in $s.GetTypes().Methods.Body.Instructions.Where({$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.Namespace -eq 'UnityEngine'})){
        $op=$ins.Operand
        if($op.DeclaringType.Name -eq 'Debug' -and $op.Parameters.Count -eq 1){$ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Pop; $ins.Operand=$null}
        if($op.Name -eq 'get_platform'){$ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldc_I4_2; $ins.Operand=$null}
    }
    $cctor=$s.GetType('Smooth.Slinq.Context.BacktrackDetector').Methods.Where({$_.Name -eq '.cctor'})[0]
    $cctor.Body.Instructions.Clear()
    $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $s.Write("$root\Smooth.Foundations.dll")
} finally {$s.Dispose()}

$gamefile='Assembly-CSharp-firstpass.dll'
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass','CastleStoryPlus','Smooth.Foundations' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:1685 "/out:$root\Enemies.exe" $refs "$PSScriptRoot\Enemies.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$root\Enemies.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$opts=[Mono.Cecil.ReaderParameters]::new()
$opts.AssemblyResolver=$resolver
function Set-ProbeCalls($module,$method,$bindings) {
    foreach($ins in $method.Body.Instructions){
        if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
        $stub=$bindings[$ins.Operand.Name]
        if(!$stub){continue}
        $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
        $ins.Operand=$module.ImportReference($probe.GetType('EnemyProbe').Methods.Where({$_.Name -eq $stub})[0])
    }
}
try {
    # Count the actual comparisons in the built mod. Keep the queue and
    # its original early exit / cleanup code intact.
    $plus=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\CastleStoryPlus.dll",$opts)
    try{
        $near=$plus.GetType('EnemySearch').Methods.Where({$_.Name -eq 'Nearer'})[0]
        Set-ProbeCalls $plus $near @{CompareTo='CompareRef'}
        $plus.Write("$root\CastleStoryPlus.dll")
    }finally{$plus.Dispose()}
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$gamefile",$opts)
        try{
            foreach($type in 'Brix.Game.Components.Behavior','LaborInstinct'){
                $cctor=$game.GetType($type).Methods.Where({$_.Name -eq '.cctor'})[0]
                $cctor.Body.Instructions.Clear()
                $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            }
            $fight=$game.GetType('LaborInstinct').Methods.Where({$_.Name -eq 'FightableEnemy' -and $_.Parameters.Count -eq 3})[0]
            Set-ProbeCalls $game $fight @{GetAggroDistance='Range';GetClosestEnemies='Original';Begin='After'
                FightableEnemy='CheckOne';op_Inequality='Different';op_Equality='Equal';get_time='Now'}
            $game.Write("$root\$gamefile")
        }finally{$game.Dispose()}
        & "$root\Enemies.exe" $kind
        if($LASTEXITCODE){throw "Enemy tests failed ($kind)"}
    }
}finally{$probe.Dispose();$resolver.Dispose()}
