# 点击指定标题窗口的客户区内偏移位置（用于导航到某个页面后再截图）
# 用法：click_win.ps1 -Title "文件夹标记" -X 30 -Y 255
param(
    [Parameter(Mandatory=$true)][string]$Title,
    [Parameter(Mandatory=$true)][int]$X,
    [Parameter(Mandatory=$true)][int]$Y
)
$ErrorActionPreference = "Continue"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class W2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
  public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$script:found = [IntPtr]::Zero
$cb = {
    param($h, $l)
    if ($h -eq [IntPtr]::Zero) { return $true }
    $sb = New-Object System.Text.StringBuilder 256
    [void][W2]::GetWindowText($h, $sb, 256)
    if ([W2]::IsWindowVisible($h) -and $sb.ToString().Contains($Title)) { $script:found = $h; return $false }
    return $true
}
[void][W2]::EnumWindows($cb, [IntPtr]::Zero)
if ($script:found -eq [IntPtr]::Zero) { Write-Output "window not found"; exit 1 }
$r = New-Object W2+RECT
[void][W2]::DwmGetWindowAttribute($script:found, 9, [ref]$r, 16)
Write-Output "rect L=$($r.L) T=$($r.T) R=$($r.R) B=$($r.B)"
[void][W2]::SetForegroundWindow($script:found)
Start-Sleep -Milliseconds 600
[void][W2]::SetCursorPos($r.L + $X, $r.T + $Y)
Start-Sleep -Milliseconds 250
[void][W2]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
[void][W2]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
Write-Output "clicked $($r.L + $X),$($r.T + $Y)"
