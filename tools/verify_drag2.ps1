# Control test: drag the bottom-right corner OUTWARD and confirm the window actually grows.
# This proves the synthetic drag works (so the earlier "stays at min" result was real clamping,
# not a dead drag). Also print GetWindowRect (real) vs DWM extended-frame (which is ~7px smaller).
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class DG2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$hwnd = $p.MainWindowHandle
[void][DG2]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 500

function Get-Sizes($h) {
    $wr = New-Object DG2+RECT; [void][DG2]::GetWindowRect($h, [ref]$wr)
    $dr = New-Object DG2+RECT; [void][DG2]::DwmGetWindowAttribute($h, 9, [ref]$dr, 16)
    @(($wr.R-$wr.L), ($wr.B-$wr.T), ($dr.R-$dr.L), ($dr.B-$dr.T))
}

$s = Get-Sizes $hwnd
Write-Output ("before: winrect=" + $s[0] + "x" + $s[1] + "  dwmframe=" + $s[2] + "x" + $s[3])

# drag OUTWARD from bottom-right corner
$r = New-Object DG2+RECT; [void][DG2]::GetWindowRect($hwnd, [ref]$r)
$sx = $r.R - 3; $sy = $r.B - 3
[void][DG2]::SetCursorPos($sx, $sy)
Start-Sleep -Milliseconds 300
[DG2]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
for ($i = 1; $i -le 6; $i++) {
    [void][DG2]::SetCursorPos($sx + ($i * 30), $sy + ($i * 20))
    Start-Sleep -Milliseconds 60
}
[DG2]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 400
$s2 = Get-Sizes $hwnd
Write-Output ("after outward: winrect=" + $s2[0] + "x" + $s2[1] + "  dwmframe=" + $s2[2] + "x" + $s2[3])
if ($s2[0] -gt $s[0]) { Write-Output "PASS: outward drag grows the window (drag machinery works)" }
else { Write-Output "NOTE: window did not grow" }

# now drag INWARD hard past the minimum and confirm winrect clamps at 600x400 and is stable
[DG2]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
$r2 = New-Object DG2+RECT; [void][DG2]::GetWindowRect($hwnd, [ref]$r2)
$sx2 = $r2.R - 3; $sy2 = $r2.B - 3
[void][DG2]::SetCursorPos($sx2, $sy2)
Start-Sleep -Milliseconds 200
[DG2]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
$seen = @()
for ($i = 1; $i -le 10; $i++) {
    [void][DG2]::SetCursorPos($sx2 - ($i * 40), $sy2 - ($i * 30))
    Start-Sleep -Milliseconds 60
    $rr = New-Object DG2+RECT; [void][DG2]::GetWindowRect($hwnd, [ref]$rr)
    $seen += (($rr.R-$rr.L).ToString() + "x" + ($rr.B-$rr.T))
}
[DG2]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 300
$rr = New-Object DG2+RECT; [void][DG2]::GetWindowRect($hwnd, [ref]$rr)
Write-Output ("inward steps winrect: " + ($seen -join ", "))
Write-Output ("after inward: winrect=" + ($rr.R-$rr.L) + "x" + ($rr.B-$rr.T))
$bad = $seen | Where-Object { $x = $_.Split('x'); [int]$x[0] -lt 600 -or [int]$x[1] -lt 400 }
if ($bad) { Write-Output ("FAIL: winrect went below 600x400") }
else { Write-Output "PASS: winrect never below 600x400 while dragging inward" }
