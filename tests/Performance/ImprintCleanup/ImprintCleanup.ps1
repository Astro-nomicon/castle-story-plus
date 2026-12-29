param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise real Brix.Core registry, destroy signals and OnDestroy implementations.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\imprint-unload\$([Guid]::NewGuid())").FullName
$libs='UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net','CastleStoryPlus'
foreach($name in $libs){Copy-Item "$Managed\$name.dll" $test}
$refs=$libs|ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\ImprintProbe.exe" $refs "$PSScriptRoot\ImprintCleanup.cs"
if($LASTEXITCODE){throw 'Imprint probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\ImprintProbe.exe")
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Brix.Core.dll",$reader)
$runtime=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\CastleStoryPlus.dll",$reader)
try {
    $shutdown=$game.GetType('Brix.Utils.ApplicationQuitter').Methods.Where({$_.Name -eq 'DestroyEverything'})[0].Body.Instructions
    if($shutdown[0].Operand.FullName -ne 'System.Void ImprintCleanup::Watch()'){throw 'Missing quit hook'}
    $start=$game.GetType('Brix.Engine.Architecte').Methods.Where({$_.Name -eq 'Start'})[0].Body.Instructions
    if($start.Operand.FullName -contains 'System.Void ImprintCleanup::Watch()'){throw 'Unexpected per-map subscription'}
    # Skip initialization of loggers, the expression compiler and native Unity state.
    foreach($name in 'Brix.Components.BrixComponentPoco','Brix.Utils.Logging.BrixLoggerConfigurator'){
        $type=$core.GetType($name)
        foreach($init in $type.Methods.Where({$_.Name -eq '.cctor' -or $_.Name -eq 'Configure'})){
            $init.Body=[Mono.Cecil.Cil.MethodBody]::new($init)
            $init.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    $bindings=@{op_Implicit='Alive';op_Inequality='Different';get_gameObject='Owner';FindObjectsOfTypeAll='FindAll';get_name='Name'}
    $singleton=$core.GetType('Brix.Components.BrixSingleton'+[char]96+'1')
    $methods=@($runtime.GetType('ImprintCleanup').Methods)+@($singleton.Methods.Where({$_.Name -eq 'OnDestroy'}))
    foreach($method in $methods){
        foreach($op in $method.Body.Instructions){
            if($op.Operand -isnot [Mono.Cecil.MethodReference]){continue}
            if($op.Operand.DeclaringType.Namespace -ne 'UnityEngine'){continue}
            $name=$bindings[$op.Operand.Name]
            if(!$name){continue}
            $op.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $op.Operand=$method.Module.ImportReference($probe.GetType('ImprintProbe').Methods.Where({$_.Name -eq $name})[0])
        }
    }
    $runtime.Write("$test\CastleStoryPlus.dll")
    $core.Write("$test\Brix.Core.dll")
} finally {
    $runtime.Dispose()
    $core.Dispose()
    $game.Dispose()
    $probe.Dispose()
    $resolver.Dispose()
}
& "$test\ImprintProbe.exe"
if($LASTEXITCODE){throw 'Imprint cleanup test failed'}
