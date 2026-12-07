# One-shot: launch app, navigate to appearance, expand theme card, screenshot. ASCII only.
param(
    [string]$Exe = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe",
    [string]$Out = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\adaptive-narrow.png"
)
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class OS {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
"@
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 900
Start-Process $Exe
Start-Sleep -Seconds 6

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "launch failed"; exit 1 }
$h = $p.MainWindowHandle
[void][OS]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 600

function Click-At([int]$dx, [int]$dy) {
    $r = New-Object OS+RECT
    [void][OS]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
    [void][OS]::SetCursorPos($r.L + $dx, $r.T + $dy)
    Start-Sleep -Milliseconds 200
    [void][OS]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
    [void][OS]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
    Write-Output ("clicked " + ($r.L+$dx) + "," + ($r.T+$dy) + "  size=" + ($r.R-$r.L) + "x" + ($r.B-$r.T))
    Start-Sleep -Milliseconds 900
}

Click-At 30 255    # nav: appearance page
Click-At 200 160   # expand theme card (header area, avoids combo)
Click-At 200 470   # expand material card (position after theme expanded)

$r = New-Object OS+RECT
[void][OS]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
$w = $r.R - $r.L; $ht = $r.B - $r.T
Write-Output ("final: " + $w + "x" + $ht)
[void][OS]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003)   # TOPMOST, keep size/pos
Start-Sleep -Milliseconds 700
$bmp = New-Object System.Drawing.Bitmap($w, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ("saved " + $Out)
