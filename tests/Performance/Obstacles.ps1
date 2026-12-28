param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Execute real AI query, tree neighborhood and dictionary writes on private
# copies. Substitute the scene, loggers and tree signal subscribers.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\obstacles-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net','CastleStoryPlus'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ "/out:$test\Obstacles.exe" $refs "$PSScriptRoot\Obstacles.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Obstacles.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
try {
    # Calcule's static rotation tables call native Unity. The original
    # CubeConcentrique iterator has no dependency on either table.
    $core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Brix.Core.dll",$reader)
    try {
        $init=$core.GetType('Brix.Util.Calcule').Methods.Where({$_.Name -eq '.cctor'})[0].Body
        $init.Instructions.Clear()
        $init.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        $core.Write("$test\Brix.Core.dll")
    } finally { $core.Dispose() }
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            $hooks=@{}
            foreach($fn in $probe.GetType('ObstacleProbe').Methods){$hooks[$fn.Name]=$game.ImportReference($fn)}
            $trees=$game.GetType('Brix.Legacy.TreeRegistry')
            $search=$game.GetType('Brix.Game.AI.SearchPathRequest')
            foreach($type in $trees,$search){
                $init=$type.Methods.Where({$_.Name -eq '.cctor'})[0].Body.Instructions
                for($i=0;$i -lt 5;$i++){$init.RemoveAt(0)}
            }
            $base=$trees.Methods.Where({$_.Name -eq '.ctor'})[0].Body.Instructions.Where({$_.Operand.Name -eq '.ctor' -and $_.OpCode.Code -eq 'Call'})[0]
            $base.Operand=[Mono.Cecil.MethodReference]::new('.ctor',$game.TypeSystem.Void,$game.TypeSystem.Object)
            $base.Operand.HasThis=$true
            foreach($method in $trees.Methods.Where({$_.Name -in 'Add','Remove','ModifyTree'})){
                foreach($ins in $method.Body.Instructions){
                    if($ins.Operand.Name -eq 'IsEmptyColumn'){$ins.Operand=$hooks.Empty}
                    if($ins.Operand.Name -eq 'TreeChanged'){
                        $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldarg_0
                        $ins.Operand=$null
                        $ins.Next.Next.Operand=$hooks.Notify
                    }
                }
            }
            $near=$trees.Methods.Where({$_.Name -eq 'IsNearATree'})[0].Body
            $near.GetILProcessor().InsertBefore($near.Instructions[0],[Mono.Cecil.Cil.Instruction]::Create([Mono.Cecil.Cil.OpCodes]::Call,$hooks.Scan))
            $nature=$search.Methods.Where({$_.Name -eq 'HasNatureAt'})[0].Body
            $nature.Instructions.Where({$_.Operand.Name -eq 'HasNatureBlockerAt'})[0].Operand=$hooks.Blocked
            $expected=if($kind -eq 'original'){'IsNearATree'}else{'CspNearTree'}
            foreach($name in 'AI.Labor','AI.VoxelPresence','Locomotion.LocomotionMovementState','AI.SearchPathRequest'){
                $method=$game.GetType("Brix.Game.$name").Methods.Where({$_.Name -in 'UnstackFromNature','IsInForest','HasNatureAt'})
                if($method.Body.Instructions.Where({$_.Operand.Name -eq $expected}).Count -ne 1){throw "Unexpected tree query in $name"}
            }
            $game.Write("$test\$file")
        } finally { $game.Dispose() }
        & "$test\Obstacles.exe" $kind
        if($LASTEXITCODE){throw "Obstacle probe failed ($kind)"}
    }
} finally { $probe.Dispose(); $resolver.Dispose() }
