param([Parameter(Mandatory=$true)][string]$Managed,
    [string]$Runtime="$Managed\CastleStoryPlus.dll",
    [string]$GameAssembly="$Managed\Assembly-CSharp-firstpass.dll")
# Pass the Managed directory of a patched lab copy. No Unity process required.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$test=(New-Item -ItemType Directory -Force -Path "$repo\build\claims\$([guid]::NewGuid())").FullName
Add-Type -Path "$repo\build\Mono.Cecil.dll"
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Smooth.Foundations' |
    ForEach-Object {"/r:$test\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Probe.exe" $refs "/r:$Runtime" "/r:$GameAssembly" "$PSScriptRoot\Probe.cs"
if($LASTEXITCODE){throw 'BuildClaims test compilation failed'}
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Probe.exe")
$game=[Mono.Cecil.ModuleDefinition]::ReadModule($GameAssembly,$reader)
$plus=[Mono.Cecil.ModuleDefinition]::ReadModule($Runtime,$reader)
try {
    foreach($type in 'Brix.Game.AI.Labor','Brix.Game.AI.Task','Brix.Game.AI.Goal','Brix.Game.AI.BuildGoal',
        'Brix.Game.Components.Behavior','Brix.Game.Semantique.Recepteur','Brix.Game.Semantique.Apparence',
        'Description','DicoAdjectif','Brix.Game.AI.Adjectif'){
        foreach($cctor in $game.GetType($type).Methods.Where({$_.Name -eq '.cctor'})){
            $cctor.Body=[Mono.Cecil.Cil.MethodBody]::new($cctor)
            $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    $methods=@($game.GetType('Brix.Game.AI.BuildGoal').Methods.Where({$_.Name -like '<GetWorkNode>*'}))
    $methods+=$plus.GetType('BuildClaims').Methods
    $methods+=$plus.GetType('RtsLogistics').Methods.Where({$_.Name -in 'ForBlueprint','ForIngredients'})
    $bindings=@{get_active='Active';op_Implicit='Present';GetComponent='ComponentOf';PrincipaleOf='Material';IsNullOrReleased='Released'
        get_Goal='GoalOf';get_recepteur='Receiver';get_ParentRecepteur='Parent';get_apparence='Appearance';Carries='Carries';HasRoomFor='Fits'
        Find='Find';GoPickUp='Pickup';FindAndPickUp='Vanilla';GoStoreIn='Store';FailWork='Failure'}
    foreach($method in $methods){
        foreach($ins in $method.Body.Instructions){
            if($ins.Operand -isnot [Mono.Cecil.MethodReference] -or $ins.Operand.DeclaringType.Name -eq 'BuildClaims'){continue}
            $stub=$bindings[$ins.Operand.Name]
            if(!$stub){continue}
            $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $ins.Operand=$method.Module.ImportReference($probe.GetType('ClaimsProbe').Methods.Where({$_.Name -eq $stub})[0])
        }
    }
    $game.Write("$test\Assembly-CSharp-firstpass.dll")
    $plus.Write("$test\$($plus.Assembly.Name.Name).dll")
} finally {
    $game.Dispose(); $plus.Dispose(); $probe.Dispose(); $resolver.Dispose()
}
& "$test\Probe.exe"
if($LASTEXITCODE){throw 'BuildClaims checks failed'}
