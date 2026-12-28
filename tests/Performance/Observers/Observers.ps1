param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Compare the actual send loops on isolated copies, without Unity or sockets.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\observers-$([Guid]::NewGuid())").FullName
$file='UnityEngine.Networking.dll'
Copy-Item "$Managed\UnityEngine.dll" $test
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Observers.exe" "/r:$test\UnityEngine.dll" "/r:$Original\$file" "$PSScriptRoot\Observers.cs"
if($LASTEXITCODE){throw 'Observers test compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Observers.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$runs=@{}
try {
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $net=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            $server=$net.GetType('UnityEngine.Networking.NetworkServer')
            $identity=$net.GetType('UnityEngine.Networking.NetworkIdentity')
            $stubs=$probe.GetType('ObserversProbe').Methods
            $getter=$identity.Methods.Where({$_.Name -eq 'get_observers'})[0]
            if(!$getter.IsPublic -or !$identity.Fields.Where({$_.Name -eq 'm_Observers'})[0].IsPrivate){
                throw 'Unexpected public observer API'
            }
            $ctor=$getter.Body.Instructions.Where({$_.OpCode.Code -eq 'Newobj'})[0]
            $il=$getter.Body.GetILProcessor()
            $il.InsertBefore($ctor,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$net.ImportReference($stubs.Where({$_.Name -eq 'Wrap'})[0])))
            $bindings=@{op_Equality='Equal';GetComponent='GetIdentity';get_connections='Connections'
                get_logDev='Quiet';get_logWarn='Quiet'}
            $methods=$server.Methods.Where({$_.Name -in 'SendToObservers','SendToReady','SendBytesToReady',
                'SendUnreliableToReady','SendByChannelToReady'})
            if($methods.Count -ne 5){throw 'Missing send method'}
            foreach($send in $methods){
                foreach($ins in $send.Body.Instructions){
                    if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
                    $stub=$bindings[$ins.Operand.Name]
                    if(!$stub){continue}
                    $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
                    $ins.Operand=$net.ImportReference($stubs.Where({$_.Name -eq $stub})[0])
                }
            }
            $net.Write("$test\$file")
        } finally { $net.Dispose() }
        $lines=@(& "$test\Observers.exe" $kind)
        if($LASTEXITCODE){throw "Send probe failed ($kind)"}
        Write-Output "$kind $($lines[-1])"
        $runs[$kind]=$lines[0..($lines.Count-2)]
    }
    if(($runs.original -join "`n") -cne ($runs.patched -join "`n")){throw 'Observer send behavior changed'}
    Write-Output "PASS $($runs.original.Count) send traces and public read-only observer API"
} finally { $probe.Dispose(); $resolver.Dispose() }
