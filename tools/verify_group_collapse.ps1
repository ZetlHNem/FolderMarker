# Verify collapsed group shows header but no orphan checkbox row. ASCII only.
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class GCV {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  public static void Click(int x, int y) {
    SetCursorPos(x,y); System.Threading.Thread.Sleep(60);
    mouse_event(0x0002,0,0,0,IntPtr.Zero); mouse_event(0x0004,0,0,0,IntPtr.Zero);
  }
}
"@
$exe = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$dir = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots"
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 800
$env:FM_TEST_COLLAPSE_ALL="1"
Start-Process $exe
Start-Sleep -Seconds 7
$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no window"; exit 1 }
$h = $p.MainWindowHandle
[void][GCV]::SetForegroundWindow($h)
[void][GCV]::SetWindowPos($h, [IntPtr](-1), 0,0,0,0, 0x0043)
Start-Sleep -Milliseconds 500
$r = New-Object GCV+RECT
[void][GCV]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
$rx=[int]$r.L; $ry=[int]$r.T; $ww=[int]($r.R-$r.L); $hh=[int]($r.B-$r.T)
function Shoot($n) {
  $b = New-Object System.Drawing.Bitmap($ww,$hh)
  $g = [System.Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen($rx,$ry,0,0,$b.Size)
  $b.Save((Join-Path $dir $n)); $g.Dispose(); $b.Dispose()
}
# 首屏是标记清单；第一个组头约在内容区 y=115
Shoot "group-before.png"
# pre-collapsed via env var
Start-Sleep -Milliseconds 800
Shoot "group-collapsed.png"
Write-Output "done $ww x $hh"
