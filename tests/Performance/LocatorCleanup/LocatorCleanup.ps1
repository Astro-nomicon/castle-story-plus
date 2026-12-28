param([Parameter(Mandatory=$true)][string]$Managed)
# Pass an already patched Managed directory. Only the test copy receives native stubs.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\locatorcleanup-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.UI','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\LocatorCleanup.exe" $refs "$PSScriptRoot\LocatorCleanup.cs"
if($LASTEXITCODE){throw 'Locator probe compilation failed'}
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\$file",$reader)
$core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Brix.Core.dll",$reader)
$network=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\UnityEngine.Networking.dll",$reader)
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\LocatorCleanup.exe")
try {
    # CLR cannot JIT the Unity internal call, even on a branch that never runs.
    $connection=$network.GetType('UnityEngine.Networking.NetworkConnection')
    $code=$connection.Methods.Where({$_.Name -eq 'Disconnect'})[0].Body.Instructions
    $transport=$code.Where({$_.Operand.DeclaringType.Name -eq 'NetworkTransport' -and $_.Operand.Name -eq 'Disconnect'})[0]
    $stub=$probe.GetType('LocatorCleanup').Methods.Where({$_.Name -eq 'Transport'})[0]
    $transport.Operand=$network.ImportReference($stub)
    $server=$network.GetType('UnityEngine.Networking.NetworkServer')
    foreach($fn in $server.Methods.Where({$_.Name -in '.ctor','Reset'})){
        foreach($ins in $fn.Body.Instructions.Where({$_.Operand.DeclaringType.Name -eq 'NetworkTransport'})){
            if($ins.Operand.Name -notin 'Init','Shutdown' -or $ins.Operand.HasParameters){throw 'Transport changed'}
            $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop
            $ins.Operand=$null
        }
    }
    $stop=$network.GetType('UnityEngine.Networking.NetworkServerSimple').Methods.Where({$_.Name -eq 'Stop'})[0].Body
    $remove=$stop.Instructions.Where({$_.Operand.Name -eq 'RemoveHost'})[0]
    $remove.Operand=$network.ImportReference($probe.GetType('LocatorCleanup').Methods.Where({$_.Name -eq 'RemoveHost'})[0])
    $network.Write("$test\UnityEngine.Networking.dll")
    $player=$game.GetType('Brix.Network.LobbyPlayer')
    $disable=$player.Methods.Where({$_.Name -eq 'OnDisable'})[0].Body
    $code=$disable.Instructions
    if($disable.CodeSize -ne 0x4e -or $code[0].OpCode.Name -ne 'ldarg.0' -or
       $code[1].OpCode.Name -ne 'call' -or $code[1].Operand.FullName -ne 'System.Void UnityEngine.Networking.NetworkLobbyPlayer::OnDisable()' -or
       $code[2].Operand.Name -ne 'get_instance' -or $code.Where({$_.Operand.Name -eq 'Destroy'}).Count -ne 3){
        throw 'Missing lobby cleanup or unexpected game callback'
    }
    # Keep the new call and the actual Unity scene event. Skip other lobby work.
    $init=$player.Methods.Where({$_.Name -eq '.cctor'})[0].Body
    $init.Instructions.Clear()
    $init.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    while($code.Count -gt 2){$code.RemoveAt(2)}
    $disable.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $owner=$game.GetType('Brix.Transactions.Transactor')
    if(!$owner.Methods.Where({$_.Name -eq 'OnDestroy'}) -or $owner.Methods.Where({$_.Name -eq 'OnDisable'})){
        throw 'Expected final cleanup on Transactor.OnDestroy only'
    }
    foreach($signal in $game.GetType('Brix.Game.Network.NetworkSignal`1'),
                         $core.GetType('Brix.External.Signals.Signal`1'),
                         $core.GetType('Brix.External.Signals.SignalBase`1')){
        $init=$signal.Methods.Where({$_.Name -eq '.cctor'})[0].Body
        if($init.Instructions[$init.Instructions.Count-2].Operand.Name -ne 'logger'){throw 'Signal logger changed'}
        $init.Instructions.Clear()
        $init.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    }
    $core.Write("$test\Brix.Core.dll")
    $handle=$game.GetType('Brix.Game.Network.NetworkHandle`1')
    $ctor=$handle.Methods.Where({$_.Name -eq '.ctor' -and $_.Parameters[0].ParameterType.Name -eq 'NetworkLocator`1'})[0].Body
    $native=$ctor.Instructions.Where({$_.Operand.Name -eq 'get_gameObject'})[0]
    $ctor.GetILProcessor().InsertBefore($native,[Mono.Cecil.Cil.Instruction]::Create([Mono.Cecil.Cil.OpCodes]::Pop))
    $native.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldnull
    $native.Operand=$null
    $read=$handle.Methods.Where({$_.Name -eq 'OnAfterDeserialized'})[0].Body
    $component=$read.Instructions.Where({$_.Operand.Name -eq 'GetComponent'})[0]
    $stub=$probe.GetType('LocatorCleanup').Methods.Where({$_.Name -eq 'Receiver'})[0]
    $component.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
    $component.Operand=$game.ImportReference($stub)
    $game.Write("$test\$file")
} finally { $game.Dispose(); $core.Dispose(); $network.Dispose(); $probe.Dispose(); $resolver.Dispose() }
& "$test\LocatorCleanup.exe"
if($LASTEXITCODE){throw 'Locator cleanup test failed'}
