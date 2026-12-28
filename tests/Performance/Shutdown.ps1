param([Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
Add-Type -Path "$PSScriptRoot\..\..\build\Mono.Cecil.dll"

# Check the emitted DLL, including the branch target and exception region.
# Calling GC.ReRegisterForFinalize directly in the test would affect its own runtime.
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll")
$core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\mscorlib.dll")
try {
    $type=$game.GetType('Motus.Behavior.Sharer/ShareNode')
    $body=$type.Methods.Where({$_.Name -eq 'Finalize'})[0].Body
    $code=$body.Instructions
    $expected='ldarg.0 call call brtrue ldarg.0 call leave ldarg.0 call endfinally ret'
    if(($code.OpCode.Name -join ' ') -ne $expected){throw 'Unexpected ShareNode finalizer'}

    $getter=$core.GetType('System.Environment').Methods.Where({$_.Name -eq 'get_HasShutdownStarted'})[0]
    if(!$getter.IsStatic -or $code[2].Operand.FullName -ne $getter.FullName -or
       $code[2].Operand.DeclaringType.Scope.FullName -ne $core.Assembly.Name.FullName){
        throw 'Shutdown check must use the game runtime'
    }
    if($code[1].Operand.DeclaringType -ne $type -or $code[1].Operand.Name -ne 'Release' -or
       $code[5].Operand.FullName -ne 'System.Void System.GC::ReRegisterForFinalize(System.Object)' -or
       $code[3].Operand -ne $code[6]){
        throw 'Only shutdown should skip re-registration, and Release must always run'
    }
    $handler=$body.ExceptionHandlers[0]
    if($body.ExceptionHandlers.Count -ne 1 -or $handler.HandlerType -ne 'Finally' -or
       $handler.TryStart -ne $code[0] -or $handler.TryEnd -ne $code[7] -or
       $handler.HandlerStart -ne $code[7] -or $handler.HandlerEnd -ne $code[10] -or
       $code[6].Operand -ne $code[10] -or $code[8].Operand.FullName -ne 'System.Void System.Object::Finalize()'){
        throw 'Both paths must run the base finalizer'
    }
    'PASS ShareNode releases in both paths and only re-registers outside shutdown'
} finally {
    $game.Dispose()
    $core.Dispose()
}
