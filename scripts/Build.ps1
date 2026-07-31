[CmdletBinding()]
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [switch]$InstallBrowserCompanion
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$version = "0.2.10"
$packageName = "ARIA-Testify-Live-Monitor-$version-$Runtime"
$distRoot = Join-Path $root "dist"
$packageRoot = Join-Path $distRoot $packageName
$appOut = Join-Path $packageRoot "App"
$bridgeOut = Join-Path $packageRoot "BrowserBridge"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK is required. Install it from https://dotnet.microsoft.com/download/dotnet/8.0"
}

Remove-Item $packageRoot -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $appOut, $bridgeOut | Out-Null

Write-Host "Publishing desktop app for $Runtime..."
dotnet publish (Join-Path $root "src\AriaTestify.LiveMonitor\AriaTestify.LiveMonitor.csproj") `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -o $appOut `
    /p:PublishSingleFile=true `
    /p:IncludeNativeLibrariesForSelfExtract=true `
    /p:DebugType=None `
    /p:DebugSymbols=false

Write-Host "Publishing browser bridge for $Runtime..."
dotnet publish (Join-Path $root "src\AriaTestify.BrowserBridge\AriaTestify.BrowserBridge.csproj") `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -o $bridgeOut `
    /p:PublishSingleFile=true `
    /p:IncludeNativeLibrariesForSelfExtract=true `
    /p:DebugType=None `
    /p:DebugSymbols=false

Copy-Item (Join-Path $root "browser-extension") (Join-Path $packageRoot "BrowserExtension") -Recurse
Copy-Item (Join-Path $root "test-pages") (Join-Path $packageRoot "TestPages") -Recurse
Copy-Item (Join-Path $root "README.md") $packageRoot
Copy-Item (Join-Path $root "LICENSE") $packageRoot
Copy-Item (Join-Path $root "scripts\Install-BrowserCompanion.ps1") $packageRoot
Copy-Item (Join-Path $root "scripts\Uninstall-BrowserCompanion.ps1") $packageRoot
Copy-Item (Join-Path $root "scripts\Start-TestServer.ps1") $packageRoot
Copy-Item (Join-Path $root "scripts\Test-BrowserCompanion.ps1") $packageRoot

$zipPath = Join-Path $distRoot "$packageName.zip"
Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $packageRoot "*") -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host ""
Write-Host "Build complete:"
Write-Host "  App: $appOut"
Write-Host "  Package: $zipPath"

if ($InstallBrowserCompanion) {
    Write-Host ""
    Write-Host "Installing browser companion registration..."
    & (Join-Path $root "scripts\Install-BrowserCompanion.ps1") `
        -BridgePath (Join-Path $bridgeOut "AriaTestify.BrowserBridge.exe") `
        -Browser Both
}
else {
    Write-Host ""
    Write-Host "Native messaging is not registered by a normal build."
    Write-Host "Run this next:"
    Write-Host "  & '$packageRoot\Install-BrowserCompanion.ps1' -Browser Both"
    Write-Host "Or rebuild with -InstallBrowserCompanion."
}
