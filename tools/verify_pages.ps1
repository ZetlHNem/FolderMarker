param([int]$W = 600, [int]$H = 400)

# One-shot: launch test instance at remembered size, walk every nav page
# through the hamburger overlay, capture one screenshot per page.
# All in one call so the app never loses focus (env kills unfocused windows).
# ASCII-only file: PS 5.1 parses no-BOM UTF-8 as ANSI and chokes on non-ASCII.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class VP2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
"@

function Shoot([IntPtr]$hwnd, [string]$out) {
  $r = New-Object VP2+RECT
  [void][VP2]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
  $ww = $r.R - $r.L; $hh = $r.B - $r.T
  $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
  Write-Output ("saved " + $out)
}

function Click([IntPtr]$hwnd, [int]$dx, [int]$dy) {
  $r = New-Object VP2+RECT
  [void][VP2]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
  [void][VP2]::SetForegroundWindow($hwnd)
  Start-Sleep -Milliseconds 150
  [void][VP2]::SetCursorPos($r.L + $dx, $r.T + $dy)
  Start-Sleep -Milliseconds 120
  [void][VP2]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
  [void][VP2]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 700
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

[void][VP2]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
[void][VP2]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 700

Shoot $hwnd "$dir\pg-marks.png"

# nav items inside the hamburger overlay pane: x=111, y from top of pane items
# marks 112 / daemon 151 / roots 190 / log 228 / appearance 265 / settings 304
$pages = @(
  @{ n = "daemon";    y = 151 },
  @{ n = "roots";     y = 190 },
  @{ n = "log";       y = 228 },
  @{ n = "appearance"; y = 265 },
  @{ n = "settings";  y = 304 }
)
foreach ($p in $pages) {
  Click $hwnd 26 24            # hamburger in title bar opens overlay
  Click $hwnd 111 $p.y         # nav item (pane auto-closes on select)
  Shoot $hwnd ("$dir\pg-" + $p.n + ".png")
}
