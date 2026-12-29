param([Parameter(Mandatory=$true)][string]$Managed)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$dir=(New-Item -ItemType Directory -Path "$repo\build\crew-counts-$([guid]::NewGuid())").FullName
$refs=foreach($name in 'UnityEngine','UnityEngine.Networking','UnityEngine.UI','Brix.Core','brix-common','Smooth.Foundations','MoonSharp.Interpreter','CastleStoryPlus','Assembly-CSharp-firstpass'){
    Copy-Item -LiteralPath "$Managed\$name.dll" -Destination $dir
    "/r:$dir\$name.dll"
}
@'
using System;
using System.Collections.Generic;
using Brix.Lua;
using MoonSharp.Interpreter;
class TestCrew {
    static Script script=new Script();
    static readonly List<LuaDriver> workers=new List<LuaDriver>();
    static readonly DynValue tag=DynValue.NewString("__csp_crew_count");
    static DynValue Encode(CallbackArguments args){
        return StoryProbe.CrewList(script,workers,false,args);
    }
    static void Check(bool ok){if(!ok)throw new Exception("Invalid crew output");}
    static void Main(){
        var idle=new CallbackArguments(new[]{tag},false);
        var project=new CallbackArguments(new[]{DynValue.NewNumber(3),tag},false);
        var full=new CallbackArguments(new DynValue[0],false);
        var other=new CallbackArguments(new[]{DynValue.NewString("another request")},false);
        for(int i=0;i<=100;i++){
            Check(Encode(idle).Number==i && Encode(project).Number==i);
            Check(Encode(full).Type==DataType.Table && Encode(other).Type==DataType.Table);
            workers.Add(null);
        }
        workers.RemoveAt(100);
        var count=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread");
        if(count==null)return;
        var read=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),count);
        int n=1000;
        long start=read();
        for(int i=0;i<n;i++)Encode(full);
        long detailed=read()-start;
        start=read();
        for(int i=0;i<n;i++)Encode(idle);
        long summary=read()-start;
        Check(detailed>summary);
        Console.WriteLine("PASS 0..100 workers, detailed and count queries, 1000 conversions bytes {0} -> {1}",detailed,summary);
    }
}
'@|Set-Content "$dir\Probe.cs" -Encoding UTF8
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ "/out:$dir\Probe.exe" $refs "$dir\Probe.cs"
if($LASTEXITCODE){throw 'Crew probe compilation failed'}
& "$dir\Probe.exe"
if($LASTEXITCODE){throw 'Crew probe failed'}
