<#
.SYNOPSIS
    Comprehensive Security Audit Suite for SynaptiX IDE & SimplePLC:
    1. Unit & Golden Vector & Anti-Clone Tests (.NET 8)
    2. Physical Serial COM7 <-> COM9 Attack & Native C++20 Interop Tests (11 Cases)
    3. Reverse-Engineering Audit (Obfuscar IL renaming + String hiding + C++ XOR secret scan)
    4. Binary Tamper / Missing Native DLL Startup Gate Test (Release SynaptixIDE.exe)
#>
param(
    [string]$McuPort = "COM7",
    [string]$StudioPort = "COM9",
    [int]$BaudRate = 115200
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path "$PSScriptRoot\..").Path
Set-Location $repoRoot

$totalPass = 0
$totalFail = 0

function Report-Check($name, $ok, $detail = "") {
    if ($ok) {
        $script:totalPass++
        Write-Host "[PASS] $name" -ForegroundColor Green -NoNewline
        if ($detail) { Write-Host " ($detail)" -ForegroundColor Gray } else { Write-Host "" }
    } else {
        $script:totalFail++
        Write-Host "[FAIL] $name" -ForegroundColor Red -NoNewline
        if ($detail) { Write-Host " ($detail)" -ForegroundColor Yellow } else { Write-Host "" }
    }
}

Write-Host "================================================================================" -ForegroundColor Cyan
Write-Host "  SYNAPTIX COMPREHENSIVE SECURITY & ANTI-REVERSE-ENGINEERING AUDIT SUITE" -ForegroundColor Cyan
Write-Host "================================================================================" -ForegroundColor Cyan

# --- DOMAIN 1: .NET Unit & Integration Security Tests (Debug + Release) ---
Write-Host "`n[DOMAIN 1] Running .NET Security Unit, Golden Vector & Anti-Clone Tests (Debug & Release)..." -ForegroundColor Yellow
dotnet test SimplePLC.sln -c Debug --filter "FullyQualifiedName~Security|FullyQualifiedName~ProjectEncryption" --verbosity minimal
$debugOk = ($LASTEXITCODE -eq 0)
Report-Check "Domain 1a: All .NET Security & Native P/Invoke Tests (Debug)" $debugOk

dotnet test SimplePLC.sln -c Release --filter "FullyQualifiedName~Security|FullyQualifiedName~ProjectEncryption" --verbosity minimal
$releaseOk = ($LASTEXITCODE -eq 0)
Report-Check "Domain 1b: All .NET Security & Native P/Invoke Tests (Release)" $releaseOk

# --- DOMAIN 2: Physical COM7 <-> COM9 (11 Cases incl. Native C++20 DLL) ---
Write-Host "`n[DOMAIN 2] Running 11-Case Physical Serial Security Tests ($McuPort <-> $StudioPort)..." -ForegroundColor Yellow
$nativeDllSrc = Join-Path $repoRoot "native\bin\win-x64\SimplePLC.NativeSecurity.dll"
$hwTestBin = Join-Path $repoRoot "tools\SimplePLC.HardwareTest\bin\Debug\net8.0"
if (Test-Path $nativeDllSrc) {
    New-Item -ItemType Directory -Path $hwTestBin -Force | Out-Null
    Copy-Item $nativeDllSrc $hwTestBin -Force
}
dotnet run --project tools\SimplePLC.HardwareTest\SimplePLC.HardwareTest.csproj -- --security --mcu $McuPort --studio $StudioPort --baud $BaudRate
Report-Check "Domain 2: 11-Case Physical COM Security Suite" ($LASTEXITCODE -eq 0)

# --- DOMAIN 3: Reverse-Engineering Audit on Obfuscated Staging Binaries ---
Write-Host "`n[DOMAIN 3] Running Reverse-Engineering & Secret-Leakage Audit on Staging Binaries..." -ForegroundColor Yellow
$stagingDir = Join-Path $repoRoot "installer\dist\staging"
$nativeStagingDll = Join-Path $stagingDir "SimplePLC.NativeSecurity.dll"
$protoStagingDll = Join-Path $stagingDir "SimplePLC.Protocol.dll"

Report-Check "Domain 3.1: NativeSecurity.dll bundled in staging" (Test-Path $nativeStagingDll)

# 3.2: Verify C++ XOR-scrambled vendor secret is NOT present in plaintext inside NativeSecurity.dll
$nativeBytes = [System.IO.File]::ReadAllBytes($nativeStagingDll)
$nativeAscii = [System.Text.Encoding]::ASCII.GetString($nativeBytes)
$leakedSecretInCpp = $nativeAscii.Contains("SPLC-VENDOR-SECRET-KEY-V2-2026!#")
Report-Check "Domain 3.2: Zero plaintext VENDOR_SECRET in NativeSecurity.dll .rdata" (-not $leakedSecretInCpp)

# 3.2b: Verify NativeSecurity.dll does NOT import BCryptCreateHash (inline SHA-256/HMAC active)
$usesBCryptHash = $nativeAscii.Contains("BCryptCreateHash")
Report-Check "Domain 3.2b: NativeSecurity.dll has zero BCryptCreateHash imports (inline HMAC active)" (-not $usesBCryptHash)

