param(
    [Parameter(Mandatory=$true)][string]$Managed,
    [string]$Game='D:\SteamLibrary\steamapps\common\Castle Story'
)
# Validate the actual injected entry points, compile all changed Lua files and
# exercise the native task handles and tooltip table in the game's MoonSharp.
$ErrorActionPreference='Stop'
$Managed=(Resolve-Path $Managed).Path
Add-Type -Path "$PSScriptRoot\..\..\build\Mono.Cecil.dll"
$dll=[Mono.Cecil.ModuleDefinition]::ReadModule("$Managed\Assembly-CSharp-firstpass.dll")
try {
    function Test-Bridge($type,$name){
        $methods=$dll.GetType($type).Methods.Where({$_.Name -eq "lua_$name"})
        if($methods.Count -ne 1){throw "Missing or duplicate $type.$name"}
        $tag=$methods[0].CustomAttributes.Where({$_.AttributeType.FullName -eq 'Brix.Lua.LuaDrivable'})
        if($tag.Count -ne 1 -or $tag[0].ConstructorArguments[0].Value -ne $name -or
           $methods[0].Body.Instructions[1].Operand.DeclaringType.Name -ne 'ForestMenu' -or
           $methods[0].Body.Instructions[1].Operand.Name -ne $name){throw "Invalid Lua entry $name"}
    }
    'CspNewForest','CspPlacingForest' | ForEach-Object {Test-Bridge 'UIGameObserver' $_}
    'CspIsForest','CspForestEnabled','CspToggleForest' | ForEach-Object {Test-Bridge 'Brix.Game.AI.HarvestProject' $_}
    $wheel=$dll.GetType('Brix.Legacy.PieContenu').Methods.Where({$_.Name -eq 'GenerateButtonData'})[0]
    $nested=$dll.GetType('Brix.Legacy.PieContenu/Menu').Methods.Where({$_.Name -eq 'Batir'})[0]
    $icon=$dll.GetType('Brix.Game.AI.HarvestProject').Methods.Where({$_.Name -eq 'get_BeaconSpriteOverride'})[0]
    $overlay=$dll.GetType('Brix.Legacy.ZoneDeCoupe').Methods.Where({$_.Name -eq 'Update'})[0]
    $gate=@($overlay.Body.Instructions -match 'ForestOrders::ShowCutTargets\(')
    if($gate.Count -ne 1 -or $gate[0].Next.OpCode.Name -notlike 'brfalse*' -or
       !($overlay.Body.Instructions -match 'CircleHighlighter::HighlightPosition\(') -or
       !($overlay.Body.Instructions -match 'CircleHighlighter::Clear\(')){throw 'Invalid logging overlay hook'}
    if(@($wheel.Body.Instructions -match 'ForestMenu::Wheel\(').Count -ne 1 -or
       ($nested.Body.Instructions -match 'ForestMenu::Wheel\(') -or
       !($icon.Body.Instructions -match 'ForestMenu::BeaconIcon\(')){throw 'Missing wheel or beacon hook'}
} finally { $dll.Dispose() }

[void][Reflection.Assembly]::LoadFrom("$Game\Castle Story_Data\Managed\MoonSharp.Interpreter.dll")
$class=[Reflection.Assembly]::LoadFrom("$Managed\CastleStoryPlus.dll").GetType('ForestMenu',$true)
$ui="$Game\Info\Lua\LUI"
function Read-Menu([string]$name,[string]$file){
    $source=[IO.File]::ReadAllText("$ui\$file")
    $method=$class.GetMethod($name,[Reflection.BindingFlags]'Static,NonPublic')
    $code=$method.Invoke($null,@($source,$ru))
    if($code -ceq $source -or $method.Invoke($null,@($code,$ru)) -cne $code){throw "$name patch count"}
    [void]$script.LoadString($code,$null,$name)
    return $code
}
function Get-Section([string]$from,[string]$until){
    $i=$menu.IndexOf($from,[StringComparison]::Ordinal)
    $j=$menu.IndexOf($until,$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw "Missing $from section"}
    $menu.Substring($i,$j-$i)
}

