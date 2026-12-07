param([string]$Tag = "nav", [int]$X = -1, [int]$Y = -1, [string]$Page = "log")

# Drive the INSTALLED app (not the bin build) to reproduce what the user clicks.
# Opens the pane, optionally clicks a nav item, screenshots. ASCII only.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class NV {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
"@

$exe = Join-Path $env:LOCALAPPDATA "Programs\FolderMarker\FolderMarker.exe"
$dir = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots"
$log = Join-Path $env:LOCALAPPDATA "FolderMarker\ui_error.log"
$sizeBefore = 0
if (Test-Path $log) { $sizeBefore = (Get-Item $log).Length }

for ($i = 0; $i -lt 20; $i++) {
  $p = Get-Process FolderMarker -ErrorAction SilentlyContinue
  if (-not $p) { break }
  $p | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep -Milliseconds 250
}

Start-Process $exe -ArgumentList ("--page=" + $Page)
$proc = $null
for ($i = 0; $i -lt 20; $i++) {
  Start-Sleep -Seconds 1
  $proc = Get-Process FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -ne "" } | Select-Object -First 1
  if ($proc) { Start-Sleep -Milliseconds 800; break }
}
if (-not $proc) { Write-Output "no window"; exit 1 }
$hwnd = $proc.MainWindowHandle

for ($i = 0; $i -lt 12; $i++) {
  [void][NV]::SetWindowPos($hwnd, [IntPtr](-2), 0, 0, 0, 0, 0x0043)
  [void][NV]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
  [void][NV]::BringWindowToTop($hwnd)
  [void][NV]::SetForegroundWindow($hwnd)
  Start-Sleep -Milliseconds 250
  if ([NV]::GetForegroundWindow() -eq $hwnd) { break }
}

$r = New-Object NV+RECT
[void][NV]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$ww = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap($ww, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
function Shoot([string]$name) {
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
  $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
}
function Click([int]$cx, [int]$cy) {
  [void][NV]::SetCursorPos($r.L + $cx, $r.T + $cy)
  Start-Sleep -Milliseconds 140
  [void][NV]::mouse_event(2,0,0,0,[IntPtr]::Zero)
  [void][NV]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  Start-Sleep -Milliseconds 900
}

Click 26 24          # hamburger -> open pane
Shoot ("$Tag-pane.png")
if ($X -ge 0) {
  Click $X $Y
  Shoot ("$Tag-after.png")
}

Start-Sleep -Milliseconds 400
$sizeAfter = 0
if (Test-Path $log) { $sizeAfter = (Get-Item $log).Length }
Write-Output ("ui_error.log " + $sizeBefore + " -> " + $sizeAfter + "  window " + $ww + "x" + $hh)
$g.Dispose(); $bmp.Dispose()
