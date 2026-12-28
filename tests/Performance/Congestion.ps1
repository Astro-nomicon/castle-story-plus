param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Execute the real search gate, pools and old-path loops in temporary copies.
# Replace pathfinding, scene loggers and the geometry of the detour with stand-ins.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\congestion-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Congestion.exe" $refs "$PSScriptRoot\Congestion.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Congestion.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
function Set-Call($instruction,$name) {
    $instruction.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
    $instruction.Operand=$hooks[$name]
}
function Clear-Region($a,$b){
    for($i=$a;$i -ne $b;$i=$i.Next){
        $i.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop
        $i.Operand=$null
    }
}
try {
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            $hooks=@{}
            foreach($fn in $probe.GetType('CongestionProbe').Methods){$hooks[$fn.Name]=$game.ImportReference($fn)}
            $type=$game.GetType('Brix.Game.AI.DestinationResolver')
            foreach($t in $type,$game.GetType('Brix.Game.AI.WalkNode')){
                $init=$t.Methods.Where({$_.Name -eq '.cctor'})[0].Body.Instructions
                Clear-Region $init[0] $init[5]
            }
            $repath=$type.Methods.Where({$_.Name -eq 'RepathMoveNext'})[0].Body
            $merge=$type.Methods.Where({$_.Name -eq 'MergePaths'})[0].Body
            $ops=$merge.Instructions
            $result=$ops.Where({$_.Operand.Name -eq 'get_Result'})[0].Previous
            $start=$ops.Where({$_.Operand.Name -eq 'AddTo'})[0].Next.Next
            Clear-Region $result $start
            $contains=$ops.Where({$_.Operand.Name -eq 'ContainsKey'})
            $detour=$contains[0].Next.Operand
            $contact=$ops.Where({$_.Operand.Name -eq 'get_Position' -and $_.Previous.Operand.Name -eq 'get_Item'})[0].Previous.Previous.Previous.Previous.Previous.Previous
            Clear-Region $detour $contact
            $detour.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldarg_S
            $detour.Operand=$merge.Method.Parameters[3]
            Set-Call $detour.Next Contact
            # Keep failures as returns without invoking the Unity scene logger.
            foreach($log in $ops.Where({$_.Operand.Name -eq 'logger'})){
                $end=$log
                while($end.OpCode.Code -ne 'Ret'){$end=$end.Next}
                Clear-Region $log $end.Previous
            }
            $terrain=$ops.Where({$_.Operand.Name -eq 'WalkableAt'})[0]
            $fallback=$terrain.Previous.Previous.Previous.Previous
            Clear-Region $fallback $terrain.Next.Next.Next.Next.Next
            $finish=$ops.Where({$_.Operand.Name -eq 'get_PresenceTest'})[0].Previous.Previous.Previous.Previous.Previous
            $merge.ExceptionHandlers.Clear()
            while($ops[$ops.Count-1] -ne $finish){$ops.RemoveAt($ops.Count-1)}
            $finish.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldarg_S
            $finish.Operand=$merge.Method.Parameters[3]
            $il=$merge.GetILProcessor()
            $il.Emit([Mono.Cecil.Cil.OpCodes]::Call,$hooks.Verify)
            $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_1)
            $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            $bindings=@{GetRepathDestination='Destination';Reserve='Reserve';Init='Init';Search='Search'
                        Release='Release';get_Destination='Target';get_PathIterator='Iterator'
                        GetNth='Read';get_Position='Position';FromVector3='Cell'}
            foreach($body in $repath,$merge){
                foreach($ins in @($body.Instructions)){
                    $call=$ins.Operand
                    if($call -isnot [Mono.Cecil.MethodReference]){continue}
                    $name=$call.Name
                    if($bindings[$name]){Set-Call $ins $bindings[$name]}
                    elseif($name -in 'RequestList','RequestDictionary'){
                        $body.GetILProcessor().InsertAfter($ins,[Mono.Cecil.Cil.Instruction]::Create([Mono.Cecil.Cil.OpCodes]::Call,$hooks.Request))
                    }
                    elseif($name -eq '.ctor' -and $call.DeclaringType.Name -eq 'WalkNode'){Set-Call $ins NewNode}
                    elseif($name -eq 'Reset' -and $call.Parameters[0].ParameterType.Name -eq 'WalkNode'){Set-Call $ins Copy}
                }
            }
            $game.Write("$test\$file")
        } finally { $game.Dispose() }
        & "$test\Congestion.exe" $kind
        if($LASTEXITCODE){throw "Congestion probe failed ($kind)"}
    }
} finally { $probe.Dispose(); $resolver.Dispose() }
