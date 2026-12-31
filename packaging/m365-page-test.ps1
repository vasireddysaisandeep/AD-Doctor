# Opens the Microsoft 365 page with its sample data and clicks through every section, to catch a page that fails to draw.
# Also answers the first-start question: "Cloud" puts the sections in the sidebar and never looks for a domain; "Hybrid" has a switch at the top of the sidebar.
# Needs no tenant and no domain. Pictures of the sections go to bin\m365-*.png.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Mouse
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    public static void Click(int x, int y, bool twice)
    {
        SetCursorPos(x, y); System.Threading.Thread.Sleep(80);
        for (int i = 0; i < (twice ? 2 : 1); i++) { mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
    }
}
'@
[void][Mouse]::SetProcessDPIAware()
# start like a new user, and put the settings of whoever runs this back at the end
$settings = Join-Path $env:LOCALAPPDATA 'ADDoctor\settings.ini'
$kept = "$settings.before-test"
if (Test-Path $settings) { Move-Item $settings $kept -Force }
function Start-App { $script:process = Start-Process (Join-Path $root 'bin\ADDoctor.exe') '/noupdatecheck /light' -PassThru }
Start-App

function Find-Text([string]$text, [int]$seconds = 20) {
    $where = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $text)))
    for ($i = 0; $i -lt $seconds * 4; $i++) {
        $hits = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Descendants', $where)
        foreach ($h in $hits) { if (-not $h.Current.IsOffscreen -and $h.Current.BoundingRectangle.Width -gt 0) { return $h } }
        Start-Sleep -Milliseconds 250
    }
    return $null
}
function Find-MenuItem([string]$text) {
    $found = $null
    $where = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton)))
    $name = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    foreach ($item in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Descendants', $where)) {
        if ($item.Current.BoundingRectangle.Width -gt 0 -and $item.FindFirst('Children', $name)) { $found = $item }
    }
    return $found   # the last one: the hidden sidebar of the cloud menu can still be listed before the page
}
# a menu item can be scrolled out of view on a small screen, and Windows still reports it as visible: scroll its menu until it shows
function Show-MenuItem([string]$text) {
    $item = Find-MenuItem $text
    if (-not $item) { return }
    $box = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($item)
    $scroll = $null
    while ($box -and -not $box.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$scroll)) {
        $box = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($box)
    }
    if (-not $box -or -not $scroll.Current.VerticallyScrollable) { return }
    $view = $box.Current.BoundingRectangle
    for ($i = 0; $i -lt 60; $i++) {
        $r = $item.Current.BoundingRectangle
        if ($r.Top -ge $view.Top -and $r.Bottom -le $view.Bottom) { return }
        $step = if ($r.Top -lt $view.Top) { 'SmallDecrement' } else { 'SmallIncrement' }
        $scroll.ScrollVertical($step)
        Start-Sleep -Milliseconds 60
    }
}
function Click-Text([string]$text, [switch]$Twice) {
    Show-MenuItem $text
    $e = Find-Text $text
    if (-not $e) { throw "'$text' is not on the screen" }
    $r = $e.Current.BoundingRectangle
    [Mouse]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), [bool]$Twice)
    Start-Sleep -Milliseconds 900
}
function Save-Picture([string]$name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $root "bin\m365-$name.png"))
    $g.Dispose(); $bmp.Dispose()
}

