<#
.SYNOPSIS
    Builds SimplePLC.NativeSecurity.dll (win-x64) using CMake + MSVC (or x86_64-w64-mingw32-g++).
.PARAMETER RequireNative
    Fail with non-zero exit code if no x64 C++ compiler/CMake toolchain is available.
#>
param(
    [switch]$RequireNative = $false
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $scriptDir "SimplePLC.NativeSecurity"
$buildDir = Join-Path $scriptDir "build-win-x64"
$outDir = Join-Path $scriptDir "bin\win-x64"
$outDll = Join-Path $outDir "SimplePLC.NativeSecurity.dll"

New-Item -ItemType Directory -Path $outDir -Force | Out-Null

# 1. Try CMake + MSVC x64 (PATH or Visual Studio bundled CMake via vswhere)
$cmakePath = $null
$cmakeCmd = Get-Command "cmake" -ErrorAction SilentlyContinue
if ($cmakeCmd) { $cmakePath = $cmakeCmd.Source }
if (-not $cmakePath) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if ($vsPath) {
            $candidate = Join-Path $vsPath "Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
            if (Test-Path $candidate) {
                $cmakePath = $candidate
            }
        }
    }
}

if ($cmakePath) {
    Write-Host "[NativeBuild] Building SimplePLC.NativeSecurity.dll via CMake ($cmakePath, x64 Release)..." -ForegroundColor Cyan
    & $cmakePath -S $srcDir -B $buildDir -A x64
    if ($LASTEXITCODE -ne 0) { throw "CMake configure failed ($LASTEXITCODE)." }
    & $cmakePath --build $buildDir --config Release
    if ($LASTEXITCODE -ne 0) { throw "CMake build failed ($LASTEXITCODE)." }

    $builtDll = Get-ChildItem -Path $buildDir -Recurse -Filter "SimplePLC.NativeSecurity.dll" | Select-Object -First 1
    if (-not $builtDll) { throw "SimplePLC.NativeSecurity.dll not found in $buildDir." }

    Copy-Item $builtDll.FullName $outDll -Force
    Write-Host "[PASS] Built $outDll" -ForegroundColor Green
    exit 0
}

# 2. Try x86_64-w64-mingw32-g++
$mingw64 = Get-Command "x86_64-w64-mingw32-g++" -ErrorAction SilentlyContinue
if ($mingw64) {
    Write-Host "[NativeBuild] Building SimplePLC.NativeSecurity.dll via x86_64-w64-mingw32-g++..." -ForegroundColor Cyan
    & $mingw64.Source -std=c++20 -O2 -shared -DSPLC_NATIVE_EXPORTS `
        -I "$srcDir\include" `
        "$srcDir\src\splc_native_security.cpp" `
        -lbcrypt -static-libgcc -static-libstdc++ `
        -o $outDll
    if ($LASTEXITCODE -ne 0) { throw "g++ build failed ($LASTEXITCODE)." }
    Write-Host "[PASS] Built $outDll" -ForegroundColor Green
    exit 0
}

$msg = "[WARN] No x64 C++ toolchain (CMake+MSVC or x86_64-w64-mingw32-g++) found. Skipping native DLL build; .NET will use ManagedSecureCryptoEngine fallback."
if ($RequireNative) {
    Write-Error $msg
    exit 1
} else {
    Write-Warning $msg
    exit 0
}
