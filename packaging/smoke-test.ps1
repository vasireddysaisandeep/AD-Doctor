# Installs the unpacked Store package (bin\msix, made by pack.ps1) for the current user, starts AD Doctor from it,
# checks the window opens as a Store app, and removes it again. Used by the pull request build.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$name = ([xml](Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw)).Package.Identity.Name

# an unsigned package folder can only be registered in developer mode
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'
New-Item $key -Force | Out-Null
Set-ItemProperty $key AllowDevelopmentWithoutDevLicense 1 -Type DWord

Add-AppxPackage -Register (Join-Path $root 'bin\msix\AppxManifest.xml')
try {
    $package = Get-AppxPackage $name
    Write-Host "Installed $($package.PackageFullName)"
    Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!ADDoctor"

    $title = ''
    foreach ($i in 1..30) {
        Start-Sleep 1
        $process = Get-Process ADDoctor -ErrorAction SilentlyContinue
        if ($process -and $process.MainWindowTitle) { $title = $process.MainWindowTitle; break }
    }
    if (-not $title) { throw 'AD Doctor did not open a window' }
    Write-Host "Window title: $title"
    if ($title -notlike 'AD Doctor*') { throw 'Unexpected window title' }
    # the portable EXE shows its GitHub update check in the title; the Store version must not have one
    if ($title -match 'update|Up to date') { throw 'The Store version should not check GitHub for updates' }
}
finally {
    Get-Process ADDoctor -ErrorAction SilentlyContinue | Stop-Process -Force
    Get-AppxPackage $name | Remove-AppxPackage
}
