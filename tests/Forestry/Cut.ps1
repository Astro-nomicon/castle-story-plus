param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise CspStrike, pool reset and the stump guards from the patched game.
# Only the outside world (orders, network, block spawning) is substituted.
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot\..\..\build").Path
Add-Type -Path "$build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$build\forest-cut\$([Guid]::NewGuid())").FullName
$libs='UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'
foreach($name in $libs){Copy-Item "$Managed\$name.dll" $test}
$refs=($libs+'Assembly-CSharp-firstpass'+'CastleStoryPlus')|ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\CutProbe.exe" $refs "$PSScriptRoot\Cut.cs"
if($LASTEXITCODE){throw 'Compile cut probe'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\CutProbe.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll",$reader)
$runtime=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\CastleStoryPlus.dll",$reader)
$core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Brix.Core.dll",$reader)
function Get-ProbeCall($module,$name){
    $module.ImportReference($probe.GetType('CutProbe').Methods.Where({$_.Name -eq $name})[0])
}
try{
    # A wider physics query for stacked timber must never bypass the
    # per-item filter and turn a planting order into a general cleanup.
    $cleanup=$game.GetType('Brix.Game.AI.CleanUpGoalProvider')
    $search=$cleanup.Methods.Where({$_.Name -eq 'RefreshCleanupGoals'})[0].Body.Instructions
    $filter=$cleanup.Methods.Where({$_.Name -like '<Initialize>*' -and $_.HasBody}).Body.Instructions
    if(@($search -match 'ForestOrders::CleanupRadius\(').Count -ne 1 -or
       @($filter -match 'ForestOrders::Cleanup\(').Count -ne 1){throw 'Missing log filter or radius check'}
    # Planting can return an empty but valid pooled set. Only a null result
    # must fall through to the native registry scan and young-tree filter.
    $refresh=$game.GetType('Brix.Game.AI.TreeGoalProvider').Methods.Where({$_.Name -eq 'Refresh'})[0].Body.Instructions
    $calls=$refresh.Where({$_.Operand -is [Mono.Cecil.MethodReference]})
    $expected='Plan,GetRegisteredTreesAroundBalise,ToPooledHashSet,Filter,RemoveOutdatedGoals,AddNewGoals,Dispose,get_time'
    if(($calls.Operand.Name -join ',') -ne $expected){throw 'Unexpected tree goal scan, set release or timer'}
    $branch=$calls[0].Next.Next
    $store=$calls[3].Next
    if($branch.Previous.OpCode.Code -ne 'Dup' -or $branch.OpCode.Code -ne 'Brtrue' -or
       $branch.Operand -ne $store -or $store.OpCode.Code -ne 'Stloc_0' -or
       $branch.Next.OpCode.Code -ne 'Pop' -or $branch.Next.Next -ne $calls[1].Previous -or
       $calls[3].Operand.DeclaringType.Name -ne 'ForestGuard'){throw 'Planting and logging branches overlap'}
    $tree=$game.GetType('Brix.Legacy.DamagedTree')
    $attack=$game.GetType('Brix.Game.AI.TreeGoal/<SpawnAndAttackTree>c__AnonStorey0').Methods.Where({$_.Name -eq '<>m__2'})[0]
    if($attack.Body.Instructions.Operand.Name -notcontains 'CspStrike' -or
        $attack.Body.Instructions.Operand.Name -notcontains 'OrderFor'){throw 'Missing lumberjack hook'}
    $types=@($tree,$game.GetType('Brix.Game.AI.HarvestProject'),$game.GetType('Brix.Game.AI.Project'),
        $core.GetType('Brix.Components.NetworkBrixComponent'),$core.GetType('Brix.Components.BrixComponent'))
    foreach($type in $types){
        foreach($init in $type.Methods.Where({$_.Name -eq '.cctor'})){
            $init.Body=[Mono.Cecil.Cil.MethodBody]::new($init)
            $init.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    $activate=$runtime.GetType('ForestCut').Methods.Where({$_.Name -eq 'SuppressStump'})[0]
    $activate.Body.Instructions.Where({$_.Operand.Name -eq 'LeaveStumps'})[0].Operand=Get-ProbeCall $runtime 'LeaveStumps'
    $hit=$tree.Methods.Where({$_.Name -eq 'CspStrike'})[0]
    $hit.Body.Instructions.Where({$_.Operand.Name -eq 'Strike'})[0].Operand=Get-ProbeCall $game 'Strike'
    $reset=$tree.Methods.Where({$_.Name -eq 'ResetComponent'})[0]
    $reset.Body.Instructions.Where({$_.Operand.Name -eq 'cspSkipStump'})[0].Next.OpCode=[Mono.Cecil.Cil.OpCodes]::Ret
    # Keep the real branches and field reads. Return true at block creation
    # and false when execution goes straight to the falling-log code.
    $move=$game.GetType('Brix.Legacy.DamagedTree/<Burst>c__Iterator0').Methods.Where({$_.Name -eq 'MoveNext'})[0]
    $ops=$move.Body.Instructions
    $guard=$ops.Where({$_.Operand.Name -eq 'get_isServer'})[0]
    $guard.Operand=Get-ProbeCall $game 'Server'
    $skip=$ops.Where({$_.Operand.Name -eq 'cspSkipStump'})[0]
    $logs=$ops.Where({$_.Operand.Name -eq 'CreateBlock'})[0].Next.Next
    if($skip.Next.Operand -ne $logs -or $guard.Next.Operand -ne $logs -or
        $skip.Next.Next.Operand.Name -ne 'get_Instance'){throw 'Incorrect log continuation'}
    $move.Body=[Mono.Cecil.Cil.MethodBody]::new($move)
    $il=$move.Body.GetILProcessor()
    $start=$ops.IndexOf($guard)-2
    $end=$ops.IndexOf($skip)+1
    for($i=$start;$i -le $end;$i++){$il.Append($ops[$i])}
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_1)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $logs.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldc_I4_0
    $il.Append($logs)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    # Keep real marker comparisons and geometry. Stand in only for live
    # stump lookup, material readiness and uploading each batch to Unity.
    $preview=$runtime.GetType('ForestPreview').Methods.Where({$_.Name -eq 'Rebuild'})[0]
    foreach($ins in $preview.Body.Instructions.Where({$_.Operand -is [Mono.Cecil.MethodReference]})){
        switch($ins.Operand.Name){
            'IsStump' {$ins.Operand=Get-ProbeCall $runtime 'IsStump'}
            'op_Implicit' {$ins.Operand=Get-ProbeCall $runtime 'Present'}
            'Flush' {$ins.Operand=Get-ProbeCall $runtime 'Upload'}
        }
    }
    $game.Write("$test\Assembly-CSharp-firstpass.dll")
    $runtime.Write("$test\CastleStoryPlus.dll")
    $core.Write("$test\Brix.Core.dll")
}finally{$core.Dispose();$runtime.Dispose();$game.Dispose();$resolver.Dispose();$probe.Dispose()}
& "$test\CutProbe.exe"
if($LASTEXITCODE){throw 'Cut probe failed'}
