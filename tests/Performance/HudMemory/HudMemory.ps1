# PowerShell 7. Exercise managed code with stand-ins for Unity's destroyed
# components and faction checks. This is not a measurement of the Unity player.
$ErrorActionPreference='Stop'
$src="$PSScriptRoot\..\..\..\src"
$bars=Get-Content -Raw "$src\UnitBars.cs"
$hud=Get-Content -Raw "$src\ResourceHUD\ResourceHUD.cs"
function Get-HudPart([string]$Source,[string]$Start,[string]$End) {
    $a=$Source.IndexOf($Start)
    if($a -lt 0){throw $Start}
    $b=$Source.IndexOf($End,$a)
    if($b -lt 0){throw $End}
    $Source.Substring($a,$b-$a)
}
$registry=Get-HudPart $bars '    static readonly List<Component> units' '    static readonly Type[] boxTypes'
$gather=Get-HudPart $bars '    static void Gather(' '    static Image Box('
$labels=Get-HudPart $hud ' static string Initial(' ' void Icon('
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
public class HudMemoryTest {
    public class Component {
        public bool destroyed, mine=true, activeInHierarchy=true;
        public Component gameObject {get{if(destroyed)throw new Exception("Stale unit");return this;}}
        public static implicit operator bool(Component c){return c!=null && !c.destroyed;}
    }
    static class Affiliation {
        public static bool BelongsToMe(Component c){return c.mine;}
    }
    $registry
    $gather
    static readonly string[] names={"Доски","Железные болты"};
    static readonly string[] initials=new string[2];
    string[] counts={"12","12"};
    string hoverCount,hoverLabel;
    $labels
    public static long Run(){
        units.Clear();
        var a=new Component();
        var b=new Component();
        units.Add(a);
        units.Add(new Component{destroyed=true});
        units.Add(new Component{mine=false});
        units.Add(new Component{activeInHierarchy=false});
        units.Add(b);
        Gather(true);
        if(units.Count!=4 || units[0]!=a || units[3]!=b ||
           owned.Count!=2 || owned[0]!=b || owned[1]!=a) throw new Exception("Order");
        a.destroyed=true;
        Gather(false);
        if(owned.Count!=0 || units.Count!=3 || units[2]!=b)throw new Exception("Hidden cleanup");
        Gather(true);
        if(owned.Count!=1 || owned[0]!=b)throw new Exception("Re-enabled");
        while(units.Count<100)units.Add(new Component());
        var panel=new HudMemoryTest();
        if(Initial(0)!="Д" || Initial(1)!="Ж" || panel.HoverLabel(0)!="На складах фракции  12" ||
            !Object.ReferenceEquals(panel.HoverLabel(0),panel.HoverLabel(1)))throw new Exception("Labels");
        panel.counts[1]="37";
        string current=panel.HoverLabel(1);
        if(current!="На складах фракции  37")throw new Exception("Changed stock");
        Gather(true);
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++){
            Gather(true);
            if(!Object.ReferenceEquals(current,panel.HoverLabel(1)) || Initial(i%2).Length!=1 ||
               owned.Count!=98)throw new Exception("Repeated refresh");
        }
        return GC.GetAllocatedBytesForCurrentThread()-start;
    }
}
"@
$bytes=[HudMemoryTest]::Run()
if($bytes -ne 0){throw "Unexpected allocations after warmup: $bytes"}
"PASS registration order, hidden bars, owner filters, updated tooltip, 10000 managed refreshes for 100 units, $bytes bytes after warmup"
