param(
    [string]$Game='D:\SteamLibrary\steamapps\common\Castle Story',
    [string]$Baseline='release-1.2.0\base',
    [string]$Candidate='plus-test-1.2.7\base',
    [string]$Name='match-stage7',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$BaselineVersion='1.2.0',
    [switch]$BaselineOnly,
    [switch]$Refresh,
    [switch]$Memory,
    [switch]$FrameCheck,
    [switch]$WithTransport,
    [switch]$Sections,
    [switch]$Heap,
    [switch]$Inventory,
    [switch]$Cycles,
    [switch]$Groups,
    [switch]$GroupSave,
    [switch]$Loopback,
    [switch]$Rts,
    [switch]$MenuExit,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$CandidateVersion,
    [switch]$NatureOnly
)
# Create disposable, offline Windows player copies. Neither reference installation
# nor the Steam installation receives the temporary DLL or the sandbox changes.
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot\..\..\..\build").Path
if($MenuExit){
    $Rts=$true
    $localBuild=$null
    if($PSBoundParameters.ContainsKey('Candidate')){
        $localBuild=(Resolve-Path "$build\$Candidate\Castle Story_Data\Managed").Path
        if(!$localBuild.StartsWith("$build\",[StringComparison]::OrdinalIgnoreCase)){throw 'Use a candidate in build/'}
    }
}
if($Inventory){$Heap=$true}
if($WithTransport -and !$FrameCheck){throw 'Use -WithTransport with -FrameCheck'}
if($Sections -and !$FrameCheck){throw 'Use -Sections with -FrameCheck'}
if($NatureOnly -and (!$BaselineOnly -or !$PSBoundParameters.ContainsKey('Name') -or
    $FrameCheck -or $Memory -or $Heap -or $Groups -or $Cycles -or $GroupSave -or $Rts -or $Loopback)){
    throw 'Use -NatureOnly with -BaselineOnly and a separate -Name'
}
if($CandidateVersion -and (!($FrameCheck -or $Memory) -or !$PSBoundParameters.ContainsKey('BaselineVersion') -or !$PSBoundParameters.ContainsKey('Name'))){
    throw 'Use -FrameCheck or -Memory with -Name <new lab> -BaselineVersion <version> -CandidateVersion <version>'
}
if($Rts -and $Loopback){throw 'Choose either RTS or Loopback'}
if($Loopback -or $Rts){$GroupSave=$true}
if($GroupSave){$Groups=$true}
if(([int][bool]$Memory+[int][bool]$FrameCheck+[int][bool]$Heap+[int][bool]$Cycles+[int][bool]$Groups) -gt 1){throw 'Choose one measurement mode'}
if($Groups){
    if(!$PSBoundParameters.ContainsKey('Name')){$Name='match-groups'}
    $Baseline='plus-test-1.2.11\base'
    $BaselineVersion='1.2.11'
    $BaselineOnly=$true
    if($GroupSave){
        $Name='match-group-save'
        $Baseline='plus-test-1.2.12\base'
        $BaselineVersion='1.2.12'
        if($Rts){
            $Name='match-rts-exit'
            if($MenuExit){$Name='match-menu-exit'}
            $Baseline='release-1.4.2\base'
            $BaselineVersion='1.4.2'
        }
        if($Loopback){
            $Name='match-loopback'
            $Baseline='release-1.3.0\base'
            $BaselineVersion='1.3.0'
        }
    }
}elseif($Cycles){
    if(!$PSBoundParameters.ContainsKey('Name')){$Name='match-cycles'}
    $Baseline='plus-test-1.2.9\base'
    $Candidate='plus-test-1.2.10\base'
    $BaselineVersion='1.2.9'
}elseif($Heap){
    if(!$PSBoundParameters.ContainsKey('Name')){$Name=if($Inventory){'match-inventory'}else{'match-heap'}}
    $Baseline='plus-test-1.2.8\base'
    $Candidate='plus-test-1.2.9\base'
    $BaselineVersion='1.2.8'
}elseif($CandidateVersion){
    if(!$PSBoundParameters.ContainsKey('Baseline')){$Baseline="release-$BaselineVersion\base"}
    if(!$PSBoundParameters.ContainsKey('Candidate')){$Candidate="release-$CandidateVersion\base"}
}elseif($Memory -or $FrameCheck){
    if(!$PSBoundParameters.ContainsKey('Name')){$Name=if($Memory){'match-memory'}else{'match-capped'}}
    $Baseline='plus-test-1.2.7\base'
    $Candidate='plus-test-1.2.8\base'
    $BaselineVersion='1.2.7'
}elseif($BaselineVersion -in '1.2.7','1.2.8','1.2.9'){throw 'Choose -Memory, -FrameCheck, -Heap or -Cycles'}
if($Name -notmatch '^match-[a-zA-Z0-9_-]+$'){throw 'Invalid lab name'}
$lab=Join-Path $build $Name
if(!$Refresh){
    if(Test-Path -LiteralPath $lab){throw 'Use a new name or -Refresh for existing test copies'}
    New-Item -ItemType Directory -Path "$lab\results" | Out-Null
    Set-Content -LiteralPath "$lab\match.lab" -Value 'Plus offline benchmark'
    Set-Content -LiteralPath "$lab\results\baseline.txt" -Value $BaselineVersion -Encoding ascii
    if($CandidateVersion){Set-Content -LiteralPath "$lab\results\candidate.txt" -Value $CandidateVersion -Encoding ascii}
    if($BaselineOnly -and $FrameCheck){Set-Content -LiteralPath "$lab\results\single.txt" -Value 'A' -Encoding ascii}
    if($FrameCheck -or ($CandidateVersion -and $Memory)){Set-Content -LiteralPath "$lab\results\cap.txt" -Value 60 -Encoding ascii}
    if($CandidateVersion -and $Memory){Set-Content -LiteralPath "$lab\results\profile.txt" -Value "allocations" -Encoding ascii}
    if($Heap){Set-Content -LiteralPath "$lab\results\heap.txt" -Value $(if($Inventory){'inventory'}else{'heap'}) -Encoding ascii}
}
if((Get-Content -LiteralPath "$lab\match.lab") -ne 'Plus offline benchmark'){throw 'Invalid lab'}
$capped=$FrameCheck -or ($CandidateVersion -and $Memory)
if($capped -ne (Test-Path "$lab\results\cap.txt") -or
   ($CandidateVersion -and $Memory) -ne (Test-Path "$lab\results\profile.txt")){throw 'Wrong lab mode'}
if([bool]$Heap -ne (Test-Path "$lab\results\heap.txt")){throw 'Wrong heap lab'}
if((Test-Path "$lab\results\baseline.txt") -and (Get-Content "$lab\results\baseline.txt") -ne $BaselineVersion){throw 'Use a fresh lab to change baseline'}
$candidateTag="$lab\results\candidate.txt"
if([bool]$CandidateVersion -ne (Test-Path -LiteralPath $candidateTag) -or
   ($CandidateVersion -and (Get-Content -LiteralPath $candidateTag) -ne $CandidateVersion)){throw 'Use a fresh lab to change candidate'}
Add-Type -Path "$build\Mono.Cecil.dll"
if($Heap -and ((Get-Content "$lab\results\heap.txt") -eq 'inventory') -ne [bool]$Inventory){throw 'Wrong heap mode'}
if($Memory -or $Inventory){
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/r:$build\Mono.Cecil.dll" "/out:$build\Sites.exe" "$PSScriptRoot\Sites.cs"
    if($LASTEXITCODE){throw 'Memory profiler compile failed'}
}
function Write-Sandbox($root) {
    $src="$Game\Info\Lua\Gamemodes\sandbox"
    $dst="$root\Info\Lua\Gamemodes\sandbox"
    $server=[IO.File]::ReadAllText("$src\serverside.lua")
    $client=[IO.File]::ReadAllText("$src\clientside.lua")
    $server=$server.Replace('Rules.ToggleFog(false)','Rules.ToggleFog(true)').
        Replace('spawnPoint = table.remove(spawnPoints, math.random(#spawnPoints))','local spawnPoint = {position=Vector3.New(608,144,435)}').
        Replace('faction.GatherPoint = Random.VoxelAround(spawnPoint.position)','faction.GatherPoint = Vector3.New(608,144,439)').
        Replace('for i = 1, sv_Settings.startingWorkersCount do','for i = 0, 99 do').
        Replace('fy_Bricktron:New(faction, Random.VoxelAround(spawnPoint.position))',@'
local col = i % 10
          local x = 594 + 2 * col
          if col >= 5 then x = x + 6 end
          fy_Bricktron:New(faction, Vector3.New(x,144,425+2*math.floor(i/10)))
'@)
    if(!$server.Contains('local col = i % 10') -or !$server.Contains('for i = 0, 99 do') -or
       !$server.Contains('local spawnPoint = {position=') -or !$server.Contains('ToggleFog(true)')){throw 'Unexpected sandbox scripts'}
    if($Rts){
        $server=$server.Replace('for i = 0, 99 do',"fy_HarvestProject:New(faction, Vector3.New(604,144,435))`n          for i = 0, 99 do")
    }
    if($Cycles){
        # Either map has a known player marker on a plateau. Pick it without relying on marker order.
        $server=$server.Replace('local spawnPoint = {position=Vector3.New(608,144,435)}',@'
local spawnPoint
        for _,marker in ipairs(spawnPoints) do
          local x = marker.position.x
          if x == 608 or x == 438 then spawnPoint = marker end
        end
        local origin = spawnPoint.position
'@).Replace('Vector3.New(608,144,439)','Vector3.New(origin.x,origin.y,origin.z+4)').
            Replace('local x = 594 + 2 * col','local x = origin.x - 14 + 2 * col').
            Replace('Vector3.New(x,144,425+2*math.floor(i/10))','Vector3.New(x,origin.y,origin.z-10+2*math.floor(i/10))')
    }
    $client=$client.Replace('Rules.bricktronCap = sv_Settings.bricktronCap','Rules.bricktronCap = 100').
        Replace('Skybox.dayPause = sv_Settings.pauseTimeOfDay','Skybox.dayPause = true') -replace '(?m)^\s*ShowIntroDialog\(\)\s*$',''
    [IO.File]::WriteAllText("$dst\serverside.lua",$server)
    [IO.File]::WriteAllText("$dst\clientside.lua",$client)
}
foreach($side in 'A','B'){
    if($BaselineOnly -and $side -eq 'B'){continue}
    $root="$lab\$side"
    $source=if($side -eq 'A'){$Baseline}else{$Candidate}
    $source=Join-Path $build $source
    $installed=Get-Content -LiteralPath "$source\CastleStoryMods\dll\castle_story_plus\.csp.json" -Raw|ConvertFrom-Json
    $expected=if($side -eq 'A'){$BaselineVersion}elseif($CandidateVersion){$CandidateVersion}elseif($Cycles){'1.2.10'}elseif($Heap){'1.2.9'}elseif($Memory -or $FrameCheck){'1.2.8'}else{'1.2.7'}
    if($installed.disabled -or $installed.version -ne $expected){throw "Expected enabled $expected"}
    if(Get-Process 'Castle Story' -ErrorAction SilentlyContinue|Where-Object Path -eq "$root\Castle Story.exe"){throw 'Test copy is busy'}
    if(!(Test-Path -LiteralPath $root)){
        New-Item -ItemType Directory -Path "$root\Info\Saves","$root\Info\UserSettings","$root\Info\UGC" | Out-Null
        Copy-Item -LiteralPath "$Game\Castle Story.exe" -Destination $root
        New-Item -ItemType Directory -Path "$root\Castle Story_Data" | Out-Null
        Get-ChildItem -LiteralPath "$Game\Castle Story_Data" | Where-Object Name -ne 'output_log.txt' |
            Copy-Item -Destination "$root\Castle Story_Data" -Recurse
        foreach($dir in 'Checksum','Languages','Livre','Lua','Maps'){
            Copy-Item -LiteralPath "$Game\Info\$dir" -Destination "$root\Info" -Recurse
        }
        Get-ChildItem "$Game\Info" -File | Where-Object Name -notin 'stats.json','test_result.txt','DebugLaunchSettings.txt' |
            Copy-Item -Destination "$root\Info"
    }
    if((Get-Item $lab).LinkType -or (Get-Item $root).LinkType -or
       (Get-ChildItem $root -Recurse -Attributes ReparsePoint | Select-Object -First 1)){throw 'Only isolated copies are supported'}
    if(Get-ChildItem "$root\Info\Saves" -Force){throw 'Test directory contains saves'}
    Write-Sandbox $root
    $m="$root\Castle Story_Data\Managed"
    foreach($name in 'Assembly-CSharp-firstpass.dll','CastleStoryPlus.dll','UnityEngine.Networking.dll'){
        $dll="$source\Castle Story_Data\Managed\$name"
        if((Get-FileHash $dll).Hash -ne $installed.hashes."built/$name"){throw "Wrong build for $name"}
        if($MenuExit -and $localBuild){$dll="$localBuild\$name"}
        Copy-Item -LiteralPath $dll -Destination $m -Force
    }
    $refs='mscorlib','System','System.Core','UnityEngine','UnityEngine.Networking','Brix.Core','brix-common','Assembly-CSharp-firstpass','MoonSharp.Interpreter','Newtonsoft.Json' |
        ForEach-Object { "/r:$m\$_.dll" }
    if($Memory){$refs+='/define:MEMORY'}
    if($Sections){$refs+='/define:SECTIONS',"$PSScriptRoot\FrameSections.cs"}
    if($WithTransport){$refs+='/define:CHECK_TRANSPORT','/define:RTS',"/r:$m\CastleStoryPlus.dll","$PSScriptRoot\..\..\Network\Loopback.cs"}
    if($capped -or $Heap){$refs+='/define:CAPPED'}
    if($Heap){$refs+='/define:HEAP'}
    if($Inventory){
        Copy-Item "$source\Castle Story_Data\Managed\Brix.Core.dll" $m -Force
        $refs+='/define:INVENTORY'
    }
    $script=if($NatureOnly){'NatureProbe.cs'}elseif($GroupSave){'GroupSaveProbe.cs'}elseif($Groups){'GroupProbe.cs'}elseif($Cycles){'CycleProbe.cs'}else{'MatchProbe.cs'}
    if($GroupSave){$refs+="/r:$m\UnityEngine.UI.dll"}
    if($Rts){$refs+='/define:RTS',"/r:$m\CastleStoryPlus.dll","$PSScriptRoot\..\..\Network\Loopback.cs"}
    if($MenuExit){$refs+='/define:MENU_EXIT'}
    if($Loopback){$refs+='/define:LOOPBACK',"/r:$m\CastleStoryPlus.dll","$PSScriptRoot\..\..\Network\Loopback.cs"}
    if($Cycles){$refs+="$PSScriptRoot\BridgeCheck.cs"}
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /optimize+ /nostdlib /noconfig "/out:$m\MatchProbe.dll" $refs "$PSScriptRoot\$script"
    if($LASTEXITCODE){throw 'Match probe failed to compile'}
    $file="$m\Assembly-CSharp-firstpass.dll"
    $opts=[Mono.Cecil.ReaderParameters]::new()
    $opts.AssemblyResolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
    $opts.AssemblyResolver.AddSearchDirectory($m)
    $a=[Mono.Cecil.ModuleDefinition]::ReadModule([IO.MemoryStream]::new([IO.File]::ReadAllBytes($file)),$opts)
    $probe=[Mono.Cecil.ModuleDefinition]::ReadModule("$m\MatchProbe.dll")
    try {
        $boot=$a.ImportReference($probe.GetType('MatchProbe').Methods.Where({$_.Name -eq 'Boot'})[0])
        $il=$a.GetType('Brix.UI.MainMenu.MainMenuMusic').Methods.Where({$_.Name -eq 'Start'})[0].Body.GetILProcessor()
        $il.InsertBefore($il.Body.Instructions[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$boot))
        if($MenuExit){
            # A hidden player has no main window handle. Keep the entire scene
            # teardown and replace only the final OS window-close request.
            $close=$a.GetType('Brix.Utils.CloseMainWindow/<Start>c__Iterator0').Methods.Where({$_.Name -eq 'MoveNext'})[0].Body
            $call=$close.Instructions.Where({$_.Operand.FullName -eq 'System.Boolean System.Diagnostics.Process::CloseMainWindow()'})
            if($call.Count -ne 1){throw 'Expected one final window-close request'}
            $call[0].OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $call[0].Operand=$a.ImportReference($probe.GetType('MatchProbe').Methods.Where({$_.Name -eq 'CloseHiddenWindow'})[0])
        }
        if($Heap){
            $record=$a.ImportReference($probe.GetType('MatchProbe').Methods.Where({$_.Name -eq 'RecordBatch'})[0])
            $pool=$a.GetType('Brix.Engine.Environment.NaturePooler')
            foreach($builder in $pool.Methods.Where({$_.Name -eq 'GetCombinedMesh'})){
                $il=$builder.Body.GetILProcessor()
                $store=$il.Body.Instructions[$il.Body.Instructions.Count-3]
                if($store.Operand.Name -ne 'set_Item'){throw 'Missing mesh cache insertion'}
                $il.InsertBefore($store,$il.Create([Mono.Cecil.Cil.OpCodes]::Dup))
                $il.InsertBefore($store,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$record))
            }
        }
        $a.Write($file)
        if($Groups){
            # Only replace the keyboard source in the disposable player's group handler.
            $path="$m\CastleStoryPlus.dll"
            $plus=[Mono.Cecil.ModuleDefinition]::ReadModule([IO.MemoryStream]::new([IO.File]::ReadAllBytes($path)),$opts)
            try{
                $tick=$plus.GetType('BricktronGroups').Methods.Where({$_.Name -eq 'Tick'})[0]
                foreach($inputName in 'get_anyKeyDown','GetKeyDown','GetKey'){
                    $calls=$tick.Body.Instructions.Where({$_.Operand.DeclaringType.FullName -eq 'UnityEngine.Input' -and $_.Operand.Name -eq $inputName})
                    if(!$calls.Count){throw "Missing $inputName input"}
                    $mock=$plus.ImportReference($probe.GetType('MatchProbe').Methods.Where({$_.Name -eq $inputName})[0])
                    foreach($call in $calls){$call.Operand=$mock}
                }
                $plus.Write($path)
            }finally{$plus.Dispose()}
        }
    } finally { $probe.Dispose(); $a.Dispose(); $opts.AssemblyResolver.Dispose() }
    if($Memory -or $Inventory){
        & "$build\Sites.exe" $m $(if($Inventory){'inventory'}else{'frames'})
        if($LASTEXITCODE){throw 'Memory profiler instrumentation failed'}
    }
    if($Sections){
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/r:$build\Mono.Cecil.dll" "/out:$build\Sections.exe" "$PSScriptRoot\Sections.cs"
        if($LASTEXITCODE){throw 'Section instrumenter compile failed'}
        & "$build\Sections.exe" $m
        if($LASTEXITCODE){throw 'Section instrumentation failed'}
    }
    if($MenuExit -and $localBuild){"$side local candidate $localBuild ready"}else{"$side $expected ready"}
}
