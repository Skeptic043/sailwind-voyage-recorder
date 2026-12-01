#requires -PSEdition Desktop
param(
    [string]$GameManagedDir = 'C:\Steam Games\steamapps\common\Sailwind\Sailwind_Data\Managed',
    [string]$ReferenceDir = '',
    # Virtual Crew's DLL for the navigator fix patch. Defaults to the newest one in Mod Sync's library.
    [string]$VirtualCrewDll = ''
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $ReferenceDir) {
    $ReferenceDir = Join-Path $root '.local/references'
    if (-not (Test-Path -LiteralPath (Join-Path $ReferenceDir 'BepInEx.dll'))) {
        $ReferenceDir = Join-Path $env:LOCALAPPDATA 'SailwindModSynchronizer\packs\default\instance\BepInEx\core'
    }
}
$harmony = $null
try {
    $plugin = Join-Path $root 'bin/Release/net471/VoyageRecorder.dll'
    foreach ($path in @((Join-Path $GameManagedDir 'Assembly-CSharp.dll'), (Join-Path $GameManagedDir 'Oculus.VR.dll'),
        (Join-Path $ReferenceDir 'BepInEx.dll'), (Join-Path $ReferenceDir '0Harmony.dll'),
        (Join-Path $ReferenceDir 'Mono.Cecil.dll'), $plugin)) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Required binding input is missing: $path" }
    }
    foreach ($path in [IO.Directory]::GetFiles($GameManagedDir, 'UnityEngine*.dll')) { [void][Reflection.Assembly]::LoadFrom($path) }
    $oculus = [Reflection.Assembly]::LoadFrom((Join-Path $GameManagedDir 'Oculus.VR.dll'))
    $game = [Reflection.Assembly]::LoadFrom((Join-Path $GameManagedDir 'Assembly-CSharp.dll'))
    foreach ($name in @('BepInEx.dll', '0Harmony.dll')) { [void][Reflection.Assembly]::LoadFrom((Join-Path $ReferenceDir $name)) }
    foreach ($pattern in @('Mono.Cecil*.dll', 'MonoMod*.dll')) {
        foreach ($path in [IO.Directory]::GetFiles($ReferenceDir, $pattern)) { [void][Reflection.Assembly]::LoadFrom($path) }
    }
    $assembly = [Reflection.Assembly]::LoadFrom($plugin)

    # Members the plugin reads directly. A missing one would fail at runtime, not at patch time.
    $all = [Reflection.BindingFlags]'Instance,Static,Public,NonPublic'
    $members = @(
        @('GameState', 'playing'), @('GameState', 'sleeping'), @('GameState', 'inCursorMenu'), @('GameState', 'currentlyLoading'),
        @('GameState', 'currentBoat'), @('GameState', 'lastBoat'), @('GameState', 'day'), @('GameState', 'sleepingInTavern'),
        @('Sun', 'sun'), @('Sun', 'globalTime'),
        @('Wind', 'currentWind'), @('Refs', 'observerMirror'), @('FloatingOriginManager', 'instance'),
        @('FloatingOriginManager', 'GetGlobeCoords'), @('SaveSlots', 'currentSlot'),
        @('NotificationUi', 'instance'), @('NotificationUi', 'ShowNotification'),
        @('Port', 'ports'), @('Port', 'portIndex'), @('Port', 'GetPortName'), @('Port', 'island'), @('Refs', 'islands'),
        @('PickupableBoatMooringRope', 'GetBoatRigidbody'), @('GPButtonDockMooring', 'spring'),
        @('Recovery', 'GetPort'), @('RecoveryPort', 'parentPort'),
        @('GameState', 'justStarted'), @('GameState', 'recovering'), @('GameState', 'onRatlines'),
        @('Refs', 'charController'), @('PlayerSwimming', 'swimming'), @('PlayerSwimming', 'inShallowWater'),
        @('FootstepsAudio', 'currentGroundCol'),
        @('IslandHorizon', 'islandIndex'), @('IslandSceneryScene', 'parentIslandIndex'),
        @('BoatDamage', 'hullDamage'), @('Mission', 'originPort'), @('Mission', 'destinationPort'),
        @('Mission', 'distance'), @('Sun', 'initialTimescale'), @('GameState', 'modData'))
    foreach ($pair in $members) {
        $type = $game.GetType($pair[0], $true)
        if (@($type.GetMember($pair[1], $all)).Count -eq 0) { throw "Missing native member: $($pair[0]).$($pair[1])" }
        Write-Output "MEMBER PASS: $($pair[0]).$($pair[1])"
    }

    Add-Type -Path (Join-Path $PSScriptRoot 'GenerationOnlyPatcher.cs') -ReferencedAssemblies @(
        [HarmonyLib.Harmony].Assembly.Location,
        [MonoMod.Utils.DynamicMethodDefinition].Assembly.Location,
        (Join-Path $ReferenceDir 'Mono.Cecil.dll'))
    [GenerationOnlyPatcher]::Register()
    $harmony = [HarmonyLib.Harmony]::new('voyagerecorder.tests.binding')
    $patchClasses = @($assembly.GetTypes() | Where-Object {
        @($_.GetCustomAttributesData() | Where-Object { $_.AttributeType.FullName -eq 'HarmonyLib.HarmonyPatch' }).Count -gt 0
    } | Where-Object { $_.Name -ne 'NavigatorReadingPatch' } | Sort-Object FullName)
    if ($patchClasses.Count -eq 0) { throw 'No Harmony patch classes were discovered.' }
    foreach ($type in $patchClasses) {
        $patches = $harmony.CreateClassProcessor($type).Patch()
        if ($null -eq $patches -or $patches.Count -eq 0) { throw "Patch produced no binding: $($type.FullName)" }
        Write-Output "IL GENERATION PASS: $($type.FullName) ($($patches.Count) target(s))"
    }
    # The navigator fix patch targets Virtual Crew, which only BepInEx's loader can find in game, so it is bound
    # here against Virtual Crew's own DLL.
    if (-not $VirtualCrewDll) {
        $library = Join-Path $env:LOCALAPPDATA 'SailwindModSynchronizer\library\mods\com.zorkinian.virtualcrew'
        if (Test-Path -LiteralPath $library) {
            $VirtualCrewDll = @(Get-ChildItem -LiteralPath $library -Directory | Where-Object { $_.Name -as [version] } |
                Sort-Object { [version]$_.Name } -Descending | ForEach-Object { Join-Path $_.FullName 'extracted\SailwindVirtualCrew\SailwindVirtualCrew.dll' } |
                Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1)[0]
        }
    }
    if ($VirtualCrewDll) {
        $virtualCrew = [Reflection.Assembly]::LoadFrom($VirtualCrewDll)
        $navigatorPatch = $assembly.GetType('VoyageRecorder.Plugin+NavigatorReadingPatch', $true)
        $target = $navigatorPatch.GetMethod('Bind', $all).Invoke($null, @($virtualCrew))
        if ($null -eq $target) { throw "Virtual Crew's navigator reading method was not found in $VirtualCrewDll" }
        $postfix = [HarmonyLib.HarmonyMethod]::new($navigatorPatch.GetMethod('Postfix', $all))
        [void]$harmony.Patch($target, $null, $postfix)
        Write-Output "IL GENERATION PASS: VoyageRecorder.Plugin+NavigatorReadingPatch against $VirtualCrewDll"
    } else {
        Write-Output 'SKIP: navigator fix patch (no Virtual Crew DLL found; pass -VirtualCrewDll)'
    }
    [GenerationOnlyPatcher]::VerifyInvalidPrefixRejected($harmony)
    Write-Output 'CONTROL PASS: Harmony rejected an invalid prefix argument through the generation-only backend.'
    Write-Output "Generated replacements for $($patchClasses.Count) patch classes. No gameplay target or plugin Awake was invoked."
} catch {
    Write-Error "Native binding failed: $($_.Exception.ToString())" -ErrorAction Continue
    exit 1
} finally {
    if ($null -ne $harmony) {
        try { $harmony.UnpatchSelf() }
        catch { Write-Error "Failed to remove isolated patches: $($_.Exception.Message)" -ErrorAction Continue; exit 1 }
    }
}
exit 0
