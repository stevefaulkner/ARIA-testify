[CmdletBinding()]
param(
    [string]$BridgePath,
    [ValidateSet("Chrome", "Edge", "Both")]
    [string]$Browser = "Both",
    [string]$ExtensionId = "eejpigfhlmimbmfhflgimdmkdpphcffl"
)

$ErrorActionPreference = "Stop"
$hostName = "com.ariatestify.live_monitor"

function Resolve-BridgeExecutable {
    param([string]$RequestedPath)

    if (-not [string]::IsNullOrWhiteSpace($RequestedPath)) {
        if (-not (Test-Path $RequestedPath -PathType Leaf)) {
            throw "Browser bridge not found: $RequestedPath"
        }
        return (Resolve-Path $RequestedPath).Path
    }

    $candidates = @(
        (Join-Path $PSScriptRoot "BrowserBridge\AriaTestify.BrowserBridge.exe"),
        (Join-Path $PSScriptRoot "..\BrowserBridge\AriaTestify.BrowserBridge.exe")
    )

    $distRoot = Join-Path $PSScriptRoot "..\dist"
    if (Test-Path $distRoot -PathType Container) {
        $latest = Get-ChildItem $distRoot -Directory -Filter "ARIA-Testify-Live-Monitor-*-win-*" -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            ForEach-Object { Join-Path $_.FullName "BrowserBridge\AriaTestify.BrowserBridge.exe" } |
            Where-Object { Test-Path $_ -PathType Leaf } |
            Select-Object -First 1
        if ($latest) {
            $candidates += $latest
        }
    }

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate -PathType Leaf) {
            return (Resolve-Path $candidate).Path
        }
    }

    throw "Browser bridge not found. Build the project first, run this script from the extracted package, or pass -BridgePath with the full executable path."
}

function Set-RegistryDefaultValue {
    param(
        [string]$SubKey,
        [string]$Value
    )

    $views = if ([Environment]::Is64BitOperatingSystem) {
        @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)
    }
    else {
        @([Microsoft.Win32.RegistryView]::Registry32)
    }

    $written = [System.Collections.Generic.List[string]]::new()
    foreach ($view in $views) {
        $baseKey = $null
        $key = $null
        try {
            $baseKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
                [Microsoft.Win32.RegistryHive]::CurrentUser,
                $view)
            $key = $baseKey.CreateSubKey($SubKey, $true)
            if ($null -eq $key) {
                throw "Windows did not create HKCU\$SubKey in the $view registry view."
            }
            $key.SetValue("", $Value, [Microsoft.Win32.RegistryValueKind]::String)
            $actual = [string]$key.GetValue("")
            if ($actual -ne $Value) {
                throw "Registry verification failed for HKCU\$SubKey in the $view registry view."
            }
            $written.Add("HKCU\$SubKey ($view)")
        }
        finally {
            if ($null -ne $key) { $key.Dispose() }
            if ($null -ne $baseKey) { $baseKey.Dispose() }
        }
    }
    return $written
}

$BridgePath = Resolve-BridgeExecutable -RequestedPath $BridgePath
$manifestPath = Join-Path (Split-Path $BridgePath -Parent) "$hostName.json"
$manifest = [ordered]@{
    name = $hostName
    description = "ARIA Testify browser companion bridge"
    path = $BridgePath
    type = "stdio"
    allowed_origins = @("chrome-extension://$ExtensionId/")
} | ConvertTo-Json -Depth 4

[System.IO.File]::WriteAllText(
    $manifestPath,
    $manifest,
    [System.Text.UTF8Encoding]::new($false))

$registrations = @()
if ($Browser -eq "Chrome" -or $Browser -eq "Both") {
    $registrations += [pscustomobject]@{
        Browser = "Chrome"
        SubKey = "Software\Google\Chrome\NativeMessagingHosts\$hostName"
    }
}
if ($Browser -eq "Edge" -or $Browser -eq "Both") {
    $registrations += [pscustomobject]@{
        Browser = "Edge"
        SubKey = "Software\Microsoft\Edge\NativeMessagingHosts\$hostName"
    }
}

Write-Host "Native-host manifest written: $manifestPath"
Write-Host "Browser bridge: $BridgePath"
Write-Host "Allowed extension: chrome-extension://$ExtensionId/"

foreach ($registration in $registrations) {
    $written = Set-RegistryDefaultValue -SubKey $registration.SubKey -Value $manifestPath
    foreach ($location in $written) {
        Write-Host "Registered $($registration.Browser): $location"
    }
}

$extensionFolder = if (Test-Path (Join-Path $PSScriptRoot "BrowserExtension")) {
    Join-Path $PSScriptRoot "BrowserExtension"
}
else {
    Join-Path $PSScriptRoot "..\browser-extension"
}

Write-Host ""
Write-Host "Native host installed and verified for: $Browser" -ForegroundColor Green
Write-Host "Expected unpacked extension ID: $ExtensionId"
Write-Host "Load this folder as the unpacked extension: $extensionFolder"
Write-Host "Close every window of the affected browser, reopen it, reload the extension, and reload the test page."
Write-Host "Then run Test-BrowserCompanion.ps1 to verify registration."
