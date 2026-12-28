param([string]$Baseline,
      [Parameter(Mandatory=$true)][string]$Managed)
# Compare host-side serialization against a pre-delta BallistaNetwork.cs.
# Measure this behaviour's bytes, excluding transport and other components.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$dir=(New-Item -ItemType Directory -Path "$repo\build\traffic-$([guid]::NewGuid())").FullName
if(!$Baseline){
    # BallistaNetwork.cs stayed byte-identical through Performance Test 1.2.6.
    $Baseline="$dir\Baseline.cs"
    git -C $repo show v1.2.0:src/BallistaNetwork.cs | Set-Content -Encoding utf8 $Baseline
    if($LASTEXITCODE){throw 'Supply -Baseline with the original BallistaNetwork.cs'}
}
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
foreach($name in 'UnityEngine.dll','UnityEngine.Networking.dll'){Copy-Item "$Managed\$name" $dir}
$template=Get-Content "$PSScriptRoot\Traffic.cs" -Raw
function Get-Section([string]$source,[string]$from,[string]$to){
    $start=$source.IndexOf($from)
    if($start -lt 0){throw "Missing $from"}
    $end=$source.IndexOf($to,$start)
    if($end -lt 0){throw "Missing $to"}
    return $source.Substring($start,$end-$start)
}
function Measure-Host([string]$path,[string]$name){
    $source=Get-Content -LiteralPath $path -Raw
    $code=(Get-Section $source '    ushort inventory;' '    internal void Strike')+
          (Get-Section $source '    void WriteImpacts' '    void ReadImpacts')+
          (Get-Section $source '    internal void Carry' '    public override void OnDeserialize')
    $template.Replace('// HOST CODE',$code) | Set-Content "$dir\$name.cs" -Encoding UTF8
    $log=& $csc /nologo /optimize+ /nowarn:0649,0169,0414 "/out:$dir\$name.exe" "/r:$dir\UnityEngine.dll" "/r:$dir\UnityEngine.Networking.dll" "$dir\$name.cs"
    if($LASTEXITCODE){throw "Traffic probe compilation failed ($name) $log"}
    $rows=& "$dir\$name.exe"
    if($LASTEXITCODE){throw "Traffic probe failed ($name) $rows"}
    return $rows | ConvertFrom-Csv -Header Scenario,Updates,Bytes,Snapshot
}
$before=@(Measure-Host $Baseline 'Before')
$after=@(Measure-Host "$repo\src\BallistaNetwork.cs" 'After')
if(!$before.Count -or $before.Count -ne $after.Count){throw 'Missing traffic scenarios'}
for($i=0;$i -lt $before.Count;++$i){
    $a=$before[$i]
    $b=$after[$i]
    if($a.Scenario -ne $b.Scenario -or $a.Snapshot -cne $b.Snapshot){throw "Different full state for $($a.Scenario)"}
    if($a.Scenario -eq 'idle'){
        if([int]$a.Bytes -or [int]$b.Bytes){throw 'Unexpected idle traffic'}
    } elseif($a.Updates -ne $b.Updates -or [int]$a.Bytes -le [int]$b.Bytes){
        throw "Expected lower traffic without skipping updates for $($a.Scenario)"
    }
    "$($a.Scenario) $($b.Updates) updates, $($a.Bytes) -> $($b.Bytes) bytes"
}
'PASS identical initial snapshots and lower delta traffic'
