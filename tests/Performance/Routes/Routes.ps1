param(
    [string]$Baseline,
    [string]$Candidate="$PSScriptRoot\..\..\..\src\BoltSupply.cs",
    [ValidateRange(1,1000000)][int]$Cases=50000,
    [switch]$Timing
)
# Compare two real Route implementations. Replace scene objects and record
# selected destinations instead of running the navigation and animation nodes.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..\..\..").Path
$work=(New-Item -ItemType Directory -Path "$repo\build\routes-$([Guid]::NewGuid())").FullName
if(!$Baseline) {
    # This file was unchanged from v1.2.0 through the 1.2.3 test build.
    $Baseline="$work\Original.cs"
    git -C $repo show v1.2.0:src/BoltSupply.cs | Set-Content -Encoding utf8 -LiteralPath $Baseline
    if($LASTEXITCODE){throw 'Missing v1.2.0. Pass -Baseline with the original BoltSupply.cs path.'}
}
function Get-RoutePart([string]$Text,[string]$From,[string]$To) {
    $a=$Text.IndexOf($From)
    if($a -lt 0){throw $From}
    $b=$Text.IndexOf($To,$a)
    if($b -lt $a){throw $To}
    $Text.Substring($a,$b-$a)
}
function Get-RouteClass([string]$Path,[string]$Side) {
    $s=Get-Content -LiteralPath $Path -Raw
    $start=if($s.Contains('    Recepteur receiver;')){'    Recepteur receiver;'}else{'    Recepteur stock'}
    $code=(Get-RoutePart $s '    static readonly List<BoltSupply> sources' '    Interaction manualHands')+
        (Get-RoutePart $s $start '    // Lua inspects')+
        (Get-RoutePart $s '    void OnEnable()' '    void Start()')+
        (Get-RoutePart $s '    void OnDisable()' '    public override void OnStartServer')+
        (Get-RoutePart $s '    const float DedicatedBonus' '    public static float StorageBonus')+
        (Get-RoutePart $s '    bool WrongContents' '    Node ClearStock')+
        (Get-RoutePart $s '    static Node Tidy' '    Node Trip(')
    if(!$Timing){
        $code=$code -replace '(bool Available\([^{]*\)\s*\{)(?!\s*return Available\()','$1Meter.available++;'
        $code=$code -replace '(foreach\(var s in sources\))if\(([^)]*)\)stocked.Add\(s\);','$1{if($2)stocked.Add(s);}'
        $code=$code -replace '(foreach\s*\(\s*var \w+ in sources\s*\)\s*\{)','$1Meter.visits++;'
        $code=$code -replace '(foreach\s*\(\s*var \w+ in (Stocked\(\)|stockedSources)\s*\)\s*\{)','$1Meter.small++;'
    }
    $template=Get-Content "$PSScriptRoot\Adapter.cs.in" -Raw
    $template.Replace('/*SIDE*/',$Side).Replace('/*CODE*/',$code)
}
$before=Get-RouteClass $Baseline Before
$after=Get-RouteClass $Candidate After
$test=Get-Content "$PSScriptRoot\Cases.cs" -Raw
# Counter increments cost more in the version with more calls. Exclude them
# from timings, but keep the same checks of the chosen routes and reservations.
if($Timing){$test=$test -replace 'Meter\.\w+\+\+;',''}
$test+[Environment]::NewLine+$before+[Environment]::NewLine+$after|Set-Content -Encoding utf8 "$work\Generated.cs"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:0414,0649,0169 /optimize+ "/out:$work\Routes.exe" "$work\Generated.cs"
if($LASTEXITCODE){throw 'Compilation failed'}
if($Timing){ & "$work\Routes.exe" timing }
else { & "$work\Routes.exe" $Cases }
if($LASTEXITCODE){throw 'Route comparison failed'}
