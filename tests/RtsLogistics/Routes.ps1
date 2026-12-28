param([int]$Cases=50000)
$ErrorActionPreference='Stop'
# Use the existing vanilla-vs-current comparison and its scene adapter. The
# comparison also verifies the normal path with local logistics switched off.
. "$PSScriptRoot\..\Performance\Routes\Routes.ps1" -Cases $Cases
$dir=New-Item -ItemType Directory -Force -Path "$repo\build\logistics"
$logic=Get-Content -Raw -Encoding utf8 -LiteralPath "$repo\src\RtsLogistics.cs"
$within=Get-RoutePart $logic '    internal static bool Within' '    public static bool Near'
$lookup=Get-RoutePart $logic '    public struct Lookup' '    internal static bool Within'
$stamp=Get-RoutePart $logic '    public static long Stamp' '    public static GameObject ForBlueprint'
$extra=Get-Content -Raw -Encoding utf8 -LiteralPath "$PSScriptRoot\LocalCases.cs.in"
$extra=$extra.Replace('/*WITHIN*/',$within).Replace('/*LOOKUP*/',$lookup).Replace('/*STAMP*/',$stamp)
$test=$test.Replace('struct Vector3 {','struct Vector3 { public static Vector3 zero;')
$test+[Environment]::NewLine+$before+[Environment]::NewLine+$after+[Environment]::NewLine+$extra |
    Set-Content -Encoding utf8 -LiteralPath "$dir\Local.cs"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:0414,0649,0169 /optimize+ /main:LocalTests "/out:$dir\Local.exe" "$dir\Local.cs"
if($LASTEXITCODE){throw 'Local logistics compilation failed'}
& "$dir\Local.exe"
if($LASTEXITCODE){throw 'Local logistics failed'}
