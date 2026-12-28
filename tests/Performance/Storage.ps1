param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Original is the manager's original/ directory. Managed is a patched test copy.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\storage-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','CastleStoryPlus'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\Storage.exe" $refs "$PSScriptRoot\Storage.cs"
if($LASTEXITCODE){throw 'Storage test compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\Storage.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
try {
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            # Do not initialize Unity loggers or signals for the stand-in components.
            foreach($type in 'Brix.Game.AI.Labor','Brix.Game.Components.Behavior','Brix.Game.Semantique.Recepteur'){
                $cctor=$game.GetType($type).Methods.Where({$_.Name -eq '.cctor'})[0]
                $cctor.Body.Instructions.Clear()
                $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            }
            $bindings=@{IsNullOrReleased='Missing';get_recepteur='Receiver';op_Implicit='Present'
                EuclidianDistance='Distance';PrincipaleOf='Resource';PickupBonus='Pickup';StorageBonus='Store'
                StoreDistanceBonusFor='Store';PickupDistanceBonus='Pickup'}
            $utility=$game.GetType('Brix.Game.AI.KnowledgeSpace.KnowledgeUtility')
            $methods=@($utility.Methods.Where({$_.Name -match '^(<Get)?(Storage|Pickup)Distance'}))
            $methods+=$game.GetType('Brix.Utils.Factories.GameObjectExtender').Methods.Where({
                $_.Name -eq 'WithRecepteur' -and $_.Parameters.Count -eq 4
            })
            foreach($method in $methods){
                foreach($ins in $method.Body.Instructions){
                    if($ins.Operand -isnot [Mono.Cecil.MethodReference]){continue}
                    $stub=$bindings[$ins.Operand.Name]
                    if(!$stub){continue}
                    if($kind -eq 'patched' -and $stub -in 'Store','Pickup' -and $ins.Operand.DeclaringType.Name -ne 'BoltSupply'){
                        throw "Lost Plus priority hook in $($method.Name)"
                    }
                    $ins.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
                    $ins.Operand=$game.ImportReference($probe.GetType('StorageProbe').Methods.Where({$_.Name -eq $stub})[0])
                }
            }
            $game.Write("$test\$file")
        } finally { $game.Dispose() }
        & "$test\Storage.exe" $kind
        if($LASTEXITCODE){throw "Storage probe failed ($kind)"}
    }
} finally { $probe.Dispose(); $resolver.Dispose() }
