param([Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$dir=(New-Item -ItemType Directory -Force -Path "$repo\build\forest-session\$([guid]::NewGuid())").FullName
$refs=foreach($name in 'UnityEngine.dll','UnityEngine.Networking.dll','Brix.Core.dll','brix-common.dll','Newtonsoft.Json.dll'){
    Copy-Item -LiteralPath "$Managed\$name" -Destination $dir
    "/r:$dir\$name"
}
# The voxel static initializer builds a table of 3D rotations via the
# native Unity player. Only integer pack/unpack is used in this process.
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$options=[Mono.Cecil.ReaderParameters]::new()
$options.AssemblyResolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$options.AssemblyResolver.AddSearchDirectory((Resolve-Path $Managed).Path)
$core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Brix.Core.dll",$options)
try{
    $ctor=$core.GetType('Brix.Engine.Abstract.Voxel').Methods.Where({$_.Name -eq '.cctor'})[0]
    $ctor.Body=[Mono.Cecil.Cil.MethodBody]::new($ctor)
    $ctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $core.Write("$dir\Brix.Core.dll")
}finally{$core.Dispose();$options.AssemblyResolver.Dispose()}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /nowarn:0436,0219 "/out:$dir\ForestSession.exe" $refs "$repo\src\ForestNetwork.cs" "$repo\src\ForestGrowth.cs" "$repo\src\ForestSave.cs" "$repo\src\ForestZone.cs" "$repo\src\ForestLayout.cs" "$PSScriptRoot\ForestSession.cs"
if($LASTEXITCODE){throw 'Forest session compilation failed'}
& "$dir\ForestSession.exe"
if($LASTEXITCODE){throw 'Forest session tests failed'}
