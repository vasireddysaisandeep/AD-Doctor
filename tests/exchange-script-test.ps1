# Runs the Exchange script of AD Doctor in Windows PowerShell against a stand-in for Microsoft's module, and joins the result to an empty tenant.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -AssemblyName PresentationFramework
$app = [Reflection.Assembly]::LoadFrom((Join-Path $root 'bin\ADDoctor.exe'))
$reader = $app.GetType('ADDoctor.Cloud.ExchangeReader')
$none = [Threading.CancellationToken]::None
$say = [Action[string]] { param($t) Write-Host "  $t" }
$tenant = '11111111-1111-1111-1111-111111111111'
$bad = 0
function Check($ok, $what) { if ($ok) { Write-Host "OK      $what" } else { Write-Host "FAILED  $what"; $script:bad++ } }
function Refused($part, $what, $work) { try { & $work; Check $false "$what (nothing was thrown)" } catch { $m = $_.Exception.GetBaseException().Message; Check ($m -like "*$part*") "$what : $m" } }

$modules = $env:PSModulePath
$env:PSModulePath = Join-Path $env:TEMP 'no-modules-here'
Refused 'Install-Module' 'without the module it says how to get it' { [ADDoctor.Cloud.ExchangeReader]::Run('admin@contoso.com', $tenant, $say, $none) }
$env:PSModulePath = (Join-Path $PSScriptRoot 'FakeExchange') + ';' + $modules
Refused 'AADSTS50105' 'a refused sign-in is explained' { [ADDoctor.Cloud.ExchangeReader]::Run('refused@contoso.com', $tenant, $say, $none) }
Refused 'another tenant' 'another tenant is refused' { [ADDoctor.Cloud.ExchangeReader]::Run('admin@contoso.com', '33333333-3333-3333-3333-333333333333', $say, $none) }

$lines = [ADDoctor.Cloud.ExchangeReader]::Run('admin@contoso.com', $tenant, $say, $none)
$d = New-Object ADDoctor.Cloud.CloudData
$d.Collected = [datetime]::UtcNow
$d.OwnDomains = New-Object 'System.Collections.Generic.HashSet[string]'
[void]$d.OwnDomains.Add('contoso.com')
[ADDoctor.Cloud.ExchangeReader]::Apply($d, $lines, [datetime]::UtcNow)
$x = $d.Exchange
Check ($x.Boxes.Count -eq 3) "mailboxes: $($x.Boxes.Count)"
$info = $x.Boxes | Where-Object { $_.Upn -eq 'info@contoso.com' }
Check ($info.Kind -eq 'Shared' -and $info.Pop -eq $true) 'type and protocols'
Check ((($info.Access | ForEach-Object { $_.Right + '=' + $_.Name }) -join ', ') -eq ('Send on Behalf=Adele Vanc' + [char]0xE9 + ', Full Access=Adele Vanc' + [char]0xE9)) ('rights: ' + (($info.Access | ForEach-Object { $_.Right + '=' + $_.Name }) -join ', '))
$adele = $x.Boxes | Where-Object { $_.Upn -eq 'adele@contoso.com' }
Check ($adele.ForwardOutside -and $adele.ForwardTo -eq 'adele@fabrikam.com' -and $adele.Rules.Count -eq 1 -and $adele.Rules[0].Outside -and $adele.Rules[0].Deletes) 'forwarding'
Check ($x.Rules.Count -eq 1 -and $x.Rules[0].To[0] -eq 'legal@contoso.com' -and $x.Connectors.Count -eq 1 -and $x.AutoForward -eq 'Automatic') 'mail flow rules and connectors'
Check ($x.Changes.Count -eq 1 -and $x.Changes[0].Right -eq 'Full Access') 'changes of permissions'
Check (@($d.Errors | Where-Object { $_.Check -eq 'Mailbox access: Send As' }).Count -eq 1) ('what is not allowed is reported: ' + (($d.Errors | ForEach-Object { $_.Check + ': ' + $_.Error }) -join ' | '))
Check (@(Get-ChildItem $env:TEMP -Filter 'ADDoctor-*').Count -eq 0) 'the script file is removed'
if ($bad) { exit 1 }
