param([Parameter(Mandatory=$true)][string]$Managed)
# Use the actual host/client handlers and UNet codec. A local transport queues
# their bytes, so each receiver runs with its own player, connection and UI.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$dir=(New-Item -ItemType Directory -Path "$repo\build\group-session-$([guid]::NewGuid())").FullName
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs=foreach($name in 'UnityEngine.dll','UnityEngine.Networking.dll','Newtonsoft.Json.dll'){
    Copy-Item -LiteralPath "$Managed\$name" -Destination $dir
    "/r:$dir\$name"
}
$groups=Get-Content -LiteralPath "$repo\src\BricktronGroups.cs" -Raw
$start=$groups.IndexOf('    internal static void Restore(')
$end=$groups.IndexOf('    void UpdateLabels(')
if($start -lt 0 -or $end -le $start){throw 'Missing group restore code'}
$template=Get-Content -LiteralPath "$PSScriptRoot\GroupSession.cs" -Raw
$template.Replace('// RESTORE',$groups.Substring($start,$end-$start)) | Set-Content -LiteralPath "$dir\GroupSession.cs" -Encoding UTF8
# CS0436 is intentional for the UnityEngine.Object and transport stand-ins.
& $csc /nologo /optimize+ /nowarn:0436 "/out:$dir\GroupSession.exe" $refs "$repo\src\GroupSave.cs" "$dir\GroupSession.cs"
if($LASTEXITCODE){throw 'Group session probe compilation failed'}
& "$dir\GroupSession.exe"
if($LASTEXITCODE){throw 'Group session probe failed'}
