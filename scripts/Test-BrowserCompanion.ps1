[CmdletBinding()]
param(
    [ValidateSet("Chrome", "Edge", "Both")]
    [string]$Browser = "Both",
    [string]$ExtensionId = "eejpigfhlmimbmfhflgimdmkdpphcffl"
)

$ErrorActionPreference = "Stop"
$hostName = "com.ariatestify.live_monitor"
$failures = [System.Collections.Generic.List[string]]::new()

function Get-RegistryDefaultValue {
    param([string]$SubKey)

    $views = if ([Environment]::Is64BitOperatingSystem) {
        @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)
    }
    else {
        @([Microsoft.Win32.RegistryView]::Registry32)
    }

    $results = @()
    foreach ($view in $views) {
        $baseKey = $null
        $key = $null
        try {
            $baseKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
                [Microsoft.Win32.RegistryHive]::CurrentUser,
                $view)
            $key = $baseKey.OpenSubKey($SubKey, $false)
            $results += [pscustomobject]@{
                View = $view.ToString()
                Exists = $null -ne $key
                Value = if ($null -ne $key) { [string]$key.GetValue("") } else { "" }
            }
        }
        finally {
            if ($null -ne $key) { $key.Dispose() }
            if ($null -ne $baseKey) { $baseKey.Dispose() }
        }
    }
    return $results
}

function Get-PolicyValue {
    param(
        [string]$BrowserName,
        [string]$ValueName
    )

    $vendor = if ($BrowserName -eq "Chrome") { "Google\Chrome" } else { "Microsoft\Edge" }
    foreach ($hive in @([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryHive]::CurrentUser)) {
        $baseKey = $null
        $key = $null
        try {
            $baseKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Default)
            $key = $baseKey.OpenSubKey("Software\Policies\$vendor", $false)
            if ($null -ne $key) {
                $value = $key.GetValue($ValueName, $null)
                if ($null -ne $value) {
                    return [pscustomobject]@{ Hive = $hive.ToString(); Value = $value }
                }
            }
        }
        finally {
            if ($null -ne $key) { $key.Dispose() }
            if ($null -ne $baseKey) { $baseKey.Dispose() }
        }
    }
    return $null
}

$targets = @()
if ($Browser -eq "Chrome" -or $Browser -eq "Both") {
    $targets += [pscustomobject]@{
        Browser = "Chrome"
        SubKey = "Software\Google\Chrome\NativeMessagingHosts\$hostName"
    }
}
if ($Browser -eq "Edge" -or $Browser -eq "Both") {
    $targets += [pscustomobject]@{
        Browser = "Edge"
        SubKey = "Software\Microsoft\Edge\NativeMessagingHosts\$hostName"
    }
}

foreach ($target in $targets) {
    Write-Host ""
    Write-Host "$($target.Browser):"
    $entries = Get-RegistryDefaultValue -SubKey $target.SubKey
    $validManifestPaths = [System.Collections.Generic.List[string]]::new()

    foreach ($entry in $entries) {
        $state = if ($entry.Exists) { $entry.Value } else { "missing" }
        Write-Host "  $($entry.View): $state"
        if ($entry.Exists -and -not [string]::IsNullOrWhiteSpace($entry.Value)) {
            $validManifestPaths.Add($entry.Value)
        }
    }

    if ($validManifestPaths.Count -eq 0) {
        $failures.Add("$($target.Browser): native-messaging registry entry is missing from all checked registry views.")
        continue
    }

    foreach ($manifestPath in ($validManifestPaths | Select-Object -Unique)) {
        if (-not (Test-Path $manifestPath -PathType Leaf)) {
            $failures.Add("$($target.Browser): native-host manifest does not exist: $manifestPath")
            continue
        }

        try {
            $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
        }
        catch {
            $failures.Add("$($target.Browser): native-host manifest is invalid JSON: $($_.Exception.Message)")
            continue
        }

        if ($manifest.name -ne $hostName) {
            $failures.Add("$($target.Browser): manifest host name is '$($manifest.name)', expected '$hostName'.")
        }
        if ($manifest.type -ne "stdio") {
            $failures.Add("$($target.Browser): manifest type is '$($manifest.type)', expected 'stdio'.")
        }
        $expectedOrigin = "chrome-extension://$ExtensionId/"
        if ($manifest.allowed_origins -notcontains $expectedOrigin) {
            $failures.Add("$($target.Browser): allowed_origins does not include $expectedOrigin")
        }
        if ([string]::IsNullOrWhiteSpace($manifest.path) -or -not (Test-Path $manifest.path -PathType Leaf)) {
            $failures.Add("$($target.Browser): browser bridge executable does not exist: $($manifest.path)")
        }
        else {
            Write-Host "  Manifest: $manifestPath"
            Write-Host "  Bridge: $($manifest.path)"
        }
    }

    $userHostsPolicy = Get-PolicyValue -BrowserName $target.Browser -ValueName "NativeMessagingUserLevelHosts"
    if ($null -ne $userHostsPolicy -and [int]$userHostsPolicy.Value -eq 0) {
        $failures.Add("$($target.Browser): enterprise policy NativeMessagingUserLevelHosts disables HKCU native hosts. An administrator must install the host under HKLM or change the policy.")
    }
}

Write-Host ""
Write-Host "Expected unpacked extension ID: $ExtensionId"
Write-Host "Confirm the ID shown on the browser extensions page is identical."

if ($failures.Count -gt 0) {
    Write-Host ""
    Write-Host "Problems found:" -ForegroundColor Red
    foreach ($failure in $failures) {
        Write-Host "  - $failure" -ForegroundColor Red
    }
    exit 1
}

Write-Host ""
Write-Host "Native-host registration is valid." -ForegroundColor Green
Write-Host "Close every browser window, reopen the browser, reload the unpacked extension, reload the test page, and open the extension popup."
