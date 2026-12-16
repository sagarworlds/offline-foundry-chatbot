<#
.SYNOPSIS
    Builds the Foundry Local ChatBot application and compiles the Inno Setup installer.
.DESCRIPTION
    1. Publishes the WPF .NET 10 project targeting win-x64.
    2. Searches for Inno Setup compiler (ISCC.exe).
    3. If ISCC is present, compiles installer\FoundryChatBot.iss into an installer .exe.
#>

param (
    [string]$Version = "",
    [switch]$SelfContained = $false
)

$ErrorActionPreference = "Stop"

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "  Foundry AI ChatBot - Build & Package Automation  " -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

$RootPath = $PSScriptRoot
$ProjectPath = Join-Path $RootPath "src\FoundryChatBot"
$CsprojPath = Join-Path $ProjectPath "FoundryChatBot.csproj"
$PublishPath = Join-Path $RootPath "publish"
$InstallerScript = Join-Path $RootPath "installer\FoundryChatBot.iss"
$OutputDir = Join-Path $RootPath "installer\Output"

if (-not $Version) {
    $csprojXml = [xml](Get-Content $CsprojPath)
    $Version = ($csprojXml.Project.PropertyGroup.Version | Select-Object -First 1)
    if (-not $Version) { $Version = "1.0.1" }
}

# Step 1: Clean old publish output
if (Test-Path $PublishPath) {
    Write-Host "`n[1/3] Cleaning previous publish directory..." -ForegroundColor Yellow
    Remove-Item -Recurse -Force $PublishPath
}

# Step 2: Publish .NET 10 WPF Application
Write-Host "`n[2/3] Publishing .NET 10 WPF application (win-x64, v$Version)..." -ForegroundColor Green
$selfContainedValue = if ($SelfContained) { "true" } else { "false" }
$publishArgs = @(
    "publish", $ProjectPath,
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", $selfContainedValue,
    "-p:Version=$Version",
    "-o", $PublishPath
)
Write-Host "Running: dotnet $($publishArgs -join ' ')" -ForegroundColor DarkGray
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet publish failed with exit code $LASTEXITCODE"
    exit $LASTEXITCODE
}

if (-not (Test-Path (Join-Path $PublishPath "FoundryChatBot.exe"))) {
    Write-Error "Publish failed: FoundryChatBot.exe not found in $PublishPath"
    exit 1
}
Write-Host "Application published successfully to: $PublishPath" -ForegroundColor Green

# Step 3: Check for Inno Setup Compiler (ISCC.exe)
Write-Host "`n[3/3] Looking for Inno Setup Compiler (ISCC.exe)..." -ForegroundColor Green

$isccCandidates = @(
    "ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
)

$isccPath = $null
foreach ($candidate in $isccCandidates) {
    if (Get-Command $candidate -ErrorAction SilentlyContinue) {
        $isccPath = (Get-Command $candidate).Source
        break
    }
    if (Test-Path $candidate) {
        $isccPath = $candidate
        break
    }
}

if ($isccPath) {
    Write-Host "Found Inno Setup at: $isccPath" -ForegroundColor Cyan
    Write-Host "Compiling installer: $InstallerScript" -ForegroundColor Green
    
    if (-not (Test-Path $OutputDir)) {
        New-Item -ItemType Directory -Path $OutputDir | Out-Null
    }

    $isccArgs = @(
        "/DMyAppVersion=$Version",
        $InstallerScript
    )
    & $isccPath @isccArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Inno Setup compilation failed with exit code $LASTEXITCODE"
        exit $LASTEXITCODE
    }

    Write-Host "`n==================================================" -ForegroundColor Green
    Write-Host "  Installer generated successfully!               " -ForegroundColor Green
    Write-Host "  Location: $OutputDir\FoundryChatBot-Setup-v$Version.exe" -ForegroundColor Green
    Write-Host "==================================================" -ForegroundColor Green
} else {
    Write-Host "`nInno Setup Compiler (ISCC.exe) was not found in standard paths." -ForegroundColor Yellow
    Write-Host "The application files have been published to: $PublishPath" -ForegroundColor Cyan
    Write-Host "To generate the installer .exe:" -ForegroundColor White
    Write-Host "  1. Install Inno Setup: winget install JRSoftware.InnoSetup" -ForegroundColor White
    Write-Host "  2. Open installer\FoundryChatBot.iss in Inno Setup and click Compile (or re-run this script)." -ForegroundColor White
}
