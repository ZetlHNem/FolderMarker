# Dump window class name + GWL styles for FolderMarker main window (ASCII only)
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class WS {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
}
"@
$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no main window"; exit 0 }
$h = $p.MainWindowHandle
$r = New-Object WS+RECT
[void][WS]::GetWindowRect($h, [ref]$r)
Write-Output ("GetWindowRect: " + ($r.R-$r.L) + "x" + ($r.B-$r.T))
$d = New-Object WS+RECT
[void][WS]::DwmGetWindowAttribute($h, 9, [ref]$d, 16)
Write-Output ("DwmFrameBounds: " + ($d.R-$d.L) + "x" + ($d.B-$d.T))
$style = [WS]::GetWindowLong($h, -16)
$ex = [WS]::GetWindowLong($h, -20)
Write-Output ("GWL_STYLE: 0x{0:X8}" -f $style)
Write-Output ("GWL_EXSTYLE: 0x{0:X8}" -f $ex)
$sb = New-Object System.Text.StringBuilder 256
[void][WS]::GetClassName($h, $sb, 256)
Write-Output ("class: " + $sb.ToString())
