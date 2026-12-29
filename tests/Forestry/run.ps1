param([ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Trial='forest01',[switch]$Save,[switch]$Wheel,[switch]$Soil,[switch]$Pings)
$ErrorActionPreference='Stop'
if([int]$Save.IsPresent+[int]$Wheel.IsPresent+[int]$Soil.IsPresent+[int]$Pings.IsPresent -gt 1){throw 'Choose one test'}
$name=if($Pings){'ping-lab'}elseif($Save){'forest-save-lab'}else{'forest-lab'}
$tag=if($Pings){'Pings'}else{'Forestry'}
$lab=(Resolve-Path "$PSScriptRoot\..\..\build\$name").Path
$root="$lab\player"
$out="$lab\$Trial"
if((Get-Item $lab).LinkType -or (Get-Item $root).LinkType -or
   (Get-Content "$root\forest.lab") -ne 'Plus offline forest test' -or
   (Get-ChildItem $root -Recurse -Attributes ReparsePoint -Force | Select-Object -First 1) -or
   (Get-ChildItem "$root\Info\Saves" -Force) -or (Get-Process 'Castle Story' -ErrorAction SilentlyContinue) -or
   !(Test-Path "$root\Castle Story_Data\Managed\ForestProbe.dll") -or (Test-Path "$root\$Trial.log") -or (Test-Path $out)){
    throw 'Only an idle lab with a new trial name is supported'
}
New-Item -ItemType Directory -Path $out | Out-Null
if($Wheel){New-Item -ItemType File -Path "$out\wheel-only" | Out-Null}
if($Soil){New-Item -ItemType File -Path "$out\soil-only" | Out-Null}
Set-Content -LiteralPath "$root\trial.txt" -Value "..\$Trial" -Encoding ascii
"Starting $Trial at $(Get-Date -Format o)"
$proc=Start-Process -FilePath "$root\Castle Story.exe" -WorkingDirectory $root -WindowStyle Hidden -PassThru -ArgumentList "-popupwindow -silent-crashes -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile $Trial.log"
if(!$proc.WaitForExit(570000)){throw "Timeout in test player $($proc.Id)"}
Copy-Item -LiteralPath "$root\$Trial.log" -Destination "$out\player.log"
$events=Get-Content "$out\player.log" | Where-Object {$_ -match "^\[$tag\]|Crash!!!|^\S*Exception(:|\s*$)"}
$events
"Exit $($proc.ExitCode)" | Tee-Object -FilePath "$out\exit.txt"
if($Save){
    # Keep only the test-generated save in its run folder, leaving the next trial a clean lab.
    $slots=@(Get-ChildItem -LiteralPath "$root\Info\Saves" -Force)
    if($slots.Count){
        if($slots.Count -ne 1 -or !$slots[0].PSIsContainer -or $slots[0].Name -cnotmatch '^ForestProbe_[0-9a-f]{32}$' -or
           (Get-Item -LiteralPath $lab).LinkType -or (Get-Item -LiteralPath $out).LinkType -or
           (Get-Item -LiteralPath $root).LinkType -or (Get-ChildItem -LiteralPath $root -Force -Recurse -Attributes ReparsePoint | Select-Object -First 1) -or
           (Resolve-Path -LiteralPath $slots[0].FullName).Path -ne "$lab\player\Info\Saves\$($slots[0].Name)" -or
           (Resolve-Path -LiteralPath $out).Path -ne "$lab\$Trial"){throw 'Unexpected lab save or destination'}
        Move-Item -LiteralPath $slots[0].FullName -Destination $out
    }elseif($events -match '^\[Forestry\] PASS'){throw 'Missing lab save'}
}
if($proc.ExitCode -ne 0 -or !($events -match "^\[$tag\] PASS") -or
   ($events -match 'FAIL|Crash!!!|^(?!InvalidOperationException: Steamworks is not initialized\.)\S*Exception(:|\s*$)')){
    throw "$tag test failed"
}
if(!$Save -and !$Wheel -and !$Soil -and !$Pings){Copy-Item -LiteralPath "$PSScriptRoot\preview.html" -Destination "$out\index.html"}
