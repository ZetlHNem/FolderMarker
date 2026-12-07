# Generic: resize ANY window by hwnd and print rects. ASCII only.
param(
    [Parameter(Mandatory=$true)][long]$Hwnd,
    [Parameter(Mandatory=$true)][int]$W,
    [Parameter(Mandatory=$true)][int]$H
)
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class GR {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
"@
$h = [IntPtr]$Hwnd
[void][GR]::SetWindowPos($h, [IntPtr](-1), 0, 0, $W, $H, 0x0006)
Start-Sleep -Milliseconds 800
$r = New-Object GR+RECT
[void][GR]::GetWindowRect($h, [ref]$r)
Write-Output ("GetWindowRect: " + ($r.R-$r.L) + "x" + ($r.B-$r.T))
$d = New-Object GR+RECT
[void][GR]::DwmGetWindowAttribute($h, 9, [ref]$d, 16)
Write-Output ("DwmBounds: " + ($d.R-$d.L) + "x" + ($d.B-$d.T))