function Test-Sections([string]$mode) {
    Click-Text 'View sample data'
    if (-not (Find-Text 'Fix first')) { throw 'The sample did not open' }
    Save-Picture "$mode-overview"
    Click-Text 'Find a user'
    Click-Text 'Megan Bowen' -Twice
    if (-not (Find-Text 'The mailbox is full')) { Save-Picture 'user'; throw 'The user did not open' }
    Save-Picture "$mode-user"
    Write-Host "OK  $mode  one user"
    # a number opens its report; sorting and opening a person work there
    Click-Text 'Overview'
    $number = Find-Text 'Entra ID, Can sign in: 14'   # can be below the edge of a small screen, so it is pressed without the mouse
    if (-not $number) { throw 'The overview does not show the numbers of the tenant' }
    $number.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 900
    if (-not (Find-Text 'Users who can sign in')) { Save-Picture 'report'; throw 'The report did not open' }
    Click-Text 'Department'
    Save-Picture "$mode-report"
    Click-Text 'Grady Archie' -Twice
    if (-not (Find-Text 'Groups and teams')) { Save-Picture 'report'; throw 'The person did not open from the report' }
    Write-Host "OK  $mode  one report"
    # on a service page a tile opens its list and the menu leads back; the summary opens the worst finding with its fix
    function Press([string]$name, [string]$opens) {
        $button = Find-Text $name
        if (-not $button) { Save-Picture 'tile'; throw "The page does not show '$name'" }
        $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 900
        if (-not (Find-Text $opens)) { Save-Picture 'tile'; throw "'$name' did not open '$opens'" }
    }
    Click-Text 'Entra ID'
    Press 'Users: 16' 'All users'
    if (Find-Text 'Groups: 10' 1) { throw 'The list opened on top of the page' }
    Click-Text 'Entra ID'
    Press 'Risky users: 1' 'Risky users'
    Click-Text 'Entra ID'
    Press 'Start with: 1 account is marked as at risk' 'Recommended fix'
    Save-Picture "$mode-finding"
    Write-Host "OK  $mode  tiles and findings of a service"
    $sections = 'Findings', 'Find a user', 'Detailed reports', 'Entra ID', 'Exchange', 'SharePoint', 'OneDrive', 'Teams', 'Intune', 'Licenses', 'Sign-ins', 'Audit log', 'Usage', 'Email traffic', 'External sharing', 'Security alerts', 'Service health', 'Secure Score', 'Not collected'
    foreach ($s in $sections) {
        Click-Text $s
        $item = Find-MenuItem $s
        if (-not $item -or -not $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { throw "$s did not open" }
        Save-Picture ("$mode-" + ($s.ToLower() -replace ' ', '-'))
        $all = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Descendants',
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
        foreach ($e in $all) { if ($e.Current.Name -match 'failed to render|Unexpected error') { throw "$s : $($e.Current.Name)" } }
        Write-Host "OK  $mode  $s"
    }
}

try {
    if (-not (Find-Text 'What do you manage?' 60)) { throw 'The first start did not ask for on-premises, cloud or hybrid' }
    if (Find-Text 'Dashboard' 1) { throw 'The menu shows before the question is answered' }
    Save-Picture 'question'
    Click-Text 'Cloud'
    if (-not (Find-Text 'Set up once per tenant')) { throw 'Cloud did not open Microsoft 365' }
    if (Find-Text 'Connect...' 8) { throw 'Cloud asked for a domain' }
    foreach ($t in 'Dashboard', 'Users', 'Group Policy', 'Quick lists', 'Full access') { if (Find-Text $t 1) { throw "Cloud still shows '$t'" } }
    Test-Sections 'cloud'
    $process | Stop-Process -Force

    # the tenant of an older version is in the list, more can be added, and the results have a switch between them
    $process.WaitForExit(5000) | Out-Null
    $app = '1b2c3d4e-0000-0000-0000-000000000000'
    Add-Content $settings "m365.client=$app", 'm365.tenant=contoso.com'
    Start-App
    if (-not (Find-Text 'Sign in to contoso.com' 60)) { throw 'The tenant of an older version is not in the list' }
    function Type-Into([string]$box, [string]$text) { Click-Text $box; [System.Windows.Forms.SendKeys]::SendWait($text); Start-Sleep -Milliseconds 300 }
    Click-Text 'Add tenant'
    Type-Into 'Name in AD Doctor' 'Fabrikam'
    Type-Into 'Tenant' 'contoso.com'
    Type-Into 'Client ID' $app
    Click-Text 'Save'
    if (-not (Find-Text 'Check the details' 5)) { Save-Picture 'tenant'; throw 'The same tenant could be added twice' }
    Click-Text 'OK'
    Type-Into 'Tenant' '^afabrikam.com'
    Click-Text 'Save'
    if (-not (Find-Text 'Sign in to Fabrikam')) { Save-Picture 'tenant'; throw 'The new tenant is not in the list' }
    Save-Picture 'tenants'
    Click-Text 'View sample data'
    Click-Text 'Switch tenant, now Tenants'
    if (-not (Find-Text 'Fabrikam' 5)) { throw 'The switch does not show the saved tenants' }
    Save-Picture 'tenant-switch'
    Click-Text 'Add or manage tenants...'
    Click-Text 'Remove Fabrikam'
    if (-not (Find-Text 'Remove Fabrikam?' 5)) { throw 'Remove did not ask first' }
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 900
    if (Find-Text 'Sign in to Fabrikam' 1) { throw 'The tenant was not removed' }
    Click-Text 'Findings'   # a click on the menu leads back to the results
    if (Find-Text 'Your tenants' 1) { throw 'The list of tenants stayed open' }
    Write-Host 'OK  saved tenants'
    $process | Stop-Process -Force
    $process.WaitForExit(5000) | Out-Null
    if (-not (Select-String -Path $settings -Pattern '^m365.tenants=.*contoso\.com' -Quiet)) { throw 'The list was not saved' }

    # the answer is remembered; the account menu changes it
    Start-App
    if (-not (Find-Text 'Set up once per tenant' 60)) { throw 'The second start did not open Microsoft 365' }
    if (Find-Text 'What do you manage?' 1) { throw 'The question came back' }
    Click-Text 'Not signed in'
    Save-Picture 'account-menu'
    # hybrid: the switch at the top changes the menu, and the domain is only looked for on its own side
    Click-Text 'Hybrid'
    if (-not (Find-Text 'Active Directory' 5)) { throw 'Hybrid has no switch at the top' }
    if (Find-Text 'Dashboard' 1) { throw 'Choosing Hybrid left Microsoft 365' }
    Click-Text 'Active Directory'
    # without a domain, AD Doctor first asks for one
    if (Find-Text 'Cancel' 60) { Click-Text 'Cancel' }
    foreach ($t in 'Dashboard', 'Insights', 'Group Policy', 'Quick lists') { if (-not (Find-Text $t 5)) { throw "Active Directory does not show '$t'" } }
    if (Find-Text 'Entra ID' 1) { throw 'Active Directory still shows the Microsoft 365 menu' }
    Save-Picture 'hybrid-ad'
    Click-Text 'Microsoft 365'
    if (-not (Find-Text 'Set up once per tenant')) { throw 'The setup page did not open' }
    foreach ($t in 'Dashboard', 'Group Policy', 'Quick lists') { if (Find-Text $t 1) { throw "Microsoft 365 still shows '$t'" } }
    $process | Stop-Process -Force
    Start-App
    if (-not (Find-Text 'Set up once per tenant' 60)) { throw 'The side of the switch was not remembered' }
    if (-not (Find-Text 'Active Directory' 5)) { throw 'The switch is gone after a restart' }
    Test-Sections 'hybrid'
    Click-Text 'Active Directory'
    if (Find-Text 'Cancel' 60) { Click-Text 'Cancel' }

    Click-Text 'Not connected'
    Click-Text 'On-premises'
    if (-not (Find-Text 'Dashboard' 5)) { throw 'On-premises does not show the dashboard' }
    foreach ($t in 'Microsoft 365', 'Active Directory') { if (Find-Text $t 1) { throw "On-premises still shows '$t'" } }
    Save-Picture 'onprem'
    Write-Host 'OK  on-premises'
}
catch { Save-Picture 'error'; throw }
finally {
    $process | Stop-Process -Force -ErrorAction SilentlyContinue
    $process.WaitForExit(5000) | Out-Null
    Remove-Item $settings -ErrorAction SilentlyContinue
    if (Test-Path $kept) { Move-Item $kept $settings }
}
