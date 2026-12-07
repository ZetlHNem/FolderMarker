param([int]$W = 1100, [int]$H = 760)

# Launch test instance at remembered width W, capture window screenshot.
# ASCII-only file: PS 5.1 parses no-BOM UTF-8 as ANSI and chokes on non-ASCII.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class VP {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

$bin = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$settings = Join-Path $env:LOCALAPPDATA "FolderMarker\settings.txt"

@("WindowWidth=$W","WindowHeight=$H","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") | Set-Content $settings -Encoding Ascii

# kill only test instances (bin dir), leave user's installed app alone
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*WorkBuddy*" } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1000

Start-Process $bin
Start-Sleep -Seconds 7

$proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "no test window found"; exit 1 }
$hwnd = $proc.MainWindowHandle

# bring to front (topmost+foreground), no move/resize so the system resize hook cannot interfere
[void][VP]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
[void][VP]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 800

$r = New-Object VP+RECT
[void][VP]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$ww = $r.R - $r.L; $hh = $r.B - $r.T
Write-Output ("window = " + $ww + "x" + $hh + " (requested " + $W + "x" + $H + ")")

$bmp = New-Object System.Drawing.Bitmap($ww, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
$out = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\pane-" + $W + ".png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()
Write-Output ("saved " + $out)
