# Builds release artifacts for Wireless Mouse Battery Hub.
#   artifacts\publish\   self-contained single-file exe
#   artifacts\installer\ Inno Setup installer (unless -PublishOnly)
#   artifacts\release\   files to upload: the installer + SHA256SUMS.txt (with -PublishOnly: a portable exe for local testing)
# Usage: powershell -ExecutionPolicy Bypass -File installer\build.ps1 [-Version X.Y.Z] [-PublishOnly]
# Version defaults to <Version> in Directory.Build.props.
param([string]$Version, [switch]$PublishOnly)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
if (-not $Version) { $Version = ([xml](Get-Content (Join-Path $root "Directory.Build.props"))).Project.PropertyGroup.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid version '$Version'" }
Write-Host "Building version $Version"

$publish = Join-Path $root "artifacts\publish"
$installerOut = Join-Path $root "artifacts\installer"
$release = Join-Path $root "artifacts\release"
foreach ($d in $publish, $installerOut, $release) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }

dotnet publish (Join-Path $root "src\Tray.Windows\PeripheralBattery.Tray.Windows.csproj") `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

New-Item -ItemType Directory -Force $release | Out-Null

if ($PublishOnly) {
    # Local testing only; releases ship just the installer.
    Copy-Item (Join-Path $publish "WirelessMouseBatteryHub.exe") (Join-Path $release "WirelessMouseBatteryHub-$Version-win-x64-portable.exe")
}
else {
    $iscc = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw "Inno Setup 6 not found. Install it (e.g. winget install JRSoftware.InnoSetup) or use -PublishOnly." }

    & $iscc "/Q" "/DAppVersion=$Version" "/DPublishDir=$publish" (Join-Path $PSScriptRoot "WirelessMouseBatteryHub.iss")
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed" }
    Copy-Item (Join-Path $installerOut "WirelessMouseBatteryHub-$Version-setup.exe") $release
}

$sums = Get-ChildItem $release -Filter *.exe | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
Set-Content (Join-Path $release "SHA256SUMS.txt") $sums
Get-ChildItem $release | Select-Object Name, Length
