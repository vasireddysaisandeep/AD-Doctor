# Opens the Microsoft 365 page with its sample data and clicks through every section, to catch a page that fails to draw.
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
$process = Start-Process (Join-Path $root 'bin\ADDoctor.exe') '/noupdatecheck /light' -PassThru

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
function Click-Text([string]$text, [switch]$Twice) {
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

try {
    # without a domain, AD Doctor first asks for one
    if (Find-Text 'Cancel' 60) { Click-Text 'Cancel' }
    Click-Text 'Microsoft 365'
    if (-not (Find-Text 'Set up once per tenant')) { throw 'The setup page did not open' }
    Save-Picture 'setup'
    Click-Text 'View sample data'
    if (-not (Find-Text 'Fix first')) { throw 'The sample did not open' }
    Save-Picture 'overview'
    $sections = 'Findings', 'Find a user', 'Entra ID', 'Exchange', 'SharePoint', 'OneDrive', 'Teams', 'Intune', 'Licenses', 'Service health', 'Secure Score', 'Not collected'
    foreach ($s in $sections) {
        Click-Text $s
        Save-Picture ($s.ToLower() -replace ' ', '-')
        $all = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Descendants',
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
        foreach ($e in $all) { if ($e.Current.Name -match 'failed to render|Unexpected error') { throw "$s : $($e.Current.Name)" } }
        Write-Host "OK  $s"
    }
    Click-Text 'Find a user'
    Click-Text 'Megan Bowen' -Twice
    if (-not (Find-Text 'The mailbox is full')) { Save-Picture 'user'; throw 'The user did not open' }
    Save-Picture 'user'
    Write-Host 'OK  one user'
}
catch { Save-Picture 'error'; throw }
finally { $process | Stop-Process -Force -ErrorAction SilentlyContinue }
