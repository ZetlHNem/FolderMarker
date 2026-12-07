param([int]$Style = 0, [string]$Tag = "tray-style")

# Start the installed tray with a given TrayIconStyle, screenshot the notification area.
# Run from a single PowerShell invocation so spawned processes stay alive.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class TRY {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr FindWindowW(string cls, string name);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

$exe = Join-Path $env:LOCALAPPDATA "Programs\FolderMarker\FolderMarker.exe"
$settings = Join-Path $env:LOCALAPPDATA "FolderMarker\settings.txt"
$shots = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots"
$backup = Join-Path $env:TEMP "fm-traystyle-backup.txt"

if (Test-Path $settings) { Copy-Item $settings $backup -Force }
$lines = @(Get-Content $settings | Where-Object { $_ -notmatch '^TrayIconStyle=' })
$lines += "TrayIconStyle=$Style"
Set-Content $settings $lines -Encoding Ascii

Get-Process FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 900
Start-Process $exe -ArgumentList 'tray' -WindowStyle Hidden
Start-Sleep -Seconds 6

# Taskbar usually bottom-right; grab a 360x120 strip from the screen's lower-right corner.
Add-Type -AssemblyName System.Windows.Forms
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$w = 360; $h = 120
$x = $screen.Right - $w; $y = $screen.Bottom - $h
$bmp = New-Object System.Drawing.Bitmap($w, $h)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($w, $h)))
$bmp.Save((Join-Path $shots ($Tag + ".png")), [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# Zoom 3x for readability
$src = [System.Drawing.Image]::FromFile((Join-Path $shots ($Tag + ".png")))
$zoom = New-Object System.Drawing.Bitmap(($w * 3), ($h * 3))
$zg = [System.Drawing.Graphics]::FromImage($zoom)
$zg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$zg.DrawImage($src, 0, 0, ($w * 3), ($h * 3))
$zoom.Save((Join-Path $shots ($Tag + "-zoom.png")), [System.Drawing.Imaging.ImageFormat]::Png)
$zg.Dispose(); $zoom.Dispose(); $src.Dispose()

Get-Process FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400
if (Test-Path $backup) { Copy-Item $backup $settings -Force }
Write-Output ("done style=" + $Style + " screen=" + $screen.Width + "x" + $screen.Height)
