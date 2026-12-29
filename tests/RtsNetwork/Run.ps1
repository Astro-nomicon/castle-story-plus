param([Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$dir=(New-Item -ItemType Directory -Force -Path "$repo\build\rts-network\$([guid]::NewGuid())").FullName
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$unity=foreach($name in 'UnityEngine.dll','UnityEngine.Networking.dll','Newtonsoft.Json.dll'){
    Copy-Item -LiteralPath "$Managed\$name" -Destination $dir
    "/r:$dir\$name"
}
foreach($name in 'UnityEngine.UI','brix-common','Smooth.Foundations','MoonSharp.Interpreter','CastleStoryPlus','log4net'){
    Copy-Item -LiteralPath "$Managed\$name.dll" -Destination $dir
}
Add-Type -Path "$repo\build\Mono.Cecil.dll"
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($Managed)
$reader=[Mono.Cecil.ReaderParameters]::new()
$reader.AssemblyResolver=$resolver
$game=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll",$reader)
$core=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Brix.Core.dll",$reader)
try {
    foreach($type in 'Brix.Game.Faction','Brix.Game.AI.Labor','Brix.Game.Components.Behavior'){
        foreach($cctor in $game.GetType($type).Methods.Where({$_.Name -eq '.cctor'})){
            $cctor.Body=[Mono.Cecil.Cil.MethodBody]::new($cctor)
            $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        }
    }
    # MonoMethod exists only in Unity's Mono. Use the equivalent CLR class
    # when building the actual save contract under desktop .NET.
    $ctor=$core.GetType('Brix.IO.Serialization.Contracts.DefaultGameContractResolver').Methods.Where({$_.Name -eq '.ctor'})[0]
    $methodInfo=$core.GetType('Brix.IO.Serialization.Json.Converters.MethodInfoConverter').Methods.Where({$_.Name -eq '.cctor'})[0]
    foreach($fn in @($ctor,$methodInfo)){
        $key=$fn.Body.Instructions.Where({$_.OpCode -eq [Mono.Cecil.Cil.OpCodes]::Ldstr -and $_.Operand -like '*MonoMethod'})[0]
        if(!$key){continue}
        $key.Operand='System.Reflection.RuntimeMethodInfo'
        $get=$key.Next.Operand
        $get=[Mono.Cecil.MethodReference]::new('GetType',$get.ReturnType,$get.ReturnType)
        $get.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($core.TypeSystem.String))
        $key.Next.Operand=$get
    }
    $log=$core.GetType('Brix.Utils.Logging.BrixLoggerConfigurator').Methods.Where({$_.Name -eq 'Configure'})[0]
    $log.Body=[Mono.Cecil.Cil.MethodBody]::new($log)
    $log.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $game.Write("$dir\Assembly-CSharp-firstpass.dll")
    $core.Write("$dir\Brix.Core.dll")
} finally {
    $game.Dispose();$core.Dispose();$resolver.Dispose()
}
& $csc /nologo /optimize+ "/out:$dir\Save.exe" $unity "/r:$dir\Assembly-CSharp-firstpass.dll" "/r:$dir\Brix.Core.dll" "/r:$dir\brix-common.dll" "$PSScriptRoot\Save.cs"
if($LASTEXITCODE){throw 'RTS save probe compilation failed'}
& "$dir\Save.exe"
if($LASTEXITCODE){throw 'RTS save contract failed'}

function Get-TestSection([string]$text,[string]$start,[string]$end){
    $a=$text.IndexOf($start)
    if($a -lt 0){throw "Missing $start"}
    $b=$text.IndexOf($end,$a)
    if($b -lt 0){throw "Missing $end"}
    return $text.Substring($a,$b-$a)
}
$mode=Get-Content "$repo\src\RtsMode.cs" -Raw
$groups=Get-Content "$repo\tests\Network\GroupSession.cs" -Raw
$transport=Get-TestSection $groups 'namespace UnityEngine.Networking {' 'class UIGameSelector'
$rules=(Get-TestSection $mode '    const BindingFlags Fields' '    static readonly Access<Labor,int> duty')+
    (Get-TestSection $mode '    internal static bool Valid(' '    static int Role(')+
    (Get-TestSection $mode '    internal static void Apply(' '        if(!NetworkServer.active || ((v^old)')+
    "}"+(Get-TestSection $mode '    internal const int Wait=' '    static int Reason(')
$source=Get-Content "$PSScriptRoot\Session.cs" -Raw
$source.Replace('// TRANSPORT',$transport).Replace('// RULES',$rules) | Set-Content "$dir\Session.cs" -Encoding UTF8
& $csc /nologo /optimize+ /nowarn:0436,0219 "/out:$dir\Session.exe" $unity "$repo\src\RtsNetwork.cs" "$dir\Session.cs"
if($LASTEXITCODE){throw 'RTS session probe compilation failed'}
& "$dir\Session.exe"
if($LASTEXITCODE){throw 'RTS session checks failed'}
