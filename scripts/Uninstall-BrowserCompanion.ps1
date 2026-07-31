[CmdletBinding()]
param(
    [ValidateSet("Chrome", "Edge", "Both")]
    [string]$Browser = "Both"
)

$ErrorActionPreference = "Stop"
$hostName = "com.ariatestify.live_monitor"

$subKeys = @()
if ($Browser -eq "Chrome" -or $Browser -eq "Both") {
    $subKeys += "Software\Google\Chrome\NativeMessagingHosts\$hostName"
}
if ($Browser -eq "Edge" -or $Browser -eq "Both") {
    $subKeys += "Software\Microsoft\Edge\NativeMessagingHosts\$hostName"
}

$views = if ([Environment]::Is64BitOperatingSystem) {
    @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)
}
else {
    @([Microsoft.Win32.RegistryView]::Registry32)
}

foreach ($subKey in $subKeys) {
    foreach ($view in $views) {
        $baseKey = $null
        $existingKey = $null
        try {
            $baseKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
                [Microsoft.Win32.RegistryHive]::CurrentUser,
                $view)
            $existingKey = $baseKey.OpenSubKey($subKey, $false)
            if ($null -ne $existingKey) {
                $existingKey.Dispose()
                $existingKey = $null
                $baseKey.DeleteSubKeyTree($subKey, $false)
                Write-Host "Removed HKCU\$subKey ($view)"
            }
        }
        finally {
            if ($null -ne $existingKey) { $existingKey.Dispose() }
            if ($null -ne $baseKey) { $baseKey.Dispose() }
        }
    }
}

Write-Host "Remove the unpacked extension from Chrome or Edge separately."
