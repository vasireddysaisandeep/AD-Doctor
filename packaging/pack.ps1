# Builds bin\ADDoctor.msix for the Microsoft Store from bin\ADDoctor.exe.
# Needs the Windows SDK (makeappx.exe); GitHub's windows-latest runners have it.
# The package is left unsigned: Partner Center signs it when it is published.
#   -Test  packs with placeholder identity values, to check the package builds (pull request builds).
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$manifest = Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw
if ($Test) {
    $manifest = $manifest.Replace('STORE_IDENTITY_NAME', 'Test.ADDoctor').Replace('STORE_PUBLISHER_DISPLAY_NAME', 'Test').Replace('STORE_PUBLISHER', 'CN=Test')
}
if ($manifest -match 'STORE_IDENTITY_NAME|STORE_PUBLISHER') {
    Write-Host 'Store identity not filled in yet (packaging\AppxManifest.xml): skipping the MSIX.'
    exit 0
}

$code = Get-Content (Join-Path $root 'src\Program.cs') -Raw
if ($code -notmatch 'AssemblyVersion\("([0-9]+\.[0-9]+\.[0-9]+)\.[0-9]+"\)') { throw 'AssemblyVersion not found in src\Program.cs' }
# the Store needs the last part of the version to be 0
$version = $Matches[1] + '.0'
$manifest = $manifest -replace 'Version="0\.0\.0\.0"', ('Version="' + $version + '"')

$stage = Join-Path $root 'bin\msix'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $stage 'Images') | Out-Null
Copy-Item (Join-Path $root 'bin\ADDoctor.exe') $stage
Copy-Item (Join-Path $PSScriptRoot 'Images\*.png') (Join-Path $stage 'Images')
[IO.File]::WriteAllText((Join-Path $stage 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding $false))

$makeappx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (-not $makeappx) { throw 'makeappx.exe not found: install the Windows 10/11 SDK' }

$out = Join-Path $root 'bin\ADDoctor.msix'
& $makeappx.FullName pack /o /d $stage /p $out
if ($LASTEXITCODE -ne 0) { throw "makeappx failed ($LASTEXITCODE)" }
Write-Host "Built $out (version $version)"
