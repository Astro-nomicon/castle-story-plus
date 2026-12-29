param(
    [string]$Game='D:\SteamLibrary\steamapps\common\Castle Story',
    [Parameter(Mandatory=$true)][string]$Built,
    [switch]$Save,
    [switch]$Pings
)
# Prepare a disposable player. Built contains the three DLLs after CspPatch.Build.
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot\..\..\build").Path
if($Save -and $Pings){throw 'Choose one test'}
$lab=if($Pings){"$build\ping-lab"}elseif($Save){"$build\forest-save-lab"}else{"$build\forest-lab"}
$root="$lab\player"
if(!(Test-Path -LiteralPath $root)){
    New-Item -ItemType Directory -Path "$root\Info\Saves","$root\Info\UserSettings","$root\Info\UGC" | Out-Null
    if((Get-Item $lab).LinkType -or (Get-Item $root).LinkType){throw 'Unexpected link'}
    Set-Content -LiteralPath "$root\forest.lab" -Value 'Plus offline forest test' -Encoding ascii
    Copy-Item -LiteralPath "$Game\Castle Story.exe" -Destination $root
    $data=New-Item -ItemType Directory -Path "$root\Castle Story_Data"
    Get-ChildItem -LiteralPath "$Game\Castle Story_Data" -Exclude '*.log','output_log.txt' |
        Copy-Item -Destination $data.FullName -Recurse
    foreach($dir in 'Checksum','Languages','Livre','Lua','Maps'){
        Copy-Item -LiteralPath "$Game\Info\$dir" -Destination "$root\Info" -Recurse
    }
    Get-ChildItem "$Game\Info" -File | Where-Object Name -notin 'stats.json','test_result.txt','DebugLaunchSettings.txt' |
        Copy-Item -Destination "$root\Info"
}
if((Get-Item $lab).LinkType -or (Get-Item $root).LinkType -or
   (Get-Content "$root\forest.lab") -ne 'Plus offline forest test' -or
   (Get-ChildItem $root -Recurse -Attributes ReparsePoint -Force | Select-Object -First 1) -or
   (Get-ChildItem "$root\Info\Saves" -Force) -or (Get-Process 'Castle Story' -ErrorAction SilentlyContinue)){
    throw 'Only an idle lab with no saves is supported'
}
$lua='Info\Lua\Gamemodes\sandbox\serverside.lua'
$server=[IO.File]::ReadAllText("$Game\$lua").Replace('spawnPoint = table.remove(spawnPoints, math.random(#spawnPoints))',
    'local spawnPoint = {position=Vector3.New(608,144,435)}').Replace('for i = 1, sv_Settings.startingWorkersCount do','for i = 1, 3 do')
if(!$server.Contains('local spawnPoint = {position=') -or !$server.Contains('for i = 1, 3 do')){throw 'Wrong sandbox version'}
[IO.File]::WriteAllText("$root\$lua",$server)
$client='Info\Lua\Gamemodes\sandbox\clientside.lua'
$script=[IO.File]::ReadAllText("$Game\$client") -replace '(?m)^[ \t]*ShowIntroDialog\(\)[ \t]*\r?$',''
[IO.File]::WriteAllText("$root\$client",$script)
$m="$root\Castle Story_Data\Managed"
foreach($file in 'Assembly-CSharp-firstpass.dll','CastleStoryPlus.dll','UnityEngine.Networking.dll'){
    Copy-Item -LiteralPath "$Built\$file" -Destination $m -Force
}
$refs='mscorlib','System','System.Core','UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass','MoonSharp.Interpreter','Newtonsoft.Json','CastleStoryPlus' |
    ForEach-Object { "/r:$m\$_.dll" }
$class=if($Save){'ForestSaveProbe'}else{'ForestProbe'}
$sources=if($Save){"$PSScriptRoot\ForestSaveProbe.cs","$PSScriptRoot\ForestLoopback.cs"}else{"$PSScriptRoot\ForestProbe.cs","$PSScriptRoot\ForestGrowthProbe.cs","$PSScriptRoot\ForestSoilProbe.cs","$PSScriptRoot\RouteProbe.cs"}
if($Pings){
    $class='PingProbe'
    $sources=Get-ChildItem "$PSScriptRoot\..\Pings\*.cs" -File | Select-Object -ExpandProperty FullName
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /optimize+ /nostdlib /noconfig "/out:$m\ForestProbe.dll" $refs "/r:$m\UnityEngine.UI.dll" $sources
if($LASTEXITCODE){throw 'Test probe compile failed'}
Add-Type -Path "$build\Mono.Cecil.dll"
$file="$m\Assembly-CSharp-firstpass.dll"
$options=[Mono.Cecil.ReaderParameters]::new()
$options.AssemblyResolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$options.AssemblyResolver.AddSearchDirectory($m)
$a=[Mono.Cecil.ModuleDefinition]::ReadModule([IO.MemoryStream]::new([IO.File]::ReadAllBytes($file)),$options)
$probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$m\ForestProbe.dll")
try {
    $boot=$a.ImportReference($probe.GetType($class).Methods.Where({$_.Name -eq 'Boot'})[0])
    $il=$a.GetType('Brix.UI.MainMenu.MainMenuMusic').Methods.Where({$_.Name -eq 'Start'})[0].Body.GetILProcessor()
    $il.InsertBefore($il.Body.Instructions[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$boot))
    $a.Write($file)
    if($Pings){
        # Feed keys and mouse coordinates only to the two tested handlers.
        $path="$m\CastleStoryPlus.dll"
        $plus=[Mono.Cecil.ModuleDefinition]::ReadModule([IO.MemoryStream]::new([IO.File]::ReadAllBytes($path)),$options)
        try {
            foreach($type in 'MapPings','BricktronGroups'){
                $tick=$plus.GetType($type).Methods.Where({$_.Name -eq 'Tick'})[0]
                foreach($call in $tick.Body.Instructions.Where({$_.Operand.DeclaringType.FullName -eq 'UnityEngine.Input'})){
                    $stub=$probe.GetType($class).Methods.Where({$_.Name -eq $call.Operand.Name})
                    if($stub.Count -ne 1){throw "Missing test input for $($call.Operand)"}
                    $call.Operand=$plus.ImportReference($stub[0])
                }
            }
            $plus.Write($path)
        } finally { $plus.Dispose() }
    }
}finally{$probe.Dispose();$a.Dispose();$options.AssemblyResolver.Dispose()}
"$class ready"
