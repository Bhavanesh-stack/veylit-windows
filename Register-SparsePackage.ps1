param(
    [string]$ExternalLocation = "$env:LOCALAPPDATA\VeylitWindows\App"
)

$ErrorActionPreference = "Stop"

$manifestPath = Join-Path $PSScriptRoot "AppxManifest.xml"
if (-not (Test-Path $manifestPath)) {
    throw "AppxManifest.xml not found at $manifestPath"
}

if (-not (Test-Path (Join-Path $ExternalLocation "Veylit.exe"))) {
    $fallback = Join-Path $PSScriptRoot "bin\Release\net8.0-windows10.0.22621.0"
    if (Test-Path (Join-Path $fallback "Veylit.exe")) {
        $ExternalLocation = $fallback
    } else {
        throw "Veylit.exe not found in $ExternalLocation or $fallback. Run 'dotnet build -c Release' first."
    }
}

Write-Host "Registering Sparse MSIX package for Veylit.exe..."
Write-Host "  Manifest : $manifestPath"
Write-Host "  App Dir  : $ExternalLocation"

try {
    $existing = Get-AppxPackage -Name "Bhavanesh.VeylitWindows" -ErrorAction SilentlyContinue
    if ($existing) {
        Remove-AppxPackage -Package $existing.PackageFullName -ErrorAction SilentlyContinue
    }

    Add-AppxPackage -Register $manifestPath -ExternalLocation $ExternalLocation
    Write-Host "Success! Sparse package identity registered for Veylit Windows."
    Write-Host "Restart Veylit.exe so UserNotificationListener returns Allowed."
}
catch {
    Write-Warning "Registration failed: $($_.Exception.Message)"
    Write-Host ""
    Write-Host "To register an unsigned loose sparse manifest on Windows 11:"
    Write-Host "  1. Enable Settings -> System -> For developers -> Developer Mode."
    Write-Host "  2. Re-run: .\Register-SparsePackage.ps1"
    Write-Host "(Note: Without Sparse MSIX, Veylit still reads Phone Link alerts via Windows' local notification DB.)"
}
