param([switch]$Map)
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot\..\..\build").Path
$root="$build\ballista-lab"
$m="$root\Castle Story_Data\Managed"
$file="$m\Assembly-CSharp-firstpass.dll"
if (Get-Process "Castle Story" -ErrorAction SilentlyContinue | Where-Object Path -eq "$root\Castle Story.exe") { throw "Close the test copy first" }
if (!(Test-Path "$m\CastleStoryPlus.dll")) { throw 'Expected a separate Plus test installation' }
$probe=if ($Map) {'MapProbe'} else {'BallistaProbe'}
if ($Map) {
    if (Get-ChildItem "$root\Info\Saves" -Force -ErrorAction SilentlyContinue) {throw "Use a fresh copy without saves"}
    $menu="$root\Info\Lua\LUI\Menus\GameMenu.lua"
    $text=Get-Content -LiteralPath $menu -Raw -Encoding UTF8
    $group=$text.IndexOf('if meta[k].groupId == 4 then')
    $at=$text.IndexOf('h.Highlight =',$group)
    if ($at -lt 0 -or $text.Contains('BallistaQA')) {throw 'Expected unmodified GameMenu in the test copy'}
    $trace='if meta[k].Name() == "Баллиста" or meta[k].Name() == "Ballista" then print("[Lab] menu-entry " .. meta[k].Name() .. " icon " .. tostring(meta[k].Icon())) BallistaQA = h.OnAction end'
}
$refs='mscorlib','System','System.Core','UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass','MoonSharp.Interpreter','Newtonsoft.Json' | ForEach-Object { "/r:$m\$_.dll" }
$sources=@("$PSScriptRoot\$probe.cs")
if ($Map) {
    $sources+="$PSScriptRoot\RackProbe.cs"
    $sources+="$PSScriptRoot\FireProbe.cs"
    $sources+="$PSScriptRoot\AutoFireProbe.cs"
    $sources+="$PSScriptRoot\BoltProbe.cs"
    $refs+="/r:$m\CastleStoryPlus.dll"
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /nostdlib /noconfig "/out:$m\$probe.dll" $refs $sources
if ($LASTEXITCODE) {throw 'Probe failed to compile'}
Add-Type -Path "$build\Mono.Cecil.dll"
$opts=[Mono.Cecil.ReaderParameters]::new()
$opts.AssemblyResolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$opts.AssemblyResolver.AddSearchDirectory($m)
$a=[Mono.Cecil.ModuleDefinition]::ReadModule([IO.MemoryStream]::new([IO.File]::ReadAllBytes($file)),$opts)
$b=[Mono.Cecil.ModuleDefinition]::ReadModule("$m\$probe.dll")
try {
    $loop=$a.GetType('Brix.Utils.Factories.FactoryLoader/<WaitForFactoriesLoaded>c__Iterator2').Methods | Where-Object Name -eq MoveNext
    if (!($loop.Body.Instructions | Where-Object { $_.Operand -like "*Ballista::Register()*" })) {throw "Expected current Plus build"}
    if ($a.AssemblyReferences | Where-Object { $_.Name -in "BallistaProbe","MapProbe","Lab" }) {throw "Probe already installed"}
    if ($Map) {
        $fn=$a.ImportReference(($b.GetType('MapProbe').Methods | Where-Object Name -eq Boot))
        $method=$a.GetType('Brix.UI.MainMenu.MainMenuMusic').Methods | Where-Object Name -eq Start
        $il=$method.Body.GetILProcessor()
        $il.InsertBefore($method.Body.Instructions[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$fn))
        $fn=$a.ImportReference(($b.GetType('MapProbe').Methods | Where-Object Name -eq Capture))
        $method=$a.GetType('Brix.Lua.BrixScriptLoader').Methods | Where-Object Name -like '*.LoadFile'
        $il=$method.Body.GetILProcessor()
        $start=$method.Body.Instructions[0]
        $il.InsertBefore($start,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_1))
        $il.InsertBefore($start,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_2))
        $il.InsertBefore($start,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$fn))
        $fn=$a.ImportReference(($b.GetType('MapProbe').Methods | Where-Object Name -eq Picked))
        $method=$a.GetType('Brix.Input.Picking').Methods | Where-Object Name -eq SetBlueprintInPicker
        $il=$method.Body.GetILProcessor()
        $start=$method.Body.Instructions[0]
        $il.InsertBefore($start,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0))
        $il.InsertBefore($start,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$fn))
        [IO.File]::WriteAllText($menu,$text.Insert($at,$trace+[Environment]::NewLine))
    } else {
        $method=$a.GetType('Brix.Game.Utils.BlueprintMapper').Methods | Where-Object Name -eq GenerateAssetKeyMappings
        $il=$method.Body.GetILProcessor()
        $ret=$method.Body.Instructions[-1]
        $verify=$a.ImportReference(($b.GetType('BallistaProbe').Methods | Where-Object Name -eq Verify))
        $il.InsertBefore($ret,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0))
        $il.InsertBefore($ret,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$verify))
    }
    $a.Write($file)
} finally { $a.Dispose(); $b.Dispose() }
