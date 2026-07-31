[CmdletBinding()]
param(
    [ValidateRange(1, 65535)]
    [int]$Port = 8765
)

$ErrorActionPreference = "Stop"
$testPages = if (Test-Path (Join-Path $PSScriptRoot "TestPages")) {
    Join-Path $PSScriptRoot "TestPages"
}
else {
    Join-Path $PSScriptRoot "..\test-pages"
}
$testPages = (Resolve-Path $testPages).Path

if (Get-Command py -ErrorAction SilentlyContinue) {
    Write-Host "Open http://localhost:$Port/live-regions.html"
    & py -m http.server $Port --directory $testPages
}
elseif (Get-Command python -ErrorAction SilentlyContinue) {
    Write-Host "Open http://localhost:$Port/live-regions.html"
    & python -m http.server $Port --directory $testPages
}
else {
    throw "Python was not found. Serve the TestPages folder with any local HTTP server."
}
