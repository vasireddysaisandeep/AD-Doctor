# Starts bin\ADDoctor.exe and checks the window opens fully inside the screen, also when the screen is smaller than the
# window's preferred size (a laptop at 125-175% scaling). Used by the pull request build, whose screen is that small.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Win
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Info { public int Size; public Rect Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref Info i);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Rect r, int size);
    public static Rect Work(IntPtr h) { Info i = new Info(); i.Size = Marshal.SizeOf(i); GetMonitorInfo(MonitorFromWindow(h, 2), ref i); return i.Work; }
    // 9 = DWMWA_EXTENDED_FRAME_BOUNDS: what is visible, without the invisible resize borders
    public static Rect Bounds(IntPtr h) { Rect r; Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(Rect)))); return r; }
}
'@

$process = Start-Process (Join-Path $root 'bin\ADDoctor.exe') '/noupdatecheck' -PassThru
try {
    foreach ($i in 1..30) { Start-Sleep 1; $process.Refresh(); if ($process.MainWindowHandle -ne 0) { break } }
    $h = $process.MainWindowHandle
    if ($h -eq 0) { throw 'AD Doctor did not open a window' }
    Start-Sleep 2
    $s = [Win]::Work($h); $w = [Win]::Bounds($h)
    Write-Host "Screen: $($s.Left),$($s.Top) - $($s.Right),$($s.Bottom)   Window: $($w.Left),$($w.Top) - $($w.Right),$($w.Bottom)   Maximized: $([Win]::IsZoomed($h))"
    if ($w.Left -lt $s.Left -or $w.Top -lt $s.Top -or $w.Right -gt $s.Right -or $w.Bottom -gt $s.Bottom) {
        throw 'The window opens partly outside the screen'
    }
}
finally { $process | Stop-Process -Force -ErrorAction SilentlyContinue }