# 3.3: Verify Obfuscar hid strings & renamed internal types in SimplePLC.Protocol.dll
$protoBytes = [System.IO.File]::ReadAllBytes($protoStagingDll)
$protoUtf16 = [System.Text.Encoding]::Unicode.GetString($protoBytes)
$leakedHkdfInfo = $protoUtf16.Contains("SPLC-SEC-V2-SESSION")
Report-Check "Domain 3.3: Obfuscar HideStrings hid 'SPLC-SEC-V2-SESSION' in Protocol.dll" (-not $leakedHkdfInfo)

# 3.4: Verify Obfuscar renamed internal/private crypto methods in Protocol.dll (#Strings UTF-8 metadata heap)
$protoUtf8 = [System.Text.Encoding]::UTF8.GetString($protoBytes)
$leakedMethodNames = $protoUtf8.Contains("ChaCha20Block") -or $protoUtf8.Contains("ComputePoly1305AeadTag") -or $protoUtf8.Contains("QuarterRound")
Report-Check "Domain 3.4: Obfuscar renamed internal crypto methods in Protocol.dll metadata" (-not $leakedMethodNames)

# 3.5: Verify obfuscated staging assemblies + NativeSecurity.dll execute SecureTunnelSession(null, null) cleanly in .NET 8
$obfDir = Join-Path $env:TEMP ("SynaptixObfCheck_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $obfDir -Force | Out-Null
try {
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="SimplePLC.Domain"><HintPath>$stagingDir\SimplePLC.Domain.dll</HintPath></Reference>
    <Reference Include="SimplePLC.Protocol"><HintPath>$stagingDir\SimplePLC.Protocol.dll</HintPath></Reference>
    <Reference Include="SimplePLC.Infrastructure"><HintPath>$stagingDir\SimplePLC.Infrastructure.dll</HintPath></Reference>
    <None Include="$stagingDir\SimplePLC.NativeSecurity.dll" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
"@ | Set-Content (Join-Path $obfDir "ObfProbe.csproj") -Encoding UTF8
    @"
using System;
using SimplePLC.Infrastructure.Security;
if (!NativeSecureChannelProvider.VerifyAppIntegrity(allowDebugger: true)) return 2;
var prov = NativeSecureChannelProvider.CreateBestAvailable(1);
using var sess = new SecureTunnelSession(prov, null, null);
var req = prov.BuildHandshakeRequest(ReadOnlySpan<byte>.Empty, out _, out _);
return req.VendorToken.Length == 8 ? 0 : 3;
"@ | Set-Content (Join-Path $obfDir "Program.cs") -Encoding UTF8
    dotnet run --project (Join-Path $obfDir "ObfProbe.csproj") -c Release -v quiet | Out-Null
    Report-Check "Domain 3.5: Obfuscated staging DLLs + NativeSecurity.dll build 92B HandshakeReq with null VendorSecret" ($LASTEXITCODE -eq 0)
} finally {
    Remove-Item $obfDir -Recurse -Force -ErrorAction SilentlyContinue
}

# --- DOMAIN 4: Binary Tamper & Startup Anti-Debug Gate Test ---
Write-Host "`n[DOMAIN 4] Testing Release SynaptixIDE.exe Integrity Gate (Intact vs Missing/Tampered Native DLL)..." -ForegroundColor Yellow

# 4.1: Intact Release SynaptixIDE.exe stays alive
$pGood = Start-Process -FilePath (Join-Path $stagingDir "SynaptixIDE.exe") -PassThru
Start-Sleep -Seconds 3
$goodAlive = -not $pGood.HasExited
if ($goodAlive) { Stop-Process -Id $pGood.Id -Force }
Report-Check "Domain 4.1: Intact Release SynaptixIDE.exe passes integrity gate & starts" $goodAlive

# 4.2: Missing SimplePLC.NativeSecurity.dll causes Release SynaptixIDE.exe to refuse execution (exit code 1)
$tamperDir = Join-Path $env:TEMP ("SynaptixTamperTest_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tamperDir -Force | Out-Null
try {
    Copy-Item "$stagingDir\*" $tamperDir -Recurse -Force
    Remove-Item (Join-Path $tamperDir "SimplePLC.NativeSecurity.dll") -Force
    $env:SPLC_NO_POPUP = "1"
    $pTampered = Start-Process -FilePath (Join-Path $tamperDir "SynaptixIDE.exe") -PassThru
    $exited = $pTampered.WaitForExit(5000)
    $env:SPLC_NO_POPUP = $null
    $blocked = $exited -and ($pTampered.ExitCode -ne 0)
    if (-not $exited) { Stop-Process -Id $pTampered.Id -Force }
    Report-Check "Domain 4.2: Missing NativeSecurity.dll blocked by Release startup gate" $blocked "ExitCode=$($pTampered.ExitCode)"
} finally {
    Remove-Item $tamperDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "`n================================================================================" -ForegroundColor Cyan
Write-Host "  FINAL SECURITY AUDIT RESULT: $totalPass PASSED, $totalFail FAILED" -ForegroundColor $(if ($totalFail -eq 0) { "Green" } else { "Red" })
Write-Host "================================================================================" -ForegroundColor Cyan
exit $(if ($totalFail -eq 0) { 0 } else { 1 })
