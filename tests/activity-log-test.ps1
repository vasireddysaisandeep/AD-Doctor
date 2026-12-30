# Makes real Security events on this PC with a temporary account and checks that AD Doctor reads them.
# For the build server: it changes the audit policy, so don't run it on a PC you use.
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This test changes the audit policy and creates a local account. It runs only on the build server.' }
$user = 'adtest' + (Get-Random -Maximum 9999)
$pw = 'Aa1!' + [guid]::NewGuid().ToString('N').Substring(0, 16)
# User Account Management, Security Group Management, Credential Validation, Logon
foreach ($g in '{0CCE9235-69AE-11D9-BED3-505054503030}', '{0CCE9237-69AE-11D9-BED3-505054503030}', '{0CCE923F-69AE-11D9-BED3-505054503030}', '{0CCE9215-69AE-11D9-BED3-505054503030}') {
    auditpol /set /subcategory:$g /success:enable /failure:enable | Out-Null
    if ($LASTEXITCODE) { throw "auditpol failed for $g" }
}
New-LocalUser $user -Password (ConvertTo-SecureString $pw -AsPlainText -Force) | Out-Null
try {
    Start-Sleep 4
    Set-LocalUser $user -Password (ConvertTo-SecureString ($pw + 'x') -AsPlainText -Force)
    Start-Sleep 4
    $a = [ADSI]"WinNT://$env:COMPUTERNAME/$user,user"
    $a.UserFlags = $a.UserFlags.Value -bor 0x80      # reversible password encryption
    $a.SetInfo()
    Add-LocalGroupMember -SID 'S-1-5-32-544' -Member $user
    Add-Type -AssemblyName System.DirectoryServices.AccountManagement
    $ctx = New-Object System.DirectoryServices.AccountManagement.PrincipalContext('Machine')
    if ($ctx.ValidateCredentials($user, 'wrong')) { throw 'A wrong password was accepted.' }
    Start-Sleep 4
    Disable-LocalUser $user
    Start-Sleep 2
    & "$PSScriptRoot\run-activity-tests.bat" live $user
    if ($LASTEXITCODE) { exit 1 }
}
finally { Remove-LocalUser $user }
