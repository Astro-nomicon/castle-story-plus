param([Parameter(Mandatory=$true)][string]$Game)
$ErrorActionPreference='Stop'
Add-Type -Path "$PSScriptRoot\..\..\src\CrewRefresh.cs"
[void][Reflection.Assembly]::LoadFrom("$Game\Castle Story_Data\Managed\MoonSharp.Interpreter.dll")
$path="$Game/Info/Lua/LUI/Panels/TaskbarProjectCrewPanel.lua"
$source=[IO.File]::ReadAllText($path)
$patched=[CrewRefresh]::Menu($source,$path)
if ($patched -eq $source -or [CrewRefresh]::Menu($patched,$path) -ne $patched) {throw 'Expected one patch'}
if ([CrewRefresh]::Menu($source,'/other.lua') -ne $source) {throw 'Unrelated file changed'}
function Get-CrewRegion([string]$Lua,[string]$Begin,[string]$End) {
    $a=$Lua.IndexOf($Begin)
    $b=$Lua.IndexOf($End,$a)
    if ($a -lt 0 -or $b -lt $a) {throw $Begin}
    $Lua.Substring($a,$b-$a)
}
foreach ($code in $source,$patched) {
    $program="local _p, _t = {}, {}" + [Environment]::NewLine
    $program+=Get-CrewRegion $code '_t.HasCrewMember =' '---crew member: get pos'
    $program+=Get-CrewRegion $code '--root: refresh all' '---root: refresh hover panels'
    $program+=@'
local calls, size, mode, seen = 0, 0, 1, 0
local function count() calls=calls+1 return size,0 end
_t.data={GetTotalMeleeCount=count, GetTotalRangedCount=count, GetTotalWorkerCount=count, GetProjectCrewCount=count}
function _t:IsIdleProject() return mode==3 end
function _t:IsKnightProject() return mode==1 end
function _t:IsArcherProject() return mode==2 end
_t.maxCrewMemberCount=30
_t.ev_refreshHoverPanels={Invoke=function() end}
_p.Refresh=function()end
_p._t=_t
_p.crewPanels={}
for i=1,30 do
 local function visible()
  local yes=_t:HasCrewMember(i)
  assert(yes==(i<=size))
  if yes then seen=seen+1 end
 end
 _p.crewPanels[i]={ev_refresh={Invoke=visible},lyt={Refresh=visible}}
end
local full=0
for m=1,4 do
 mode=m
 for n=0,100 do
  size=n
  calls,seen=0,0
  assert(_p:RefreshAll()==_p)
  assert(seen==math.min(size,30) and _t._cspCrewSize==nil)
  if mode<=2 and n==30 then full=full+calls end
  if optimized and mode<=2 then assert(calls==1)
  else assert(calls==30+math.min(n+1,30)) end
  size=100-n
  assert(_t:HasCrewMember(1)==(size>=1))
 end
end
if optimized then
 mode=1
 size=5
 local nested=false
 _p.Refresh=function()
  if nested then assert(_t._cspCrewSize==20) return end
  nested=true
  size=20
  _p:RefreshAll()
  size=5
  assert(_t._cspCrewSize==5)
 end
 _p:RefreshAll()
 assert(_t._cspCrewSize==nil)
 _p.Refresh=function() error("refresh interrupted") end
 assert(not pcall(_p.RefreshAll,_p))
 assert(_t._cspCrewSize==nil)
end
return full
'@
    $script=[MoonSharp.Interpreter.Script]::new()
    $script.Globals.Set("optimized",[MoonSharp.Interpreter.DynValue]::NewBoolean($code -eq $patched))
    $calls=$script.DoString($program,$null,'CrewRefresh').Number
    "PASS 404 refreshes, two full combat panels with visibility callbacks: $calls count requests"
}
