param([Parameter(Mandatory=$true)][string]$Original,
      [Parameter(Mandatory=$true)][string]$Managed)
# Execute both versions of DestinationIterator on private copies. Count actual
# entries into Path's boxing getter, not bytes allocated by a different runtime.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$test=(New-Item -ItemType Directory -Path "$repo\build\pathcheck-$([Guid]::NewGuid())").FullName
$file='Assembly-CSharp-firstpass.dll'
foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','log4net'){
    Copy-Item "$Managed\$name.dll" $test
}
$refs='UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass' |
    ForEach-Object {"/r:$Managed\$_.dll"}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$test\PathMemory.exe" $refs "$PSScriptRoot\PathMemory.cs"
if($LASTEXITCODE){throw 'Probe compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$test\PathMemory.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
try {
    foreach($kind in 'original','patched'){
        $from=if($kind -eq 'original'){$Original}else{$Managed}
        $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$from\$file",$reader)
        try {
            # The scene logger requires an initialized player.
            $init=$game.GetType('Brix.Game.AI.WalkNode').Methods.Where({$_.Name -eq '.cctor'})[0].Body
            $init.Instructions.Clear()
            $init.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            $getter=$game.GetType('Brix.Game.AI.Path').Methods.Where({$_.Name -eq 'get_NodesEnumerator'})[0].Body
            if($getter.Instructions.Where({$_.OpCode.Code -eq 'Box'}).Count -ne 1){throw 'Unexpected getter'}
            $hook=$game.ImportReference($probe.GetType('PathMemory').Methods.Where({$_.Name -eq 'Box'})[0])
            $getter.GetILProcessor().InsertBefore($getter.Instructions[0],[Mono.Cecil.Cil.Instruction]::Create([Mono.Cecil.Cil.OpCodes]::Call,$hook))
            $game.Write("$test\$file")
        } finally { $game.Dispose() }
        & "$test\PathMemory.exe" $kind
        if($LASTEXITCODE){throw "Path probe failed ($kind)"}
    }
} finally { $probe.Dispose(); $resolver.Dispose() }
