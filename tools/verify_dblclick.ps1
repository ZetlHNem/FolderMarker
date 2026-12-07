# Verify: double-click on the title-bar hamburger must NOT maximize the window.
# Single click should still toggle the nav pane.
# Steps: launch app -> get window rect -> double-click at hamburger pos -> check IsZoomed
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class DC {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
}
"@

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$h = $p.MainWindowHandle
[void][DC]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 600

$r = New-Object DC+RECT
[void][DC]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
Write-Output ("window: " + ($r.R-$r.L) + "x" + ($r.B-$r.T) + " at (" + $r.L + "," + $r.T + ")")
Write-Output ("before: IsZoomed=" + [DC]::IsZoomed($h))

# hamburger button is at title bar left: approx L+26, T+24 (see verify_pages click point)
$hx = $r.L + 26; $hy = $r.T + 24

# --- double click: down/up, small gap, down/up ---
[void][DC]::SetCursorPos($hx, $hy)
Start-Sleep -Milliseconds 250
[DC]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)   # LEFTDOWN
[DC]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)   # LEFTUP
Start-Sleep -Milliseconds 60
[DC]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)   # LEFTDOWN (2nd click of double-click)
Start-Sleep -Milliseconds 600

$zoomAfterDbl = [DC]::IsZoomed($h)
Write-Output ("after double-click on hamburger (mouse still down): IsZoomed=" + $zoomAfterDbl)
[DC]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)   # LEFTUP
Start-Sleep -Milliseconds 500

$zoomFinal = [DC]::IsZoomed($h)
$r2 = New-Object DC+RECT
[void][DC]::DwmGetWindowAttribute($h, 9, [ref]$r2, 16)
Write-Output ("final: IsZoomed=" + $zoomFinal + " size=" + ($r2.R-$r2.L) + "x" + ($r2.B-$r2.T))

if ($zoomFinal) { Write-Output "FAIL: window got maximized by double-click on hamburger" }
else { Write-Output "PASS: window NOT maximized" }

# --- control: double-click on empty title bar area (right of text) SHOULD maximize ---
$cx = $r.L + 300; $cy = $r.T + 24
[void][DC]::SetCursorPos($cx, $cy)
Start-Sleep -Milliseconds 250
[DC]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
[DC]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 60
[DC]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
[DC]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 600
$zoomCtrl = [DC]::IsZoomed($h)
Write-Output ("control double-click on empty title bar: IsZoomed=" + $zoomCtrl + " (expected True)")

# restore if maximized
if ($zoomCtrl) {
    [void][DC]::SetCursorPos($cx, $cy)
    Start-Sleep -Milliseconds 250
    [DC]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    [DC]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [DC]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    [DC]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    Write-Output ("restored: IsZoomed=" + [DC]::IsZoomed($h))
}
