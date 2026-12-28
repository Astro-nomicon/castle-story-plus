param([Parameter(Mandatory=$true)][string]$Managed)
# Exercise the real OnDestroy and injected helpers outside Unity on a private copy.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\pathcleanup-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\PathCleanup.exe" $refs "$PSScriptRoot\PathCleanup.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\PathCleanup.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\$file",$reader)
try {
    # Suppress scene loggers and signal registration. Preserve real scratch list constructors.
    foreach($name in 'Brix.Game.AI.PathUnroll','Brix.Game.AI.Location','Brix.Game.AI.SearchPathRequest','Brix.Game.AI.DestinationResolver','Brix.Pathfinding.Test.TerrainPathNode','Brix.Pathfinding.Test.TestPathfinding'){
        $init=$game.GetType($name).Methods.Where({$_.Name -eq '.cctor'})[0].Body
        if($name -eq 'Brix.Pathfinding.Test.TestPathfinding'){
            $init.Instructions.Clear()
            $init.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }else{
            if($init.Instructions[4].Operand.Name -ne 'logger'){throw 'Logger changed'}
            for($i=0;$i -lt 5;$i++){$init.Instructions.RemoveAt(0)}
        }
    }
    # Stand in for Unity subscribers. One case changes the singleton during Invoke.
    $body=$game.GetType('Brix.Pathfinding.Test.TestPathfinding').Methods.Where({$_.Name -eq 'OnDestroy'})[0].Body
    if($body.Instructions[2].Operand.Name -ne 'Invoke' -or
       $body.Instructions.Where({$_.Operand.Name -eq 'CspReleaseMap'}).Count -ne 9){throw 'Path cleanup patch missing'}
    $hook=$probe.GetType('PathCleanup').Methods.Where({$_.Name -eq 'Disconnected'})[0]
    $body.Instructions[2].OpCode=[Mono.Cecil.Cil.OpCodes]::Call
    $body.Instructions[2].Operand=$game.ImportReference($hook)
    $game.Write("$test\$file")
} finally { $game.Dispose(); $probe.Dispose(); $resolver.Dispose() }
& "$test\PathCleanup.exe"
if($LASTEXITCODE){throw 'Path cleanup test failed'}
