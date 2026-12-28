param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise the patched OnDestroy methods outside Unity on a private copy.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\visioncleanup-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\VisionCleanup.exe" $refs "$PSScriptRoot\VisionCleanup.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\VisionCleanup.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\$file",$reader)
try {
    $vision=$game.GetType('Brix.Game.SharedFactionVision')
    $awake=$vision.Methods.Where({$_.Name -eq 'Awake'})[0].Body.Instructions
    if($awake.Where({$_.Operand.Name -eq 'DisconnectWhen'}).Count -ne 2){throw 'Vision disconnect patch missing'}
    foreach($type in $vision,$game.GetType('Brix.Game.Faction')){
        $init=$type.Methods.Where({$_.Name -eq '.cctor'})[0].Body
        $init.Instructions.Clear()
        $init.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        # Stand in for Unity's base destruction signals. Preserve Remove and all cleanup.
        $body=$type.Methods.Where({$_.Name -eq 'OnDestroy'})[0].Body.Instructions
        if($body[1].Operand.Name -ne 'OnDestroy'){throw 'Base destruction changed'}
        $callback=$probe.GetType('VisionCleanup').Methods.Where({$_.Name -eq 'Before'+$type.Name})[0]
        $body[1].Operand=$game.ImportReference($callback)
    }
    $game.Write("$test\$file")
} finally { $game.Dispose(); $probe.Dispose(); $resolver.Dispose() }
& "$test\VisionCleanup.exe"
if($LASTEXITCODE){throw 'Vision cleanup test failed'}
