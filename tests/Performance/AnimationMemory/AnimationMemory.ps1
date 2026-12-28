param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Exercise both actual method bodies in private copies without a Unity player.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\animation-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ "/out:$test\Animation.exe" $refs "$PSScriptRoot\Animation.cs"
if($LASTEXITCODE){throw 'Animation test compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Animation.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$bindings=@{op_Equality='Equal';get_timeSinceLevelLoad='Clock';Invoke='Notify';Warn='Warn';GetSurfaceType='Surface'
            GetComponent='NetworkOf';StringToHash='Hash';get_active='Server';SetBool='SetFlag';ToggleAnimLayer='Layer'}
try {
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            $board=$game.GetType('Brix.Game.AI.Behaviors.AnimationEventBoard')
            $voxel=$game.GetType('Brix.Engine.Voxel')
            $net=$game.GetType('UNetAnimator')
            foreach($type in $board,$voxel,$net,$game.GetType('Brix.Game.Components.UpdatableNetworkGameComponent'),$game.GetType('Brix.Game.Components.UpdatableGameComponent`1'),$game.GetType('Brix.Game.Components.UpdatableGameComponent')){
                foreach($ctor in $type.Methods.Where({$_.Name -eq '.cctor'})){
                    $ctor.Body=[Mono.Cecil.Cil.MethodBody]::new($ctor)
                    $ctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
                }
            }
            $methods=@($board.Methods.Where({$_.Name -eq 'NewEvent' -or $_.Name -like '<BrixUpdate>*'}))
            $methods+=$board.NestedTypes.Where({$_.Name -like '<NewEvent>*'})[0].Methods.Where({$_.Name -eq '<>m__0'})
            $methods+=$voxel.Methods.Where({$_.Name -eq 'GetSurfaceName'})
            $methods+=$game.GetType('AnimatorParameter').Methods.Where({$_.Name -eq '.ctor'})
            $methods+=$net.Methods.Where({$_.Name -eq 'stateChanged'})
            foreach($method in $methods){
                foreach($ins in $method.Body.Instructions){
                    if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
                    if($ins.Operand.Name -eq 'get_gameObject'){
                        $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop
                        $ins.Operand=$null
                        continue
                    }
                    $stub=$bindings[$ins.Operand.Name]
                    if(!$stub){continue}
                    $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
                    $ins.Operand=$game.ImportReference($probe.GetType('AnimationProbe').Methods.Where({$_.Name -eq $stub})[0])
                }
            }
            $game.Write("$test\$file")
        } finally { $game.Dispose() }
        & "$test\Animation.exe" $kind
        if($LASTEXITCODE){throw "Animation probe failed ($kind)"}
    }
} finally { $probe.Dispose(); $resolver.Dispose() }
