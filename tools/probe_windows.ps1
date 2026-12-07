# Probe FolderMarker processes and their window rects (ASCII only for PS5.1)
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class WP {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
}
"@
$procs = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue
if (-not $procs) { Write-Output "no FolderMarker process"; exit 0 }
foreach ($p in $procs) {
    if ($p.MainWindowHandle -eq 0) { Write-Output ("pid=" + $p.Id + " no-main-window"); continue }
    $r = New-Object WP+RECT
    [void][WP]::DwmGetWindowAttribute($p.MainWindowHandle, 9, [ref]$r, 16)
    $msg = "pid=" + $p.Id + " hwnd=" + $p.MainWindowHandle + " title=" + $p.MainWindowTitle `
        + " rect=({0},{1})-({2},{3}) size={4}x{5}" -f $r.L, $r.T, $r.R, $r.B, ($r.R-$r.L), ($r.B-$r.T)
    Write-Output $msg
}
