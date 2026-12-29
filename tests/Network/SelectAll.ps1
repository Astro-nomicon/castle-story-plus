param([Parameter(Mandatory=$true)][string]$Managed)
# Compile the whole shortcut handler against per-client selector doubles.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$dir=(New-Item -ItemType Directory -Path "$repo\build\select-all-$([guid]::NewGuid())").FullName
$refs=foreach($name in 'UnityEngine.dll','UnityEngine.Networking.dll'){
    Copy-Item -LiteralPath "$Managed\$name" -Destination $dir
    "/r:$dir\$name"
}
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize+ /nowarn:0436,0649 "/out:$dir\SelectAll.exe" $refs "$repo\src\BricktronGroups.cs" "$PSScriptRoot\SelectAll.cs"
if($LASTEXITCODE){throw 'SelectAll compilation failed'}
& "$dir\SelectAll.exe"
if($LASTEXITCODE){throw 'SelectAll test failed'}
