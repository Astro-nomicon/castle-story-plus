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
$taskPath="$Game/Info/Lua/LUI/Menus/Game/Menu_TaskList.lua"
$dataPath="$Game/Info/Lua/LUI/Data/Data_Project.lua"
$inputCode=[IO.File]::ReadAllText($dataPath)
$dataCode=[CrewRefresh]::Menu($inputCode,$dataPath)
if($dataCode -eq $inputCode -or [CrewRefresh]::Menu($dataCode,$dataPath) -ne $dataCode){throw 'Expected one project count patch'}
$exercise=@'
local _t,Project={},{}
local queries,full,n=0,0,100
function _t:Exists(p) return p~=3 end
function Project.GetIdlersInfo(mode)
    queries=queries+1
    if mode=="__csp_crew_count" then return { all=n, busy=n-1, selected=1 } end
    full=full+1
    return { all={n} }
end
function Project.GetBuildersInfo(p,mode)
    queries=queries+1
    if mode=="__csp_crew_count" then return { all=n+p, selected=p } end
    full=full+1
    return { all={p,n} }
end
'@ + [Environment]::NewLine + (Get-CrewRegion $dataCode '_t.GetIdlersInfo =' '--hardcoded ids') + @'
_t:OnSetIdlersInfo()
_t:OnSetBuildersInfoMany({[1]=true,[2]=true,[3]=true})
for i=1,1000 do
    assert(_t:GetAllIdlersCount()==100 and _t:GetBusyIdlersCount()==99 and _t:GetSelectedIdlersCount()==1)
    assert(_t:GetAllBuildersCount(1)==101 and _t:GetSelectedBuildersCount(2)==2)
end
assert(queries==3 and full==0)
assert(_t:GetBuildersInfo(1).all[2]==100 and _t:GetIdlersInfo().all[1]==100)
assert(_t:GetBuildersInfo(1)==_t:GetBuildersInfo(1) and _t:GetIdlersInfo()==_t:GetIdlersInfo() and full==2)
n=5
_t:OnSetIdlersInfo()
_t:OnSetBuildersInfo(1)
assert(_t:GetAllBuildersCount(1)==6 and _t:GetAllBuildersCount(2)==102)
assert(_t:GetBuildersInfo(1).all[2]==5 and _t:GetIdlersInfo().all[1]==5 and full==4)
_t:OnResetBuildersInfo(1)
assert(_t:GetBuildersInfo(1)==nil and _t._cspBuilders[1]==nil and full==4)
'@
[void][MoonSharp.Interpreter.Script]::new().DoString($exercise,$null,'Project counts')
'PASS 5000 counter reads, lazy detailed lists, refresh, reset and unknown projects'
$tasks=[CrewRefresh]::Menu([IO.File]::ReadAllText($taskPath),$taskPath)
if (!$tasks.Contains('cspRefreshTasks,') -or [CrewRefresh]::Menu($tasks,$taskPath) -ne $tasks) {throw 'Expected one task title patch'}
$code=Get-CrewRegion $tasks 'local cspTitleFrames' '_m.ConnectWhen(hk_Update,'
$check=@'
local calls,updates,current=0,0,"Crystal"
local _m={_collapsed={InvokeAll=function() updates=updates+1 end}}
local Data={Project={idleId=1}}
local function GetLocalized(key) assert(key=="##task_idle") return current end
local function _RefreshTitleForProject(id) assert(id==1) calls=calls+1 end
'@ + "`n" + $code + @'
for i=1,60 do cspRefreshTasks() end
assert(calls==1 and updates==60)
current="General workers"
for i=1,60 do cspRefreshTasks() end
assert(calls==2 and updates==120)
current="Crystal"
for i=1,60 do cspRefreshTasks() end
assert(calls==3 and updates==180)
'@
[void][MoonSharp.Interpreter.Script]::new().DoString($check,$null,'TaskTitle')
'PASS idle title changes only on toggles and native updates continue'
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
