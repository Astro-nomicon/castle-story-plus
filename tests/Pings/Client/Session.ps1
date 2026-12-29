param([Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
$dir=(New-Item -ItemType Directory -Force -Path "$repo\build\ping-session\$([guid]::NewGuid())").FullName
$refs=foreach($name in 'UnityEngine.dll','UnityEngine.Networking.dll','Brix.Core.dll','brix-common.dll','Newtonsoft.Json.dll'){
    Copy-Item -LiteralPath "$Managed\$name" -Destination $dir
    "/r:$dir\$name"
}
# Share the queued UNet transport used by the group and RTS tests.
$groups=Get-Content -Raw -LiteralPath "$repo\tests\Network\GroupSession.cs"
$start=$groups.IndexOf('namespace UnityEngine.Networking {')
$end=$groups.IndexOf('class UIGameSelector')
if($start -lt 0 -or $end -le $start){throw 'Missing group test transport'}
$template=Get-Content -Raw -LiteralPath "$PSScriptRoot\Session.cs"
$template.Replace('// TRANSPORT',$groups.Substring($start,$end-$start)) | Set-Content -LiteralPath "$dir\Session.cs" -Encoding UTF8
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /nowarn:0436 "/out:$dir\Session.exe" $refs "$repo\src\PingNetwork.cs" "$dir\Session.cs"
if($LASTEXITCODE){throw 'Ping session compilation failed'}
& "$dir\Session.exe"
if($LASTEXITCODE){throw 'Ping session failed'}
