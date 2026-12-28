# Publishes a self-contained win-x64 build and compiles the Inno Setup installer.
# Usage: powershell -ExecutionPolicy Bypass -File installer\build.ps1 [-Version 0.1.0] [-PublishOnly]
param([string]$Version = "0.1.0", [switch]$PublishOnly)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root "artifacts\publish"

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root "src\Tray.Windows\PeripheralBattery.Tray.Windows.csproj") `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
if ($PublishOnly) { Get-ChildItem $publish | Select-Object Name, Length; return }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found. Install it (e.g. winget install JRSoftware.InnoSetup) or use -PublishOnly." }

& $iscc "/DAppVersion=$Version" "/DPublishDir=$publish" (Join-Path $PSScriptRoot "WirelessMouseBatteryHub.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed" }
Get-ChildItem (Join-Path $root "artifacts\installer") -Filter *.exe | Select-Object FullName, Length
