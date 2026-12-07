# Click/keys on the running FolderMarker main window, then print its rect.
# Usage: live_click.ps1 [-X 30 -Y 255] [-Keys "{DOWN}{ENTER}"]
param(
    [int]$X = -1,
    [int]$Y = -1,
    [string]$Keys = ""
)
$ErrorActionPreference = "Continue"
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class LC {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
Add-Type -AssemblyName System.Windows.Forms

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no main window"; exit 1 }
$h = $p.MainWindowHandle
[void][LC]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 400
$r = New-Object LC+RECT
[void][LC]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
Write-Output ("before: size=" + ($r.R-$r.L) + "x" + ($r.B-$r.T))

if ($X -ge 0 -and $Y -ge 0) {
    [void][LC]::SetCursorPos($r.L + $X, $r.T + $Y)
    Start-Sleep -Milliseconds 250
    [void][LC]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
    [void][LC]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
    Write-Output ("clicked " + ($r.L+$X) + "," + ($r.T+$Y))
}
if ($Keys -ne "") {
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait($Keys)
    Write-Output ("keys: " + $Keys)
}
Start-Sleep -Milliseconds 900
[void][LC]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
Write-Output ("after: size=" + ($r.R-$r.L) + "x" + ($r.B-$r.T))
