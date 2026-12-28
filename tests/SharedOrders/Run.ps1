param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise the compiled UNet command writers, readers, shared ownership and
# queue. Only the private copies in build/ get test bindings for the scene.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$test=(New-Item -ItemType Directory -Force -Path "$repo\build\shared-orders\$([guid]::NewGuid())").FullName
Add-Type -Path "$repo\build\Mono.Cecil.dll"
foreach($name in 'UnityEngine.UI','Brix.Core','brix-common','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Smooth.Foundations','Assembly-CSharp-firstpass','CastleStoryPlus' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /debug "/out:$test\SharedOrders.exe" $refs "$PSScriptRoot\SharedOrders.cs"
if($LASTEXITCODE){throw 'Shared order probe compilation failed'}
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\SharedOrders.exe")
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll",$reader)
$plus=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\CastleStoryPlus.dll",$reader)
$net=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\UnityEngine.Networking.dll",$reader)
$unity=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\UnityEngine.dll",$reader)
$smooth=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Smooth.Foundations.dll",$reader)
function Set-TestCall($method,$ins,$name){
    $stub=$probe.GetType('SharedOrders').Methods.Where({$_.Name -eq $name})[0]
    $call=$ins.Operand
    if(!$stub -or $stub.Parameters.Count -ne ($call.Parameters.Count+[int]($call.HasThis -and $call.Name -ne '.ctor'))){
        throw "Unexpected signature for $name in $($method.Name)"
    }
    $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
    $ins.Operand=$method.Module.ImportReference($stub)
}
try {
    # Its release defaults are zero. The debug path asks Unity whether the
    # player is running, which requires the native Unity runtime.
    $cctor=$smooth.GetType('Smooth.Slinq.Context.BacktrackDetector').Methods.Where({$_.Name -eq '.cctor'})[0]
    $cctor.Body=[Mono.Cecil.Cil.MethodBody]::new($cctor)
    $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    # Native Unity objects have unique IDs. Uninitialized test objects do not.
    $eq=$unity.GetType('UnityEngine.Object').Methods.Where({$_.Name -eq 'Equals' -and !$_.IsStatic})[0]
    $eq.Body=[Mono.Cecil.Cil.MethodBody]::new($eq)
    $il=$eq.Body.GetILProcessor()
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_1)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ceq)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    foreach($type in 'Brix.Game.AI.Labor','Brix.Game.AI.Task','Brix.UI.Icons.IconKeys','Brix.UI.Icons.IconKey',
        'Brix.Game.Components.Behavior','Brix.Game.Faction','Brix.Game.User','Brix.Game.Components.AffiliationComponent',
        'Brix.Game.Components.GameComponent','Brix.Game.AI.Project','Brix.Game.AI.IdleProject','Brix.Game.AI.BuildProject',
        'Brix.Game.AI.HarvestProject','Brix.Game.Components.CraftingStation','Brix.Game.Components.Workbench'){
        foreach($cctor in $game.GetType($type).Methods.Where({$_.Name -eq '.cctor'})){
            $cctor.Body=[Mono.Cecil.Cil.MethodBody]::new($cctor)
            $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    foreach($method in $game.GetType('Brix.Game.AI.AutonomyStatus').Methods.Where({$_.IsConstructor})){
        foreach($ins in $method.Body.Instructions.Where({$_.Operand -is [Mono.Cecil.MethodReference] -and
            $_.Operand.Name -match '^get_.*SearchPathBudget$'})){
            $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldc_I4_1
            $ins.Operand=$null
        }
    }
    # Preserve the native queue clear and abort code, omit subsequent animation and AI work.
    $send=$game.GetType('Brix.Game.AI.Labor').Methods.Where({$_.Name -eq 'SendOrder'})[0].Body.Instructions
    $end=$send.Where({$_.Operand.Name -eq 'KeepQueue'})[0].Next.Operand
    if(!$end){throw 'Unpatched Labor.SendOrder'}
    while($send[$send.Count-1] -ne $end){$send.RemoveAt($send.Count-1)}
    $end.OpCode=[Mono.Cecil.Cil.OpCodes]::Ret
    $end.Operand=$null
    $cmd=$game.GetType('Brix.Game.Network.UNetContextualCmd')
    $stop=$cmd.Methods.Where({$_.Name -eq 'CmdStop'})[0].Body.Instructions
    $abort=$stop.Where({$_.Operand.Name -eq 'get_AbortWorkSignal'})[0]
    if($abort.Previous.Operand.Name -ne 'Cancel'){throw 'Unpatched CmdStop'}
    $abort.OpCode=[Mono.Cecil.Cil.OpCodes]::Pop
    $abort.Operand=$null
    while($abort.Next -ne $stop[$stop.Count-1]){[void]$stop.Remove($abort.Next)}
    $methods=@($cmd.Methods.Where({$_.Name -match '^(CallCmd|InvokeCmdCmd|Cmd)(BatchedContextualAction(Vector|GameObject)|Stop)$'}))
    $methods+=@($game.GetType('Brix.Game.Network.UNetProjectCmd').Methods.Where({$_.Name -match '^(CallCmd|InvokeCmdCmd|Cmd)(ChangeProject|CraftingAssignWorker)$' -or $_.Name -eq 'HandleRaidProject'}))
    $methods+=@($game.GetType('Brix.Game.Affiliation').Methods.Where({$_.Name -in 'BelongsToMe','IsOwnedBy'}))
    $methods+=@($plus.GetType('RtsControls').Methods.Where({$_.Name -in 'Receive','Cancel','LiveSelection','ValidTarget'}))
    $methods+=@($plus.GetType('RtsControls/PendingClick').Methods)
    $methods+=@($plus.GetType('RtsMode').Methods.Where({$_.Name -in 'Rules','Team','Set','Real','Ordered','AssignStation','NeedsSlot','MissingProject'}))
    $methods+=@($net.GetType('UnityEngine.Networking.NetworkWriter').Methods.Where({$_.Name -eq 'Write' -and $_.Parameters[0].ParameterType.Name -eq 'GameObject'}))
    $methods+=@($net.GetType('UnityEngine.Networking.NetworkReader').Methods.Where({$_.Name -eq 'ReadGameObject'}))
    $bindings=@{op_Implicit='Present'; op_Equality='Same';op_Inequality='Different';get_gameObject='Entity';
        get_activeInHierarchy='Active';get_affiliation='Banner';get_faction='Team';get_active='Running';
        get_isServer='Host';SendCommandInternal='QueueFrame';FindLocalObject='Lookup';Resolve='Resolve'
        IsNullOrReleased='Released';get_IsStillAlive='Present';Worker='Person';get_Autonomy='Autonomy';set_Autonomy='SetAutonomy'
        get_Project='Current';get_Operable='Operable';get_Operator='Operator';AssignToIdle='Reserve';LeaveOperation='Leave'
        IsFull='Full';get_MaximumCrewSize='Capacity';set_MaximumCrewSize='Resize';Hire='Hire'}
    $components=@{Labor='Worker';NetworkIdentity='Identity';AffiliationComponent='Banner';User='Player'
        Project='ProjectAt';CraftingStation='BenchAt';RaidProject='RaidAt'}
    foreach($method in $methods){
        foreach($ins in $method.Body.Instructions){
            $call=$ins.Operand
            if($call -isnot [Mono.Cecil.MethodReference]){continue}
            $stub=$bindings[$call.Name]
            if($call.Name -eq 'GetComponent'){$stub=$components[$call.GenericArguments[0].Name]}
            if($call.Name -eq '.ctor' -and $call.DeclaringType.Name -eq 'ContextualAction'){$stub='Dispatch'}
            if($stub){Set-TestCall $method $ins $stub}
        }
    }
    foreach($module in $game,$plus,$net,$unity,$smooth){$module.Write("$test\$($module.Assembly.Name.Name).dll")}
}finally{
    foreach($module in $game,$plus,$net,$unity,$smooth,$probe,$resolver){$module.Dispose()}
}
& "$test\SharedOrders.exe"
if($LASTEXITCODE){throw 'Shared order tests failed'}
