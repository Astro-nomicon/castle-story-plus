param(
    [string]$Name='match-stage7',
    [string[]]$Order=@('A1','B1')
)
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot\..\..\..\build").Path
if($Name -notmatch '^match-[a-zA-Z0-9_-]+$'){throw 'Invalid lab name'}
$lab=Join-Path $build $Name
if((Get-Content -LiteralPath "$lab\match.lab") -ne 'Plus offline benchmark' -or
   (Get-Item $lab).LinkType -or (Get-ChildItem $lab -Recurse -Attributes ReparsePoint | Select-Object -First 1)){
    throw 'Only disposable copies prepared by prepare.ps1 are supported'
}
$heap=Test-Path "$lab\results\heap.txt"
foreach($id in $Order){
    if($id -cnotmatch '^[AB][0-9]+$'){throw 'Invalid trial ID'}
    $root=Join-Path $lab $id.Substring(0,1)
    if(Get-Process 'Castle Story' -ErrorAction SilentlyContinue){throw 'Another player is running'}
    if(Get-ChildItem "$root\Info\Saves" -Force){throw 'The lab contains saves'}
    foreach($window in 0..2){if(Test-Path "$lab\results\$id$window.csv"){throw "Trial $id already exists"}}
    if(!(Test-Path "$root\Castle Story_Data\Managed\MatchProbe.dll")){throw 'Missing probe'}
    Set-Content -LiteralPath "$root\run.flag" -Value $id
    $started=Get-Date
    Write-Output "Running $id $started"
    $proc=Start-Process -FilePath "$root\Castle Story.exe" -WorkingDirectory $root -WindowStyle Hidden -PassThru -ArgumentList "-popupwindow -silent-crashes -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile $id.log"
    if($heap){
        $samples=[Collections.Generic.List[string]]::new()
        $timer=[Diagnostics.Stopwatch]::StartNew()
        while(!$proc.WaitForExit(500)){
            if($timer.Elapsed.TotalSeconds -gt 380){throw "Timeout in test player $($proc.Id)"}
            $proc.Refresh()
            if(!$proc.HasExited){$samples.Add("$($timer.ElapsedMilliseconds),$($proc.PrivateMemorySize64),$($proc.WorkingSet64)")}
        }
        $samples | Set-Content -LiteralPath "$lab\results\$id-process.csv" -Encoding ascii
    }elseif(!$proc.WaitForExit(380000)){throw "Timeout in test player $($proc.Id)"}
    $messages=Get-Content -LiteralPath "$root\$id.log" | Where-Object {$_ -like '*[[]Match[]]*'}
    $messages
    if(!($messages -match '\[Match\] PASS') -or ($messages -match '\[Match\] FAIL')){throw "Invalid run $id"}
    if(Test-Path "$root\sections.txt"){
        $trace="$root\sections.tsv"
        if((Get-Item $trace).LastWriteTime -lt $started){throw "Invalid timing trace $id"}
        foreach($file in 'sections.tsv','sections.txt'){Copy-Item -LiteralPath "$root\$file" -Destination "$lab\results\$id-$file"}
    }
    if($heap){
        New-Item -ItemType Directory -Force -Path "$lab\logs" | Out-Null
        Copy-Item -LiteralPath "$root\$id.log" -Destination "$lab\logs\$id.log"
        if(@($messages|Where-Object {$_ -match '\[Match\] heap '}).Count -ne 4){throw "Missing snapshots in $id"}
        if((Test-Path "$root\capture.flag") -and (Test-Path "$root\Castle Story_Data\loaded.png") -and
           (Get-Item "$root\Castle Story_Data\loaded.png").LastWriteTime -ge $started){
            Copy-Item -LiteralPath "$root\Castle Story_Data\loaded.png" -Destination "$lab\results\$id-loaded.png"
        }
        if(Test-Path "$root\sites.tsv"){
            foreach($file in 'sites','menu','loaded','played','returned'){
                if($file -ne 'sites' -and (Get-Item "$root\$file.tsv").LastWriteTime -lt $started){throw 'Stale inventory'}
                Copy-Item -LiteralPath "$root\$file.tsv" -Destination "$lab\results\$id-$file.tsv"
            }
        }
    }elseif(Test-Path "$root\sites.tsv"){
        New-Item -ItemType Directory -Force -Path "$lab\logs" | Out-Null
        Copy-Item -LiteralPath "$root\$id.log" -Destination "$lab\logs\$id.log"
        if((Get-Item "$root\memory.tsv").LastWriteTime -lt $started){throw 'Stale allocation data'}
        foreach($file in 'memory','sites'){
            Copy-Item -LiteralPath "$root\$file.tsv" -Destination "$lab\results\$id-$file.tsv"
        }
    }
    foreach($phase in 'idle','move'){
        $lines=@($messages | Where-Object {$_ -match "\[Match\] $phase frames "})
        if($lines.Count -ne 3){throw "Incomplete $id $phase"}
        foreach($line in $lines){
            if($line -notmatch 'frames (\d+) renders (\d+)' -or $Matches[1] -ne $Matches[2]){throw "Not every frame was rendered in $id $phase"}
        }
    }
    foreach($window in 0..2){
        if((Get-Item "$root\frames$window.csv").LastWriteTime -lt $started){throw 'Stale data'}
        Copy-Item -LiteralPath "$root\frames$window.csv" -Destination "$lab\results\$id$window.csv"
    }
    if($proc.ExitCode -ne 0 -or (Select-String -Quiet -SimpleMatch 'Crash!!!' -LiteralPath "$root\$id.log")){
        Write-Warning "Player exited abnormally after capture in $id, inspect $id.log"
    }
}
if($heap){
    node "$PSScriptRoot\heap.js" "$lab\results"
}elseif((Test-Path "$lab\results\profile.txt") -or
        ((Get-Content "$lab\results\baseline.txt" -ErrorAction SilentlyContinue) -eq '1.2.7' -and !(Test-Path "$lab\results\cap.txt"))){
    node "$PSScriptRoot\memory.js" "$lab\results"
}else{
    node "$PSScriptRoot\summarize.js" "$lab\results"
}
if($LASTEXITCODE){throw 'Could not compare runs'}
