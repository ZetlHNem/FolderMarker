# 把启动卡切到失焦状态，看真 Mica 是否仍是完整表面（不能变成透明洞）
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$Out = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\material\card-inactive.png'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class IW {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 500
$p = Start-Process -FilePath $SetupExe -PassThru

$hwnd = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    $c = Get-Process -Name 'FolderMarker-setup*' -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowTitle -ne '' } |
         Select-Object -First 1
    if ($c) { $hwnd = $c.MainWindowHandle; break }
    Start-Sleep -Milliseconds 40
}
if ($hwnd -eq [IntPtr]::Zero) { Write-Output 'no card'; exit 1 }
Start-Sleep -Milliseconds 500

# 找一个别的窗口抢焦点
$other = Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowHandle -ne $hwnd -and $_.MainWindowTitle -ne '' } |
    Select-Object -First 1
if ($other) {
    [void][IW]::SetForegroundWindow($other.MainWindowHandle)
    Write-Output ("抢焦点: " + $other.ProcessName + " / " + $other.MainWindowTitle)
}
Start-Sleep -Milliseconds 900
Write-Output ("前台窗口 = " + [IW]::GetForegroundWindow() + "  (卡片 = " + $hwnd + ")")

$r = New-Object IW+RECT
[void][IW]::GetWindowRect($hwnd, [ref]$r)
$w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap($w, $h)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h)))
$g.Dispose()
$big = New-Object System.Drawing.Bitmap(($w*2), ($h*2))
$g2 = [System.Drawing.Graphics]::FromImage($big)
$g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g2.DrawImage($bmp, 0, 0, ($w*2), ($h*2))
$g2.Dispose()
$big.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$big.Dispose(); $bmp.Dispose()
Write-Output ("saved " + $Out)
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
