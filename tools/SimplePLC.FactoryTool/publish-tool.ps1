param(
    [string]$OutputDir = "dist\SynaptixFactoryTool",
    [string]$KeysSourceDir = ""
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " Publishing SynaptixFactoryTool (win-x64 Single-File)" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

Stop-Process -Name SynaptixFactoryTool -Force -ErrorAction SilentlyContinue

$projectPath = Join-Path $PSScriptRoot "SimplePLC.FactoryTool.csproj"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$resolvedOut = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repoRoot $OutputDir }

if (Test-Path $resolvedOut) {
    Remove-Item -Path (Join-Path $resolvedOut "SynaptixFactoryTool.exe") -Force -ErrorAction SilentlyContinue
}

Write-Host "[1/3] Running dotnet publish..." -ForegroundColor Yellow
dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o $resolvedOut

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# Remove pdb from distribution folder for clean release package
Get-ChildItem -Path $resolvedOut -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "[2/3] Copying README.md..." -ForegroundColor Yellow
Copy-Item -Path (Join-Path $PSScriptRoot "README.md") -Destination (Join-Path $resolvedOut "README.md") -Force

$keysOut = Join-Path $resolvedOut "Keys"
Write-Host "[3/3] Preparing Keys/ folder..." -ForegroundColor Yellow
if (-not [string]::IsNullOrWhiteSpace($KeysSourceDir) -and (Test-Path $KeysSourceDir)) {
    New-Item -ItemType Directory -Path $keysOut -Force | Out-Null
    Copy-Item -Path (Join-Path $KeysSourceDir "*") -Destination $keysOut -Force
} elseif (-not (Test-Path $keysOut) -or ((Get-ChildItem -Path $keysOut -Filter "*.pem" -ErrorAction SilentlyContinue).Count -eq 0)) {
    $cliProj = Join-Path $repoRoot "tools\SimplePLC.ProvisioningCli\SimplePLC.ProvisioningCli.csproj"
    dotnet run --project $cliProj -- init-dev-keys --out-dir $keysOut
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to initialize default Keys/ bundle via ProvisioningCli."
    }
} else {
    Write-Host "      Existing Keys/ folder preserved." -ForegroundColor DarkGray
}

Write-Host ""
Write-Host "[DONE] Package ready at: $resolvedOut" -ForegroundColor Green
Get-ChildItem -Path $resolvedOut | Select-Object Name, Length | Format-Table -AutoSize
