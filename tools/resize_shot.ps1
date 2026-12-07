# Resize the running FolderMarker main window to W x H and screenshot its rect.
# Usage: resize_shot.ps1 -W 500 -H 420 -Out <png> [-Wait 1200ms]
param(
    [Parameter(Mandatory=$true)][int]$W,
    [Parameter(Mandatory=$true)][int]$H,
    [Parameter(Mandatory=$true)][string]$Out,
    [int]$Wait = 1200
)
$ErrorActionPreference = "Continue"
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class RS {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no main window"; exit 1 }
$h = $p.MainWindowHandle
[void][RS]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 400
[void][RS]::SetWindowPos($h, [IntPtr](-1), 0, 0, $W, $H, 0x0006)   # SWP_NOZORDER | SWP_NOMOVE
Start-Sleep -Milliseconds $Wait
$r = New-Object RS+RECT
[void][RS]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
$w2 = $r.R - $r.L; $ht = $r.B - $r.T
Write-Output ("rect now: " + $w2 + "x" + $ht)
$bmp = New-Object System.Drawing.Bitmap($w2, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($w2, $ht)))
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ("saved " + $Out)
