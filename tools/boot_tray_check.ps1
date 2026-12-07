# Simulate logon autostart: run the two HKCU Run commands exactly like Explorer does,
# then prove the tray host window exists and grab a screenshot of the notification area.
# ASCII only.

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class FMTRAY {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string name);
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
}
"@

$exe = Join-Path $env:LOCALAPPDATA "Programs\FolderMarker\FolderMarker.exe"

Get-Process FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 1500
$left = @(Get-Process FolderMarker -ErrorAction SilentlyContinue).Count
Write-Output ("clean start: left=" + $left)

# Explorer starts Run entries with the profile as working directory
Start-Process $exe -ArgumentList "watch" -WorkingDirectory $env:USERPROFILE
Start-Process $exe -ArgumentList "tray"  -WorkingDirectory $env:USERPROFILE
Start-Sleep -Seconds 8

$h = [FMTRAY]::FindWindowW("FolderMarkerTrayHost3", "FolderMarkerTrayHost3")
Write-Output ("tray host hwnd=" + $h + " isWindow=" + [FMTRAY]::IsWindow($h))

Get-CimInstance Win32_Process -Filter "Name='FolderMarker.exe'" | ForEach-Object {
  Write-Output ("pid=" + $_.ProcessId + " cmd=" + ($_.CommandLine -replace '.*FolderMarker\.exe"?', '').Trim())
}
$vis = @(Get-Process FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 })
Write-Output ("visible windows=" + $vis.Count)

$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$w = 560; $hh = 96
$x = $b.Right - $w; $y = $b.Bottom - $hh
$bmp = New-Object System.Drawing.Bitmap($w, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($w, $hh)))
$out = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\tray-area.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Write-Output ("shot=" + $out + " screen=" + $b.Width + "x" + $b.Height)
