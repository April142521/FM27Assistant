param(
    [string]$GameDir = "D:\steam\steamapps\common\Football Manager 27"
)

$ErrorActionPreference = "Stop"

$srcDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$distDir = Join-Path $srcDir "dist"
$bepDir = Join-Path $GameDir "BepInEx"
$coreDir = Join-Path $bepDir "core"
$interopDir = Join-Path $bepDir "interop"
$dotnetDir = Join-Path $GameDir "dotnet"
$pluginsDir = Join-Path $bepDir "plugins\FM27TrainingScheduler"

if (-not (Test-Path $interopDir)) {
    throw "BepInEx interop directory not found at '$interopDir'. Please launch FM27 once through Steam so BepInEx generates the interop assemblies."
}

$csc = Get-ChildItem "C:\Program Files\Microsoft Visual Studio" -Recurse -Filter "csc.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -like "*Roslyn\csc.exe" } |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $csc -or -not (Test-Path $csc)) {
    throw "Roslyn csc.exe not found under Visual Studio."
}

New-Item -ItemType Directory -Force -Path $distDir, $pluginsDir | Out-Null

$testsDir = Join-Path $srcDir "tests"
$csFiles = Get-ChildItem -Path $srcDir -Filter "*.cs" -Recurse |
    Where-Object {
        $_.FullName -notlike "$distDir\*" -and
        $_.FullName -notlike "$testsDir\*" -and
        $_.FullName -notlike "*\obj\*" -and
        $_.FullName -notlike "*\bin\*"
    } |
    Select-Object -ExpandProperty FullName

if (-not $csFiles -or $csFiles.Count -eq 0) {
    throw "No .cs source files found in $srcDir."
}

$refFiles = @()

$bclNames = @(
    "System.Private.CoreLib.dll",
    "mscorlib.dll",
    "System.Core.dll",
    "System.Runtime.dll",
    "System.Runtime.Extensions.dll",
    "System.Runtime.InteropServices.dll",
    "System.Collections.dll",
    "System.Linq.dll",
    "System.Console.dll",
    "System.Text.Encoding.dll",
    "System.IO.FileSystem.dll",
    "System.Threading.dll",
    "netstandard.dll"
)
foreach ($name in $bclNames) {
    $p = Join-Path $dotnetDir $name
    if (Test-Path $p) { $refFiles += $p }
}

$bepNames = @(
    "BepInEx.Core.dll",
    "BepInEx.Unity.Common.dll",
    "BepInEx.Unity.IL2CPP.dll",
    "0Harmony.dll",
    "Il2CppInterop.Common.dll",
    "Il2CppInterop.Runtime.dll",
    "Il2CppInterop.HarmonySupport.dll"
)
foreach ($name in $bepNames) {
    $p = Join-Path $coreDir $name
    if (Test-Path $p) { $refFiles += $p }
}

$interopNames = @(
    "Il2Cppmscorlib.dll",
    "UnityEngine.CoreModule.dll",
    "UnityEngine.IMGUIModule.dll",
    "FM.GamePlugin.dll",
    "FM.UI.dll",
    "SI.Bindable.dll",
    "SI.Bindable.Reference.Core.dll",
    "SI.Core.dll",
    "SI.Interop.dll"
)
foreach ($name in $interopNames) {
    $p = Join-Path $interopDir $name
    if (Test-Path $p) { $refFiles += $p }
}

$outDll = Join-Path $distDir "FM27TrainingScheduler.dll"
$refArgs = $refFiles | ForEach-Object { "/r:$_" }

$argsList = @(
    "/nologo",
    "/noconfig",
    "/target:library",
    "/optimize+",
    "/langversion:latest",
    "/nostdlib+",
    "/out:$outDll"
) + $refArgs + $csFiles

Write-Host "Compiler: $csc"
Write-Host "Sources : $($csFiles.Count) file(s)"
Write-Host "Refs    : $($refFiles.Count) assembly(ies)"

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$targetDll = Join-Path $pluginsDir "FM27TrainingScheduler.dll"
$bakFile = Join-Path $pluginsDir "FM27TrainingScheduler.old"
if (Test-Path $bakFile) {
    Remove-Item $bakFile -Force -ErrorAction SilentlyContinue
}
if (Test-Path $targetDll) {
    try {
        Remove-Item $targetDll -Force -ErrorAction Stop
    } catch {
        Move-Item $targetDll $bakFile -Force
        Write-Host "Existing DLL is locked by running game; renamed old file to FM27TrainingScheduler.old (restart FM27 to load new version)."
    }
}
Copy-Item $outDll $targetDll -Force
Write-Host "Build & deploy succeeded -> $targetDll"

$oldAssistant = Join-Path $bepDir "plugins\FM27Assistant\FM27Assistant.dll"
if (Test-Path $oldAssistant) {
    Write-Warning "Detected FM27Assistant.dll at '$oldAssistant'. Remove it to avoid duplicate training schedule triggers and hot-path lag."
}