foreach($ru in $true,$false){
    $script=[MoonSharp.Interpreter.Script]::new()
    $menu=Read-Menu GameMenu 'Menus\GameMenu.lua'
    $list=Read-Menu TaskList 'Menus\Game\Menu_TaskList.lua'
    $tips=Read-Menu Tooltips 'Data\Data_Article.lua'
    $label=if($ru){'Посадка леса'}else{'Plant forest'}
    if(!$menu.Contains($label) -or !$list.Contains($label) -or
       ([regex]::Matches($list,'CspIsForest')).Count -ne 3){throw "Missing $label"}
    $sections=@(
        Get-Section '_m.OnActionSelectedTask =' '--groups & handles'
        Get-Section '_m.CspForestSelected =' '---Alert Spacer'
        Get-Section '---harvest::plants' '---harvest::cleanup'
    )
    $exercise=@'
local function dummy() end
local function newEvent() return {AddListener=dummy,Invoke=dummy,AddChild=dummy} end
local Event,MenuHandle={New=newEvent},{New=function() return {} end}
local IconKeys=setmetatable({}, {__index=function(_,key) return {Get64=function() return key end} end})
local NatureType, HighlightMode={tree=1},{All=1,None=0,Bottom=2}
local _m={mg={newTask=newEvent(),projectContext=newEvent()},mh={newTask={onLoad=newEvent(),onOpen=newEvent()}},
    onSetPickerOptions=newEvent(),onSetSelectedProject=newEvent(),bh={},sh={harvest={ev_onLoad=newEvent(),ev_refresh=newEvent()}}}
local forest, trees, selected, paused, underCap, placing, enabled, toggles=false,true,true,false,true,false,true,0
local project={CspIsForest=function() return forest end,CspForestEnabled=function() return enabled end,
    CspToggleForest=function() enabled=not enabled toggles=toggles+1 end,
    GetNatureTypeFlag=function(_,flag) return flag==NatureType.tree and trees end,
    ToggleNatureTypeFlag=function(_,flag) assert(flag==NatureType.tree) trees=not trees end}
local Data={Project={IsSelectedOfTypeHarvest=function() return selected end,GetSelected=function() assert(selected) return project end}}
local UIGame={IsPaused=function() return paused end,CspNewForest=function() placing=true end,
    CspPlacingForest=function() return placing end,GetFilenamesAtPath=function() return '' end}
local Project={ProjectUnderCap=function() return underCap end}
local article=(function()
--TIPS
end)()
article:_LoadAllTooltips()
--CONTROLS
local h=_m.mh
for _,handle in ipairs({h.plantOnce,h.replant,h.leaveStumps}) do
    local build=article:GetFunc(handle.TooltipPath())
    assert(build and #build()[1].Text() > 5)
end
underCap=false _m.bh.newForest.OnAction() assert(not placing)
underCap=true _m.bh.newForest.OnAction() assert(placing and _m.bh.newForest.Highlight()==HighlightMode.Bottom)
assert(h.harvestTree.Visible() and h.leaveStumps.Visible() and not h.plantOnce.Visible())
assert(h.leaveStumps.Highlight()==HighlightMode.All)
_m.OnActionSelectedTask(6) assert(not enabled and toggles==1)
h.harvestTree.OnAction() assert(not h.leaveStumps.Visible())
h.leaveStumps.OnAction() assert(toggles==1)
forest=true
assert(h.plantOnce.Visible() and h.replant.Visible() and not h.leaveStumps.Visible())
assert(not h.harvestTree.Visible() and not h.harvestPlant.Visible() and h.plantOnce.Highlight()==HighlightMode.All)
_m.OnActionSelectedTask(1) _m.OnActionSelectedTask(4) _m.OnActionSelectedTask(6) assert(toggles==1)
_m.OnActionSelectedTask(2) assert(enabled and toggles==2 and h.replant.Highlight()==HighlightMode.All)
paused=true h.plantOnce.OnAction() assert(toggles==2)
paused=false h.plantOnce.OnAction() assert(not enabled and toggles==3)
selected=false assert(not h.plantOnce.Visible() and not h.leaveStumps.Visible() and not h.harvestTree.Visible())
'@
    $exercise=$exercise.Replace('--TIPS',$tips).Replace('--CONTROLS',($sections -join [Environment]::NewLine))
    [void]$script.DoString($exercise,$null,'ForestMenu')
}
'PASS Forest menus, Lua bridges, placement, task visibility, hotkeys, tooltips and toggles (Russian + English)'
