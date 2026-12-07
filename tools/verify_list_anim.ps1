param([int]$X = -1, [int]$Y = -1, [string]$Tag = "list", [int]$Frames = 10, [int]$Interval = 30, [int]$W = 900, [int]$H = 760)

# Capture the marks list, optionally click a group header and burst-capture frames.
# ASCII only (PS 5.1 + no-BOM UTF-8 = ANSI parse issues).

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class LA {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
"@

$bin  = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$dir  = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\list_frames"
$settings = Join-Path $env:LOCALAPPDATA "FolderMarker\settings.txt"
New-Item -ItemType Directory -Force -Path $dir | Out-Null

@("WindowWidth=$W","WindowHeight=$H","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") |
    Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200
Start-Process $bin
Start-Sleep -Seconds 7

$proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "no test window"; exit 1 }
$hwnd = $proc.MainWindowHandle

[void][LA]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
[void][LA]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 900

$r = New-Object LA+RECT
[void][LA]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$ww = $r.R - $r.L; $hh = $r.B - $r.T
Write-Output ("window " + $ww + "x" + $hh + " at " + $r.L + "," + $r.T)

function Shoot([string]$name) {
  $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
  $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
}

Shoot ("$Tag-before.png")
if ($X -lt 0) { Write-Output "shot only"; exit 0 }

[void][LA]::SetCursorPos($r.L + $X, $r.T + $Y)
Start-Sleep -Milliseconds 120
[void][LA]::mouse_event(2,0,0,0,[IntPtr]::Zero)
[void][LA]::mouse_event(4,0,0,0,[IntPtr]::Zero)

for ($i = 0; $i -lt $Frames; $i++) {
  Shoot ("$Tag-f" + $i.ToString("00") + ".png")
  Start-Sleep -Milliseconds $Interval
}
Write-Output "done"
