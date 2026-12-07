param([string]$Out = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\capture.png")

# Capture the running test instance window to $Out. ASCII-only file (PS 5.1 ANSI parse).

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class WC {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

$proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "no test window"; exit 1 }
$hwnd = $proc.MainWindowHandle

[void][WC]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
[void][WC]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 600

$r = New-Object WC+RECT
[void][WC]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$ww = $r.R - $r.L; $hh = $r.B - $r.T
Write-Output ("window = " + $ww + "x" + $hh)

$bmp = New-Object System.Drawing.Bitmap($ww, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()
Write-Output ("saved " + $Out)
