# 启动 WinUI3 程序 → 依次点击窗口内偏移位置 → 截图
# 用法：shoot_nav.ps1 -Exe <exe> -Out <png> [-Wait 6] [-Screen] -Clicks "30,255","400,165"
param(
    [Parameter(Mandatory=$true)][string]$Exe,
    [Parameter(Mandatory=$true)][string]$Out,
    [int]$Wait = 6,
    [string[]]$Clicks = @(),
    [switch]$Screen
)
$ErrorActionPreference = "Continue"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class W32 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool altTab);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
}
"@
$exeName = [System.IO.Path]::GetFileNameWithoutExtension($Exe)
Get-Process -Name $exeName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 900

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($psi)
Write-Output ("pid=" + $p.Id)
Start-Sleep -Seconds $Wait
$p.Refresh()
if ($p.HasExited) { Write-Output ("进程退出 exit=" + $p.ExitCode); exit 1 }
$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { Write-Output "无主窗口"; exit 1 }
[W32]::ShowWindow($h, 9) | Out-Null
[W32]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040) | Out-Null
[W32]::SwitchToThisWindow($h, $true)
[W32]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 900

$r = New-Object W32+RECT
[W32]::DwmGetWindowAttribute($h, 9, [ref]$r, 16) | Out-Null
Write-Output ("rect L=$($r.L) T=$($r.T) R=$($r.R) B=$($r.B)")

foreach ($c in $Clicks) {
    $parts = $c.Split(',')
    $cx = $r.L + [int]$parts[0]
    $cy = $r.T + [int]$parts[1]
    [W32]::SetCursorPos($cx, $cy) | Out-Null
    Start-Sleep -Milliseconds 250
    [W32]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero) | Out-Null
    [W32]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero) | Out-Null
    Write-Output "clicked $cx,$cy"
    Start-Sleep -Milliseconds 1100
}

$w = $r.R - $r.L; $ht = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap($w, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
if ($Screen) {
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
    Write-Output "抓屏模式"
} else {
    $hdc = $g.GetHdc()
    [void][W32]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc)
}
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ("saved " + $Out + " " + $w + "x" + $ht)
Start-Sleep -Milliseconds 300
try { $p.Kill() } catch { }
