param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\q11\probe-$([Guid]::NewGuid())").FullName
$file='UnityEngine.Networking.dll'
Copy-Item "$Managed\UnityEngine.dll" $test
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\QueueProbe.exe" "/r:$test\UnityEngine.dll" "/r:$Original\$file" "$PSScriptRoot\QueuePressure.cs"
if($LASTEXITCODE){throw 'Queue probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\QueueProbe.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$stubs=$probe.GetType('QueueProbe').Methods
function Set-QueueProbeBindings($module,$type){
    foreach($fn in $module.GetType($type).Methods.Where({$_.HasBody})){
        foreach($ins in $fn.Body.Instructions.Where({$_.OpCode.Name -eq 'call'})){
            $stub=switch($ins.Operand.Name){
                'get_realtimeSinceStartup' {'Now'}
                'GetOutgoingMessageQueueSize' {'Depth'}
                'GetIncomingMessageQueueSize' {'Depth'}
                'Log' {'Log'}
                'LogWarning' {'Log'}
                'LogError' {'Log'}
            }
            if($stub){$ins.Operand=$module.ImportReference($stubs.Where({$_.Name -eq $stub})[0])}
        }
    }
}
try{
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $net=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try{
            foreach($name in 'ChannelPacket','ChannelBuffer'){Set-QueueProbeBindings $net "UnityEngine.Networking.$name"}
            if($kind -eq 'patched'){
                # The unrelated timeout option reads native PlayerPrefs in its initializer.
                $configure=$net.GetType('UnityEngine.Networking.NetworkServerSimple').Methods.Where({
                    $_.Name -eq 'Configure' -and $_.Parameters.Count -eq 2
                })[0]
                foreach($call in $configure.Body.Instructions.Where({$_.Operand.DeclaringType.Name -eq 'PlusSettings' -and $_.Operand.Name -eq 'Network'})){
                    $call.OpCode=[Mono.Cecil.Cil.OpCodes]::Pop
                    $call.Operand=$null
                }
                $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\Assembly-CSharp-firstpass.dll",$reader)
                $rt=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\CastleStoryPlus.dll",$reader)
                try{
                    $manager=$game.GetType('Brix.Network.UNetManager')
                    $init=$manager.Methods.Where({$_.Name -eq 'ManuallyInitTransport'})[0].Body.Instructions
                    if($init.Where({$_.Operand.Name -eq 'set_MaxSentMessageQueueSize'})[0].Previous.Operand -ne 2048){throw 'Unexpected game queue'}
                    $hooks=0
                    foreach($type in $manager,$net.GetType('UnityEngine.Networking.NetworkClient'),$net.GetType('UnityEngine.Networking.NetworkServerSimple')){
                        foreach($fn in $type.Methods.Where({$_.HasBody})){
                            foreach($create in $fn.Body.Instructions.Where({$_.OpCode.Name -eq 'newobj' -and $_.Operand.DeclaringType.Name -eq 'HostTopology'})){
                                if($create.Next.OpCode.Name -ne 'dup' -or $create.Next.Next.Operand.DeclaringType.Name -ne 'QueuePressure' -or
                                   $create.Next.Next.Operand.Name -ne 'Configure'){throw 'Missing topology hook'}
                                $hooks++
                            }
                        }
                    }
                    if($hooks -ne 5){throw 'Unexpected topology count'}
                    Set-QueueProbeBindings $rt 'QueuePressure'
                    $rt.Write("$test\CastleStoryPlus.dll")
                }finally{$game.Dispose();$rt.Dispose()}
            }
            $net.Write("$test\$file")
        }finally{$net.Dispose()}
        & "$test\QueueProbe.exe" $kind
        if($LASTEXITCODE){throw "Queue probe failed ($kind)"}
    }
    'PASS 509 blocked retries, pending cap, ordered recovery, no duplicates, unreliable failures, 9 topology cases'
}finally{$probe.Dispose();$resolver.Dispose()}
