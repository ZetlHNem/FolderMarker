param([int]$W = 620, [int]$H = 880)

# One-shot: launch test instance at remembered size W, capture closed state,
# click hamburger at relative (25,71), capture open state. All in one call so
# the app never loses focus (the environment kills unfocused test windows).
# ASCII-only file: PS 5.1 parses no-BOM UTF-8 as ANSI and chokes on non-ASCII.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class VO {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
"@

function Shoot([IntPtr]$hwnd, [string]$out) {
  $r = New-Object VO+RECT
  [void][VO]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
  $ww = $r.R - $r.L; $hh = $r.B - $r.T
  $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
  Write-Output ("saved " + $out + " (" + $ww + "x" + $hh + ")")
}

$bin = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$dir = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots"
$settings = Join-Path $env:LOCALAPPDATA "FolderMarker\settings.txt"

@("WindowWidth=$W","WindowHeight=$H","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") | Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200

Start-Process $bin
Start-Sleep -Seconds 7

$proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "no test window"; exit 1 }
$hwnd = $proc.MainWindowHandle

[void][VO]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
[void][VO]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 700

Shoot $hwnd "$dir\open-test-closed.png"

# click hamburger at relative (25, 71)
$r = New-Object VO+RECT
[void][VO]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
[void][VO]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 200
[void][VO]::SetCursorPos($r.L + 25, $r.T + 71)
Start-Sleep -Milliseconds 150
[void][VO]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
[void][VO]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 1000

Shoot $hwnd "$dir\open-test-open.png"
