#requires -PSEdition Desktop
param(
    [string]$GameManagedDir = 'C:\Steam Games\steamapps\common\Sailwind\Sailwind_Data\Managed',
    [string]$ReferenceDir = '',
    [string]$VirtualCrewDir = ''
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $ReferenceDir) {
    $ReferenceDir = Join-Path $root '.local/references'
    if (-not (Test-Path -LiteralPath (Join-Path $ReferenceDir 'BepInEx.dll'))) {
        $ReferenceDir = Join-Path $env:LOCALAPPDATA 'SailwindModSynchronizer\packs\default\instance\BepInEx\core'
    }
}
if (-not $VirtualCrewDir) { $VirtualCrewDir = Join-Path $root '.local/virtualcrew' }
$harmony = $null
try {
    $plugin = Join-Path $root 'bin/Release/net471/VoyageRecorder.dll'
    foreach ($path in @((Join-Path $GameManagedDir 'Assembly-CSharp.dll'), (Join-Path $GameManagedDir 'Oculus.VR.dll'),
        (Join-Path $ReferenceDir 'BepInEx.dll'), (Join-Path $ReferenceDir '0Harmony.dll'),
        (Join-Path $ReferenceDir 'Mono.Cecil.dll'), (Join-Path $VirtualCrewDir 'SailwindVirtualCrew.dll'),
        (Join-Path $VirtualCrewDir 'SailwindVirtualCrew.Core.dll'), $plugin)) {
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
    # Virtual Crew is optional and isn't loaded yet: every type must load without it, as Harmony's PatchAll needs.
    $types = $assembly.GetTypes()
    Write-Output "LOAD PASS: all $($types.Count) types load without Virtual Crew"
    $patchClasses = @($types | Where-Object {
        @($_.GetCustomAttributesData() | Where-Object { $_.AttributeType.FullName -eq 'HarmonyLib.HarmonyPatch' }).Count -gt 0
    } | Sort-Object FullName)
    if ($patchClasses.Count -eq 0) { throw 'No Harmony patch classes were discovered.' }
    foreach ($type in $patchClasses) {
        $patches = $harmony.CreateClassProcessor($type).Patch()
        if ($null -eq $patches -or $patches.Count -eq 0) { throw "Patch produced no binding: $($type.FullName)" }
        Write-Output "IL GENERATION PASS: $($type.FullName) ($($patches.Count) target(s))"
    }
    # What Voyage Recorder makes of Virtual Crew's API objects, built by its assemblies' constructors.
    $core = [Reflection.Assembly]::LoadFrom((Join-Path $VirtualCrewDir 'SailwindVirtualCrew.Core.dll'))
    $crew = [Reflection.Assembly]::LoadFrom((Join-Path $VirtualCrewDir 'SailwindVirtualCrew.dll'))
    $link = $assembly.GetType('VoyageRecorder.CrewNavigatorLink', $true)
    function New-Api($library, [string]$name, [object[]]$values) {
        $constructor = @($library.GetType("SailwindVirtualCrew.Api.$name", $true).GetConstructors($all) |
            Where-Object { $_.GetParameters().Count -eq $values.Count })[0]
        return $constructor.Invoke($values)
    }
    function Assert([bool]$passed, [string]$what) {
        if (-not $passed) { throw "Virtual Crew check failed: $what" }
        Write-Output "CREW PASS: $what"
    }
    function Get-Fix([string]$tool, [bool]$failed, [bool]$hasLat, [double]$lat, [bool]$hasLon, [double]$lon, [bool]$hasSpeed, [double]$error) {
        $instrument = [Enum]::Parse($core.GetType('SailwindVirtualCrew.Api.NavigatorInstrument', $true), $tool)
        $at = New-Api $core 'GameHours' @([double]100)
        $reading = New-Api $core 'CrewNavigatorReading' @('crew-1', $instrument, $at, $failed, $null, $hasLat, $lat, $hasLon, $lon, $hasSpeed, [double]5, $null, $null, $error)
        return $link.GetMethod('Fix', $all).Invoke($null, @($reading))
    }
    $fix = Get-Fix 'SunCompass' $false $true 31.13 $false 0 $false 0.5
    Assert ($fix.Tool -eq 'sun-compass' -and $fix.Lat -eq 31.25 -and $null -eq $fix.Lon -and $fix.Error -eq 0.5) 'a sun compass reading gives a latitude with its error'
    $fix = Get-Fix 'Chronocompass' $false $true 35 $true (-4.6) $false 5
    Assert ($fix.Lat -eq 35 -and $fix.Lon -eq -4.5 -and $fix.Error -eq 5) 'a chronocompass reading gives both coordinates'
    Assert ($null -eq (Get-Fix 'Quadrant' $true $false 0 $false 0 $false 0)) 'a failed reading gives no fix'
    Assert ($null -eq (Get-Fix 'ChipLog' $false $false 0 $false 0 $true 0)) 'a chip log reading gives no fix'

    function New-Chain([bool]$absolute, [int]$count) {
        $chain = [Activator]::CreateInstance(@($crew, $core | ForEach-Object { $_.GetTypes() } | Where-Object { $_.Name -eq 'DeadReckoningChainSaveData' })[0])
        $chain.id = 7; $chain.startHours = 10; $chain.anchorAbsolute = $absolute; $chain.anchorLatitude = 30; $chain.anchorLongitude = 5
        $legType = @($crew, $core | ForEach-Object { $_.GetTypes() } | Where-Object { $_.Name -eq 'DeadReckoningLegSaveData' })[0]
        for ($i = 0; $i -lt $count; $i++) {
            $leg = [Activator]::CreateInstance($legType)
            $leg.startHours = 10 + $i; $leg.endHours = 11 + $i; $leg.knots = 6; $leg.navigator = 'Sam'
            [void]$chain.legs.Add($leg)
        }
        return New-Api $crew 'NavigatorReckoningChain' @($chain, [double]0)
    }
    $latest = $link.GetMethod('LatestLeg', $all)
    $chain = New-Chain $true 2
    $leg = $latest.Invoke($null, @($chain))
    Assert ($leg.FromLat -eq $chain.Legs[0].EndLatitude -and $leg.FromLon -eq $chain.Legs[0].EndLongitude -and
        $leg.Lat -eq $chain.Legs[1].EndLatitude -and $leg.Lon -eq $chain.Legs[1].EndLongitude -and
        ($leg.Lat -ne $leg.FromLat -or $leg.Lon -ne $leg.FromLon) -and $leg.Hours -eq 1 -and $leg.Knots -eq 6 -and
        $leg.Navigator -eq 'Sam' -and $leg.Error -eq $chain.ErrorDegrees) 'the newest leg runs from the end of the one before it'
    $leg = $latest.Invoke($null, @(New-Chain $true 1))
    Assert ($leg.FromLat -eq 30 -and $leg.FromLon -eq 5) 'a first leg runs from where the reckoning began'
    Assert ($null -eq $latest.Invoke($null, @(New-Chain $false 1))) 'a leg from an uncharted start is left out'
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
