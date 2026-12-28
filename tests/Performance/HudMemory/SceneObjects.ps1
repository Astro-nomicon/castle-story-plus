param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise the installed callbacks in an isolated managed test process.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\scene-objects-$([Guid]::NewGuid())").FullName
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net','CastleStoryPlus'){
    Copy-Item "$Managed\$name.dll" $test
}
$file='Assembly-CSharp-firstpass.dll'
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\$file",$reader)
try {
    # Objects created without the native engine share id zero. Use reference
    # equality in this copy so two distinct selectable objects stay distinct.
    $unity=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\UnityEngine.dll",$reader)
    try {
        $eq=$unity.GetType('UnityEngine.Object').Methods.Where({$_.Name -eq 'Equals' -and !$_.IsStatic})[0].Body
        $eq.Instructions.Clear()
        $il=$eq.GetILProcessor()
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_1)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ceq)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        $unity.Write("$test\UnityEngine.dll")
    } finally { $unity.Dispose() }
    # Skip native callbacks, logging and signal construction in this copy only.
    foreach($name in 'Brix.UI.GameSelector.UISelectable','Brix.Game.AI.Labor'){
        $body=$game.GetType($name).Methods.Where({$_.Name -eq '.cctor'})[0].Body
        $body.Instructions.Clear()
        $body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    }
    foreach($pair in @(
        @('Brix.UI.GameSelector.UIGameSelector','Unregister','Unhover','Unselect'),
        @('UIGameObserver/Bricktron','<Bricktron>m__0','ClearSignals'),
        @('UIGameObserver/Capturable','<Capturable>m__0','ClearSignals'),
        @('UIGameObserver/Projects','<Projects>m__0','ClearSignals'),
        @('TransformConstraint','OnDisable','OnDisable')
    )){
        $body=$game.GetType($pair[0]).Methods.Where({$_.Name -eq $pair[1]})[0].Body
        foreach($name in $pair[2..($pair.Count-1)]){
            $calls=$body.Instructions.Where({$_.Operand.Name -eq $name})
            if($calls.Count -ne 1){throw "Missing callback $name"}
            $calls[0].OpCode=[Mono.Cecil.Cil.OpCodes]::Pop
            $calls[0].Operand=$null
        }
    }
    $game.Write("$test\$file")
} finally { $game.Dispose(); $resolver.Dispose() }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /debug "/out:$test\SceneObjects.exe" "$PSScriptRoot\SceneObjects.cs"
if($LASTEXITCODE){throw 'Scene test compilation failed'}
& "$test\SceneObjects.exe"
if($LASTEXITCODE){throw 'Scene object cleanup failed'}
