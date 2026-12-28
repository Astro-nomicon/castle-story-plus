param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Execute both versions of UpdateVisionArray. Replace Unity scene access in
# private copies and compare the entire shader/minimap buffer, including zeros.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\fog-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Fog.exe" $refs "$PSScriptRoot\Fog.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Fog.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
function Set-SceneCalls($method) {
    $bindings=@{'Camera.get_main'='MainCamera';'Component.get_transform'='TransformOf'
        'Transform.get_position'='Position';'Object.op_Equality'='Missing';'Vector3.get_magnitude'='Distance'}
    foreach($ins in $method.Body.Instructions){
        if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
        $stub=$bindings["$($ins.Operand.DeclaringType.Name).$($ins.Operand.Name)"]
        if(!$stub){continue}
        $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
        $ins.Operand=$method.Module.ImportReference($probe.GetType('FogProbe').Methods.Where({$_.Name -eq $stub})[0])
    }
}
try {
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            foreach($type in 'LocalFactionVision','UpdatableNetworkGameComponent'){
                $init=$game.GetType("Brix.Game.Components.$type").Methods.Where({$_.Name -eq '.cctor'})[0]
                $init.Body=[Mono.Cecil.Cil.MethodBody]::new($init)
                $init.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            }
            $fn=$game.GetType('FogOfWarRenderer').Methods.Where({$_.Name -eq 'PopulateVisionArray'})[0]
            if($kind -eq 'original'){
                Set-SceneCalls $fn
            } else {
                if(!$fn.Body.Instructions.Where({$_.Operand.DeclaringType.Name -eq 'FogVision'})){throw 'Missing fog hook'}
                $plus=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\CastleStoryPlus.dll",$reader)
                try {
                    Set-SceneCalls $plus.GetType('FogVision').Methods.Where({$_.Name -eq 'Populate'})[0]
                    $plus.Write("$test\CastleStoryPlus.dll")
                } finally { $plus.Dispose() }
            }
            $game.Write("$test\$file")
        } finally { $game.Dispose() }
        & "$test\Fog.exe" $kind "$test\$kind.bin"
        if($LASTEXITCODE){throw "Fog probe failed ($kind)"}
    }
    if((Get-FileHash "$test\original.bin").Hash -ne (Get-FileHash "$test\patched.bin").Hash){throw 'Different vision arrays'}
    'PASS identical counts and all 128 vectors, including cleared slots'
} finally { $probe.Dispose(); $resolver.Dispose() }
