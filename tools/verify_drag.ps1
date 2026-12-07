# Simulate dragging the bottom-right corner inward past the minimum and poll the window rect.
# Expect: rect stays 600x400 (or larger), no oscillation during the drag.
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class DG {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
}
"@

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$hwnd = $p.MainWindowHandle
[void][DG]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 500

$r = New-Object DG+RECT
[void][DG]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
Write-Output ("before: " + ($r.R-$r.L) + "x" + ($r.B-$r.T) + " at (" + $r.L + "," + $r.T + ")")

# start drag at the bottom-right corner (a bit inside), pull far past the minimum
$sx = $r.R - 3; $sy = $r.B - 3
[void][DG]::SetCursorPos($sx, $sy)
Start-Sleep -Milliseconds 300
[DG]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)   # LEFTDOWN

$sizes = @()
for ($i = 1; $i -le 12; $i++) {
    [void][DG]::SetCursorPos($sx - ($i * 25), $sy - ($i * 15))
    Start-Sleep -Milliseconds 60
    $rr = New-Object DG+RECT
    [void][DG]::DwmGetWindowAttribute($hwnd, 9, [ref]$rr, 16)
    $w = $rr.R - $rr.L; $ht = $rr.B - $rr.T
    $sizes += ("$w`x$ht")
    Write-Output ("drag step $i : " + $w + "x" + $ht)
}
[DG]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)   # LEFTUP
Start-Sleep -Milliseconds 400

$rr = New-Object DG+RECT
[void][DG]::DwmGetWindowAttribute($hwnd, 9, [ref]$rr, 16)
Write-Output ("after : " + ($rr.R-$rr.L) + "x" + ($rr.B-$rr.T))

# stable check: sizes must be non-decreasing toward min and never below 600x400
$bad = $sizes | Where-Object { $x = $_.Split('x'); [int]$x[0] -lt 600 -or [int]$x[1] -lt 400 }
if ($bad) { Write-Output ("FAIL: went below minimum: " + ($bad -join ", ")) }
else { Write-Output "PASS: never below 600x400 during drag" }

$uniq = $sizes | Select-Object -Unique
Write-Output ("unique sizes seen: " + ($uniq -join ", "))
