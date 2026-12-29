param([ValidatePattern('^[AB][0-9]+$')][string[]]$Order=@('A1','B1'),[switch]$Bridge,[switch]$Groups,[switch]$GroupSave,[switch]$Loopback,[switch]$Rts,[switch]$RequireCleanExit,[switch]$MenuExit)
$ErrorActionPreference='Stop'
$name='match-cycles';$version='1.2.9';$tag='Cycle'
if($MenuExit){
    if($Loopback){throw 'Choose either MenuExit or Loopback'}
    $Rts=$true
    $RequireCleanExit=$true
}
if($Loopback -or $Rts){$GroupSave=$true}
if($Groups -or $GroupSave){
    if(!$PSBoundParameters.ContainsKey('Order')){$Order=@('A1')}
    if($Bridge -or ($Order -match '^B')){throw 'Use side A for the group probe'}
    $name='match-groups';$version='1.2.11';$tag='Groups'
    if($GroupSave){$name='match-group-save';$version='1.2.12'}
    if($Rts){$name='match-rts-exit';$version='1.4.2'}
    if($MenuExit){$name='match-menu-exit'}
    if($Loopback){$name='match-loopback';$version='1.3.0'}
}
$lab=(Resolve-Path "$PSScriptRoot\..\..\..\build\$name").Path
if((Get-Item $lab).LinkType -or (Get-Content "$lab\match.lab") -ne 'Plus offline benchmark' -or
   (Get-Content "$lab\results\baseline.txt") -ne $version -or
   (Get-ChildItem $lab -Recurse -Attributes ReparsePoint | Select-Object -First 1)){throw 'Invalid lab'}
New-Item -ItemType Directory -Force -Path "$lab\logs" | Out-Null
foreach($id in $Order){
    if($id -cnotmatch '^[AB][0-9]+$'){throw 'Invalid trial ID'}
    $root=Join-Path $lab $id.Substring(0,1)
    if((Get-Process 'Castle Story' -ErrorAction SilentlyContinue) -or (Get-ChildItem "$root\Info\Saves" -Force) -or
       !(Test-Path "$root\Castle Story_Data\Managed\MatchProbe.dll") -or (Test-Path "$root\$id.log") -or
       (Test-Path "$lab\logs\$id.log")){throw 'Busy player, unexpected copy or repeated trial ID'}
    Set-Content -LiteralPath "$root\run.flag" -Value $(if($Bridge){"bridge $id"}else{$id}) -Encoding ascii
    Write-Output "Running $id $(Get-Date)"
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $proc=Start-Process -FilePath "$root\Castle Story.exe" -WorkingDirectory $root -WindowStyle Hidden -PassThru -ArgumentList "-popupwindow -silent-crashes -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile $id.log"
    $samples=[Collections.Generic.List[string]]::new()
    while(!$proc.WaitForExit(1000)){
        if($timer.Elapsed.TotalSeconds -gt 1000){throw "Timeout in test player $($proc.Id)"}
        $proc.Refresh()
        if(!$proc.HasExited){$samples.Add("$($timer.ElapsedMilliseconds),$($proc.PrivateMemorySize64),$($proc.WorkingSet64)")}
    }
    $samples | Set-Content -LiteralPath "$lab\results\$id-process.csv" -Encoding ascii
    Copy-Item -LiteralPath "$root\$id.log" -Destination "$lab\logs\$id.log"
    $messages=Get-Content "$root\$id.log" | Where-Object {$_ -match "^\[$tag\]"}
    $messages
    if(!($messages -match "\[$tag\] PASS") -or ($messages -match "\[$tag\] FAIL")){throw "Invalid run $id"}
    # Unity can report a native crash after the last PASS and still exit with code 0.
    $crashed=Select-String -Quiet -SimpleMatch 'Crash!!!','**** Crash! ****' -LiteralPath "$root\$id.log"
    $exitStatus="Player $id exit code $($proc.ExitCode), crash in log: $crashed"
    Set-Content -LiteralPath "$lab\results\$id-exit.txt" -Value $exitStatus -Encoding ascii
    if($proc.ExitCode -ne 0 -or $crashed){
        if($RequireCleanExit){throw $exitStatus}
        Write-Warning $exitStatus
    }
    if($MenuExit){
        if(!($messages -match '^\[Groups\] menu teardown finished')){throw 'Menu quit did not finish'}
        $afterPass=$false
        foreach($line in [IO.File]::ReadLines("$lab\logs\$id.log")){
            if($line -match '^\[Groups\] PASS'){$afterPass=$true}
            if(($afterPass -and $line -match '^\S*Exception(:|\s*$)') -or
               $line -match '^\s*at Brix\.Input\.BoxDragPicker\.TryHoverEnd' -or
               $line -match '^\s*at (TransformConstraint\.Constrain|Brix\.External\.Factories\.FactorylessImprint\.UnregisterId) ' -or
               $line -match '^ScriptRuntimeException: Target is null or released\.'){
                throw "Map teardown error in $id.log - $line"
            }
        }
    }
}
