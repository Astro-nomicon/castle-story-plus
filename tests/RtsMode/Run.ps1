param([Parameter(Mandatory=$true)][string]$Managed)
# Execute the actual compiled RtsMode methods in a private copy. The stand-ins
# in Roles.cs supply the scene normally owned by the Unity process.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$test=(New-Item -ItemType Directory -Force -Path "$repo\build\roles\$([guid]::NewGuid())").FullName
Add-Type -Path "$repo\build\Mono.Cecil.dll"
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Smooth.Foundations','CastleStoryPlus','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Roles.exe" $refs "$PSScriptRoot\Roles.cs"
if($LASTEXITCODE){throw 'RTS role test compilation failed'}
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Roles.exe")
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll",$reader)
$plus=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\CastleStoryPlus.dll",$reader)
try {
    $idle=$game.GetType('IdleProject').Methods.Where({$_.Name -eq 'PackageFor'})[0].Body.Instructions
    $errand=$idle.Where({$_.OpCode.Name -eq 'call' -and $_.Operand.Name -eq 'Errand'})[0]
    $skip=$errand.Next.Next.Operand
    if($errand.Next.OpCode.Name -ne 'dup' -or $errand.Next.Next.OpCode.Name -ne 'brfalse' -or
       $errand.Next.Next.Next.OpCode.Name -ne 'ret' -or $skip.OpCode.Name -ne 'pop' -or
       $skip.Next.OpCode.Name -ne 'ldarg.1' -or $skip.Next.Next.OpCode.Name -ne 'brtrue' -or
       $skip.Next.Next.Next.Operand.Name -ne 'Empty' -or $skip.Next.Next.Next.Next.OpCode.Name -ne 'ret' -or
       $skip.Next.Next.Operand -ne $skip.Next.Next.Next.Next.Next -or $skip.Next.Next.Operand.OpCode.Name -ne 'newobj'){
        throw 'Expected delivery first, then empty work shortcut before closure'
    }
    # Preserve real autonomy flags and all injected fields. Only neutralize
    # scene registration and engine initialization in the offline fixture.
    foreach($type in $game.Types.Where({$_.Name -in 'Labor','Task','Goal','BuildGoal','Behavior',
        'GameComponent','Faction','Project','IdleProject','BuildProject','HarvestProject','CleanupProject',
        'RepairProject','RepairGoal','LandscapeProject','LandscapeGoal','TreeGoal','CleanUpGoal','CleanUpGoalProvider',
        'CatapultOperations','CraftingStation',
        'Workbench','Description','DicoAdjectif','Adjectif'})){
        foreach($cctor in $type.Methods.Where({$_.Name -eq '.cctor'})){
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
    $bindings=@{
        get_active='Active'; Worker='Worker'; Team='Team'; FindObjectsOfType='Units';
        op_Implicit='Present'; op_Equality='Same'; op_Inequality='Different';
        get_Autonomy='Autonomy'; set_Autonomy='SetAutonomy'; get_time='Clock';
        get_Project='Current'; get_Operable='Operable'; GetMatchingProject='Idle';
        LeaveOperation='Leave'; AssignToIdle='Reserve'; Cancel='Cancel'; Hire='Hire';
        get_Operator='Operator'; get_IsStillAlive='Alive'; ReadyToAssignGoals='Ready';
        GoalCounts='Count'; HasGoals='HasGoals'; HasUncommitedGoals='Uncommitted';
        PrincipaleOf='Material'; get_recepteur='Bag'; IsEmpty='IsEmpty';
        IsForest='IsForest'; get_WaitingForLogs='Blocked'; get_HasSites='HasSites';
        get_Thought='ThoughtOf'; Editing='Editing'
        Holding='HasBolt'; get_QueueCount='Queue'; HasWorkFor='WorkLeft';
        Free='HandsFree'; Delivery='Resupply'; GetInstruction='NativeJob'; get_PriorityBias='Bias'
        get_AutoStore='AutoStore'; ProductionToPickup='Pickup';
        get_gameObject='Location'; get_activeInHierarchy='Present'; get_faction='Team'
        get_transform='TransformOf'; get_position='Position'; get_Balise='Beacon'
        For='Database'; AvailableProjects='Available'; SortBy='Sort'; Accepts='Accepts'
    }
    $components=@{Project='ProjectAt';CatapultOperations='GunAt';CraftingStation='BenchAt';ForestZone='Zone'}
    $methods=@($plus.GetType('RtsMode').Methods.Where({$_.Name -in 'Rules','Enabled','General',
        'Real','Set','Direct','Ordered','ProfessionChanged','Unstaff','Release','Evaluate','Empty',
        'CanPlant','DismissHarvest','AssignedTo','TypeOf','ForestWait','Status','MayResupply','NextInstruction','HasLogs',
        'AwaitingStorage','LeaveIdleStation','Finished','AllowedGeneral','Target','Rebind','Filter','Idle','Apply','AlreadyIn','Radius','Transfer','Exchange'}))
    $methods+=$game.GetType('Brix.Game.AI.Labor').Methods.Where({$_.Name -eq 'RefreshAvailableProjects'})
    foreach($method in $methods){
        foreach($ins in $method.Body.Instructions){
            if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
            $stub=$bindings[$ins.Operand.Name]
            if($ins.Operand.Name -eq 'GetComponent'){$stub=$components[$ins.Operand.GenericArguments[0].Name]}
            if(!$stub){continue}
            $replace=$probe.GetType('Roles').Methods.Where({$_.Name -eq $stub})[0]
            if($replace.Parameters.Count -ne ($ins.Operand.Parameters.Count + [int]$ins.Operand.HasThis)){
                throw "Unexpected signature in $($method.Name) for $stub"
            }
            $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $ins.Operand=$method.Module.ImportReference($replace)
        }
    }
    $game.Write("$test\Assembly-CSharp-firstpass.dll")
    $plus.Write("$test\CastleStoryPlus.dll")
} finally {
    $game.Dispose(); $plus.Dispose(); $probe.Dispose(); $resolver.Dispose()
}
& "$test\Roles.exe"
if($LASTEXITCODE){throw 'RTS role checks failed'}
