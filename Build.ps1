param(
    [string]$GameManagedDir = 'C:\Steam Games\steamapps\common\Sailwind\Sailwind_Data\Managed',
    [string]$ReferenceDir = '',
    # The folder with Virtual Crew 0.4.1 or newer: SailwindVirtualCrew.dll and SailwindVirtualCrew.Core.dll.
    [string]$VirtualCrewDir = (Join-Path $PSScriptRoot '.local\virtualcrew'),
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($ReferenceDir)) {
    $localReferences = Join-Path $projectRoot '.local\references'
    if (Test-Path -LiteralPath (Join-Path $localReferences 'BepInEx.dll')) {
        $ReferenceDir = $localReferences
    } else {
        $ReferenceDir = Join-Path $env:LOCALAPPDATA 'SailwindModSynchronizer\packs\default\instance\BepInEx\core'
    }
}

foreach ($required in @(
    (Join-Path $GameManagedDir 'Assembly-CSharp.dll'),
    (Join-Path $GameManagedDir 'Oculus.VR.dll'),
    (Join-Path $GameManagedDir 'UnityEngine.CoreModule.dll'),
    (Join-Path $ReferenceDir 'BepInEx.dll'),
    (Join-Path $ReferenceDir '0Harmony.dll'),
    (Join-Path $VirtualCrewDir 'SailwindVirtualCrew.dll'),
    (Join-Path $VirtualCrewDir 'SailwindVirtualCrew.Core.dll')
)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required build reference is missing: $required"
    }
}

& dotnet build (Join-Path $projectRoot 'VoyageRecorder.csproj') -c $Configuration `
    "-p:GameManagedDir=$GameManagedDir" "-p:ReferenceDir=$ReferenceDir" "-p:VirtualCrewDir=$VirtualCrewDir"
if ($LASTEXITCODE -ne 0) { throw "Voyage Recorder build failed with exit code $LASTEXITCODE." }
