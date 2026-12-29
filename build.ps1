param($Game='D:\SteamLibrary\steamapps\common\Castle Story',$Cecil="$PSScriptRoot\build\Mono.Cecil.dll",[switch]$FrameDiagnostics)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
if((Get-FileHash -LiteralPath $Cecil).Hash -ne 'C41BDB9FFD3C5F6E17D2382C1012D73703E035E3F1100245FDD4E08C8DC6EB5B'){throw 'Expected Mono.Cecil 0.11.6 net40'}
$m=Join-Path $Game 'Castle Story_Data\Managed'
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
node src\BakeBallista.js
if($LASTEXITCODE){throw "Ballista mesh bake failed"}
Copy-Item $Cecil mod\Mono.Cecil.dll -Force
$refs='MoonSharp.Interpreter','Smooth.Foundations','mscorlib','System','System.Core','UnityEngine','UnityEngine.UI','Assembly-CSharp-firstpass','Brix.Core','brix-common','UnityEngine.Networking'|ForEach-Object {"/r:$m\$_.dll"}
if($FrameDiagnostics){$refs+='/define:CSP_FRAME_DIAGNOSTICS'}
& $csc /nologo /codepage:65001 /target:library /optimize+ /nostdlib /noconfig /out:mod\CastleStoryPlus.dll $refs src\EnemySearch.cs src\ObstacleSearch.cs src\ForestTree.cs src\ForestClock.cs src\ForestGrowth.cs src\ForestSave.cs src\ForestNetwork.cs src\ForestSeedlings.cs src\ForestGuard.cs src\ForestLayout.cs src\ForestLabor.cs src\ForestOrders.cs src\ForestZone.cs src\ForestCut.cs src\ForestPreview.cs src\ForestMenu.cs src\FogVision.cs src\CrewRefresh.cs src\BricktronGroups.cs src\GroupSave.cs src\GroupLabels.cs src\ImprintCleanup.cs src\TutorialCleanup.cs src\RtsMode.cs src\RtsNetwork.cs src\PingNetwork.cs src\MapPings.cs src\PingIcon.cs src\RtsUI.cs src\RtsControls.cs src\BuildClaims.cs src\RtsLogistics.cs src\UnitBars.cs src\StoryProbe.cs src\PlusSettings.cs src\QueuePressure.cs src\Ballista.cs src\BallistaModel.cs src\BallistaRack.cs src\BallistaFire.cs src\BallistaAim.cs src\BoltSupply.cs src\BallistaNetwork.cs src\BallistaIcons.cs src\BallistaUI.cs src\BallistaCrew.cs src\BoltEffects.cs src\PlusRecipes.cs src\MaceKit\Runtime.cs src\MaceKit\ImpactAudio.cs src\ResourceHUD\ResourceHUD.cs /resource:ArtSource\MaceKit\models.bin,models /resource:ArtSource\MaceKit\Icon.png,icon /resource:ArtSource\MaceKit\MaceIcon.png,mace /resource:ArtSource\MaceKit\BeltIcon.png,belt /resource:ArtSource\MaceKit\BootsIcon.png,boots /resource:build\Ballista.icons,Ballista.icons /resource:build\Ballista.mesh,Ballista.mesh
if($LASTEXITCODE){throw 'Runtime compile failed'}
& $csc /nologo /codepage:65001 /target:library /optimize+ /r:mod\Mono.Cecil.dll /out:mod\Patch.dll src\Patch.cs src\RtsModePatch.cs src\RtsControlsPatch.cs src\BuildClaimsPatch.cs src\RtsLogisticsPatch.cs src\MemoryPatch.cs src\CompassCleanupPatch.cs src\ImprintCleanupPatch.cs src\AnimationMemoryPatch.cs src\PathMemoryPatch.cs src\PathCleanupPatch.cs src\LocatorCleanupPatch.cs src\SceneCleanupPatch.cs src\VisionCleanupPatch.cs src\RenderMemoryPatch.cs src\ObserversPatch.cs src\QueuePressurePatch.cs src\ObstaclePatch.cs src\ForestOrderPatch.cs src\ForestGuardPatch.cs src\ForestSavePatch.cs src\ForestZonePatch.cs src\ForestCutPatch.cs src\ForestMenuPatch.cs src\FogPatch.cs src\StoragePatch.cs src\EnemySearchPatch.cs src\CongestionPatch.cs src\PlusRecipes.cs src\MaceKit\Patch.cs src\MaceKit\ImpactPatch.cs src\ResourceHUD\Patch.cs
if($LASTEXITCODE){throw 'Patch compile failed'}

} finally { Pop-Location }
