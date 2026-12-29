param(
    [string]$Managed='D:\SteamLibrary\steamapps\common\Castle Story\Castle Story_Data\Managed',
    [string]$Baseline
)
# Compile the two implementations with game Vector3 math and deterministic
# stand-ins for scene objects, ray hits, transforms and rendering.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..").Path
$work=(New-Item -ItemType Directory -Path "$repo\build\aim-$([Guid]::NewGuid())").FullName
Copy-Item "$Managed\UnityEngine.dll" $work
function Get-AimCode([string]$File,[string]$Side) {
    if ($Side -eq 'After') {return Get-Content "$repo\src\$File.cs" -Raw}
    if ($Baseline) {return Get-Content "$Baseline\$File.before.cs" -Raw}
    # Neither file changed between v1.2.0 and the 1.2.4 test build.
    $src=git -C $repo show "v1.2.0:src/$File.cs"
    if ($LASTEXITCODE) {throw 'Missing v1.2.0. Supply -Baseline with both .before.cs files.'}
    $src | Out-String
}
function Get-AimPart([string]$Text,[string]$From,[string]$To) {
    $a=$Text.IndexOf($From)
    if ($a -lt 0) {throw $From}
    $b=$Text.IndexOf($To,$a)
    if ($b -lt $a) {throw $To}
    $Text.Substring($a,$b-$a)
}
$test=Get-Content "$PSScriptRoot\Aim.cs" -Raw
foreach ($side in 'Before','After') {
    $aim=Get-AimCode BallistaAim $side
    $fire=Get-AimCode BallistaFire $side
    $code=(Get-AimPart $aim '    bool Enemy(' '    // Hover never')+
          (Get-AimPart $aim '    internal bool Resolve(' '    internal bool Tracking')+
          (Get-AimPart $aim '    internal void AfterShot(' '    internal void Pick(')+
          (Get-AimPart $fire '    void OnDisable(' '    internal void SetString(')+
          (Get-AimPart $fire '    public static void EndPreview(' '    internal static Vector3 StartTip(').Replace('GetComponent<BallistaFire>()','GetComponent<'+$side+'>()')+
          (Get-AimPart $fire '    bool Solve(' '    void ShowPath(')+
          (Get-AimPart $fire '    void DrawPath(' '    void AimAndFire(')
    # The simulated renderer already exists, so omit Unity object construction.
    $setup=Get-AimPart $code '        if(!path){' "        }"
    $code=$code.Replace($setup+'        }','')
    $test+="class $side : Rig {"+$code+@'
    public override Snapshot Tick(){
        Vector3 p;
        var ok=Resolve(out p);
        return new Snapshot{ok=ok,has=HasTarget,id=target?target.netId:0,position=p,next=nextScan,ready=wasReady,mode=mode,run=running};
    }
    public override int Click(VoxelRaycastHit hit){
        var hp=PickEnemy(hit);return hp?hp.netId:0;
    }
    public override bool Hover(VoxelRaycastHit hit){return HoverEnemy(hit);}
    public override void Clear(bool disable){
        if(disable)OnDisable();else EndPreview(new Catapult(this));
    }
    public override void Render(){LateUpdate();}
    public override bool Plot(Vector3 p){
        Vector3 exit,v;float duration;
        if(!Solve(p,out exit,out v,out duration))return false;
        DrawPath(exit,v,duration);return true;
    }
}
'@
}
$test|Set-Content "$work\Aim.cs" -Encoding UTF8
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:0414,0649,0169 /optimize+ "/r:$work\UnityEngine.dll" "/out:$work\Aim.exe" "$work\Aim.cs"
if($LASTEXITCODE){throw 'Aim probe compilation failed'}
& "$work\Aim.exe"
if($LASTEXITCODE){throw 'Aim comparison failed'}
