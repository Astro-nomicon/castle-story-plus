param([Parameter(Mandatory=$true)][string]$Managed,
    [string]$Runtime="$Managed\CastleStoryPlus.dll",
    [string]$GameAssembly="$Managed\Assembly-CSharp-firstpass.dll")
# Use a patched lab assembly. All test-specific changes stay in build/controls.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$test=(New-Item -ItemType Directory -Force -Path "$repo\build\controls\$([guid]::NewGuid())").FullName
Add-Type -Path "$repo\build\Mono.Cecil.dll"
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Smooth.Foundations' |
    ForEach-Object {"/r:$test\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Probe.exe" $refs "/r:$Runtime" "/r:$GameAssembly" "$PSScriptRoot\Probe.cs"
if($LASTEXITCODE){throw 'Controls test compilation failed'}
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Probe.exe")
$game=[Mono.Cecil.ModuleDefinition]::ReadModule($GameAssembly,$reader)
$plus=[Mono.Cecil.ModuleDefinition]::ReadModule($Runtime,$reader)
try {
    foreach($type in 'Brix.Game.AI.Labor','Brix.Game.AI.Task','Brix.UI.Icons.IconKeys','Brix.UI.Icons.IconKey',
        'Brix.Game.Components.Behavior','Brix.Input.Picking','Brix.Input.PickingObserver'){
        foreach($cctor in $game.GetType($type).Methods.Where({$_.Name -eq '.cctor'})){
            $cctor.Body=[Mono.Cecil.Cil.MethodBody]::new($cctor)
            $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    $worker=$game.GetType('Brix.Game.AI.Labor')
    $send=$worker.Methods.Where({$_.Name -eq 'SendOrder'})[0].Body.Instructions
    $keep=$send.Where({$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'KeepQueue'})
    if($keep.Count -ne 1){throw 'Supply the patched lab game assembly'}
    # Keep the actual SendOrder queue logic and omit scene work thereafter.
    $end=$keep[0].Next.Operand
    while($send[$send.Count-1] -ne $end){$send.RemoveAt($send.Count-1)}
    $end.OpCode=[Mono.Cecil.Cil.OpCodes]::Ret
    $end.Operand=$null
    # Test the installed CursorController.Update prefix and terrain predicate.
    # Stop before native drawing. Changing keys must request a redraw even with
    # no mouse movement. The selection and enemy predicates remain native.
    $cursor=$game.GetType('Brix.Input.CursorController')
    $update=$cursor.Methods.Where({$_.Name -eq 'Update'})[0].Body.Instructions
    $updateHook=$update.Where({$_.Operand.Name -eq 'UpdateMoveCursor'})
    if($updateHook.Count -ne 1){throw 'Cursor update hook missing'}
    while($update[$update.Count-1] -ne $updateHook[0].Next){$update.RemoveAt($update.Count-1)}
    $updateHook[0].Next.OpCode=[Mono.Cecil.Cil.OpCodes]::Ret
    $updateHook[0].Next.Operand=$null
    $terrain=$cursor.Methods.Where({$_.Name -eq 'HoveringTerrain_PressingShift_WithSelectedBricktron'})[0]
    $attack=$cursor.Methods.Where({$_.Name -eq 'SetUpAttackState'})[0].Body.Instructions.Operand.Name
    if($attack -notcontains $terrain.Name -or $attack -notcontains 'Hovering_SomethingAttackable_by_WhatIsSelected'){
        throw 'Missing terrain or direct attack cursor predicate'
    }
    foreach($type in 'Brix.Input.ContextualOrders.ArcherActor','Brix.Game.Network.UNetProjectCmd',
                      'LaborInstinct','Brix.Game.AI.Labor') {
        foreach($fn in $game.GetType($type).Methods.Where({$_.Name -in
                'HasToFight','FightableEnemy','GetPackage','ToTerrain','ToUnit','CmdMoveAttack'})) {
            if($fn.Body.Instructions.Where({$_.Operand.DeclaringType.Name -eq 'RtsControls'})){
                throw "Unexpected RTS combat override in $($fn.FullName)"
            }
        }
    }
    $bindings=@{op_Implicit='Present';get_gameObject='Entity';get_activeInHierarchy='Active';
        GetKey='Key';LocalEnabled='LocalEnabled';get_IsHoveringTerrain='Terrain';
        get_GameObjectHovered='Hover';get_FirstSelectedCharacter='Selected';
        IsOwnedBy='Owned';Enabled='Enabled';Resolve='Resolve'}
    $controls=$plus.GetType('RtsControls')
    $methods=@($controls.Methods.Where({$_.Name -in @('Receive','Cancel','UpdateMoveCursor','LocalAction','ValidTarget')})) +
        @($plus.GetType('RtsControls/PendingClick').Methods) + @($terrain)
    foreach($method in $methods){
        foreach($ins in $method.Body.Instructions){
            $call=$ins.Operand
            if($call -isnot [Mono.Cecil.MethodReference]){continue}
            $stub=$bindings[$call.Name]
            if($call.Name -eq 'GetComponent'){
                $stub=if($call.GenericArguments[0].Name -eq 'Labor'){'Worker'}else{'Identity'}
            }
            if($call.Name -eq '.ctor' -and $call.DeclaringType.Name -eq 'ContextualAction'){$stub='Dispatch'}
            if(!$stub){continue}
            $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $ins.Operand=$method.Module.ImportReference($probe.GetType('ControlsProbe').Methods.Where({$_.Name -eq $stub})[0])
        }
    }
    $game.Write("$test\Assembly-CSharp-firstpass.dll")
    $plus.Write("$test\$($plus.Assembly.Name.Name).dll")
} finally {
    $game.Dispose(); $plus.Dispose(); $probe.Dispose(); $resolver.Dispose()
}
& "$test\Probe.exe"
if($LASTEXITCODE){throw 'Controls checks failed'}
