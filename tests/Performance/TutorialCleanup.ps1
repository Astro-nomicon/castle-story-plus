param([Parameter(Mandatory=$true)][string]$Game)
$ErrorActionPreference='Stop'
Add-Type -Path "$PSScriptRoot\..\..\src\TutorialCleanup.cs"
[void][Reflection.Assembly]::LoadFrom("$Game\Castle Story_Data\Managed\MoonSharp.Interpreter.dll")
$path='Info/Lua/LTD.lua'
$source=[IO.File]::ReadAllText("$Game/$path")
if([TutorialCleanup]::Menu($source,'Info/Lua/Other.lua') -ne $source){throw 'Unrelated file changed'}
foreach($newline in @("`n","`r`n")){
    $code=($source -replace '\r?\n',$newline)
    $patched=[TutorialCleanup]::Menu($code,$path)
    if($patched -eq $code -or [TutorialCleanup]::Menu($patched,$path) -ne $patched){throw 'Expected exactly one patch'}
    $start=$patched.IndexOf('function DisconnectLTD()')
    $end=$patched.IndexOf($newline+'end',$start)
    if($start -lt 0 -or $end -lt 0){throw 'Missing tutorial cleanup'}
    $test=@'
local hk_SlowUpdate, TutorialUpdate, NextTooltip = {}, {}, {}
local theTooltipBuilder, theTooltip
local button, released, valid = {}, {}, {}
local function IsNilOrReleased(o) return o == nil or o == released end
local updates, buttons = 0, 0
local Hooks = {}
function Hooks.Disconnect(signal, callback)
    if signal == hk_SlowUpdate and callback == TutorialUpdate then
        updates = updates + 1
    elseif signal == button and callback == NextTooltip then
        buttons = buttons + 1
    else
        error('wrong hook')
    end
end
setmetatable(released, {__index = function() error('accessed released tooltip') end})
valid.hk_OnPressNext = button
'@
    $test+=$newline+$patched.Substring($start,$end-$start+$newline.Length+3)+$newline
    $test+=@'
local function close(tooltip)
    theTooltipBuilder, theTooltip = {}, tooltip
    DisconnectLTD()
    assert(theTooltip == nil and theTooltipBuilder == nil)
end
close(valid)
close(released)
close(nil)
close(valid)
assert(updates == 4 and buttons == 2)
'@
    [void][MoonSharp.Interpreter.Script]::new().DoString($test,$null,'TutorialCleanup')
}
'PASS live, released and missing tooltip, reopening, LF and CRLF, unrelated scripts'
