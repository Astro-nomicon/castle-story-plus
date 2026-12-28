param([Parameter(Mandatory=$true)][string]$Original,[Parameter(Mandatory=$true)][string]$Managed)
# Exercise the real pooled nodes and sound branches. Replace native Unity
# lookups, Wwise delivery and scene-dependent static initializers in copies.
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot\..\..\..\build").Path
Add-Type -Path "$build\Mono.Cecil.dll"
$dst=(New-Item -ItemType Directory -Path "$build\tasks-$([guid]::NewGuid())").FullName
Get-ChildItem $Managed -Filter '*.dll' -File |Where-Object Name -NotIn 'Assembly-CSharp-firstpass.dll','mscorlib.dll','System.dll','System.Core.dll'|Copy-Item -Destination $dst
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$dst\Tasks.exe" "/r:$Managed\UnityEngine.dll" "/r:$Managed\Assembly-CSharp-firstpass.dll" "$PSScriptRoot\Tasks.cs"
if($LASTEXITCODE){throw 'Task test compilation failed'}
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$dst\Tasks.exe")
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
try{
 foreach($source in $Original,$Managed){
    $game=[Mono.Cecil.ModuleDefinition]::ReadModule("$source\Assembly-CSharp-firstpass.dll",$reader)
    try {
        $hooks=@{}
        foreach($fn in $probe.GetType('Tasks').Methods){$hooks[$fn.Name]=$game.ImportReference($fn)}
        $node=$game.GetType('Motus.Behavior.Node')
        $node.Methods.Remove($node.Methods.Where({$_.Name -eq '.cctor'})[0])|Out-Null
        $pool=$game.GetType('Motus.Behavior.PooledNode' + [char]96 + '1')
        $init=$pool.Methods.Where({$_.Name -eq '.cctor'})[0].Body.Instructions
        while($init[0].Offset -lt 0x19){$init.RemoveAt(0)}
        $sound=$game.GetType('Brix.Audio.SoundEngine')
        $init=$sound.Methods.Where({$_.Name -eq '.cctor'})
        if($init.Count){$sound.Methods.Remove($init[0])|Out-Null}
        $play=$sound.Methods.Where({$_.Name -eq '_Play'})[0]
        $end=$sound.NestedTypes.Where({$_.Name -like '<_Play>*'})[0].Methods.Where({$_.Name -eq '<>m__0'})[0]
        foreach($fn in $play,$end){
            foreach($i in $fn.Body.Instructions){
                if($i.OpCode.Name -notin 'call','callvirt'){continue}
                $name=switch($i.Operand.Name){
                    'GetComponent' {'Tracker'}
                    'op_Inequality' {'Different'}
                    'PostEvent' {if($i.Operand.Parameters.Count -eq 2){'Simple'}else{'Tracked'}}
                }
                if($name){$i.OpCode=[Mono.Cecil.Cil.OpCodes]::Call;$i.Operand=$hooks[$name]}
            }
        }
        $game.Write("$dst\Assembly-CSharp-firstpass.dll")
    } finally {$game.Dispose()}
    $mode=if($source -eq $Original){'before'}else{'after'}
    & "$dst\Tasks.exe" $mode
    if($LASTEXITCODE){throw "Tasks $mode failed"}
 }
} finally {$resolver.Dispose();$probe.Dispose()}
