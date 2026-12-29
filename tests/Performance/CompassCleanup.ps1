param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise the removal methods and the real registry in a private copy.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\compass-unload\$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net','CastleStoryPlus'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ "/out:$test\Compass.exe" $refs "$PSScriptRoot\CompassCleanup.cs"
if($LASTEXITCODE){throw 'Compass test compilation failed'}
$opts=[Mono.Cecil.ReaderParameters]::new()
$opts.AssemblyResolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$opts.AssemblyResolver.AddSearchDirectory($Managed)
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\$file",$opts)
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Compass.exe")
try {
    $leave=$game.GetType('Brix.Input.BoxDragPicker').Methods.Where({$_.Name -eq 'OnLeaveGameObject'})[0].Body.Instructions
    if($leave[0].OpCode.Name -ne 'ldarg.1' -or $leave[1].OpCode.Name -ne 'ldnull' -or
       $leave[2].Operand.FullName -ne 'System.Boolean UnityEngine.Object::op_Equality(UnityEngine.Object,UnityEngine.Object)' -or
       $leave[3].OpCode.Name -ne 'brfalse' -or $leave[3].Operand -ne $leave[5] -or $leave[4].OpCode.Name -ne 'ret' -or
       $leave[5].OpCode.Name -ne 'ldarg.0' -or ($leave.Operand.Name -join ' ') -notmatch 'TryHoverEndBoxDrag.*TryHoverEndCircle.*TryHoverEndRectZone'){
        throw 'Missing destroyed-object guard or changed hover callbacks'
    }
    $driver=$game.GetType('Brix.NewUI.Compass.CompassDriverBricktron')
    $enable=$driver.Methods.Where({$_.Name -eq 'EnableCompass' -and $_.Parameters[0].ParameterType.Name -eq 'Labor'})[0]
    if(!($enable.Body.Instructions.Operand.Name -contains 'GetOrCreateCompass')){throw 'Display path must still create markers'}
    foreach($type in $driver,$game.GetType('Brix.NewUI.Compass.CompassDispenser')){
        $type.Methods.Where({$_.Name -eq '.cctor'})|ForEach-Object {
            $_.Body=[Mono.Cecil.Cil.MethodBody]::new($_)
            $_.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    $hooks=@{op_Equality='Equal';get_gameObject='Owner';RemoveFromGroup='Detach';CullingToggle='Toggle';DiscardSoloCompass='Discard'}
    foreach($method in $driver.Methods.Where({$_.Name -in 'KillCompass','DisableCompass'})){
        foreach($ins in $method.Body.Instructions){
            if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
            if($ins.Operand.Name -eq 'GetOrCreateCompass'){throw 'Removal would create a new compass'}
            $stub=$hooks[$ins.Operand.Name]
            if(!$stub){continue}
            $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $ins.Operand=$game.ImportReference($probe.GetType('CompassProbe').Methods.Where({$_.Name -eq $stub})[0])
        }
    }
    $game.Write("$test\$file")
} finally {
    $game.Dispose()
    $probe.Dispose()
    $opts.AssemblyResolver.Dispose()
}
& "$test\Compass.exe"
if($LASTEXITCODE){throw 'Compass cleanup failed'}
