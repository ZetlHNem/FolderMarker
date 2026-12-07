# 诊断：Inno 向导窗口能不能拿 DWM system backdrop（Mica 的底层开关）
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe'
)
$ErrorActionPreference = 'Continue'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Dw {
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
  [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowLongW(IntPtr h, int i);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassLongPtr(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
}
'@
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 500
$p = Start-Process -FilePath $SetupExe -PassThru
$h = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    $c = Get-Process -Name 'FolderMarker-setup*' -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($c) { $h = $c.MainWindowHandle; break }
    Start-Sleep -Milliseconds 40
}
if ($h -eq [IntPtr]::Zero) { Write-Output 'no card window'; exit 1 }
Write-Output ("hwnd = " + $h)
Write-Output ("GWL_STYLE   = 0x{0:X8}  (WS_CAPTION=0xC00000 WS_THICKFRAME=0x40000 WS_POPUP=0x80000000)" -f [Dw]::GetWindowLongW($h, -16))
Write-Output ("GWL_EXSTYLE = 0x{0:X8}  (WS_EX_LAYERED=0x80000)" -f [Dw]::GetWindowLongW($h, -20))

$v = 0
$r = [Dw]::DwmGetWindowAttribute($h, 38, [ref]$v, 4)
Write-Output ("读 backdrop(38): hr=0x{0:X8} value={1}" -f $r, $v)

foreach ($mode in @(2, 3, 1)) {
    $set = $mode
    $rs = [Dw]::DwmSetWindowAttribute($h, 38, [ref]$set, 4)
    $v2 = 0
    $rg = [Dw]::DwmGetWindowAttribute($h, 38, [ref]$v2, 4)
    Write-Output ("设 backdrop={0}: hr=0x{1:X8}  读回 hr=0x{2:X8} value={3}" -f $mode, $rs, $rg, $v2)
}

# 顺便看系统是否允许透明效果（Mica 的总开关）
$k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
Write-Output ("EnableTransparency = " + (Get-ItemProperty $k -ErrorAction SilentlyContinue).EnableTransparency)
Write-Output ("AppsUseLightTheme  = " + (Get-ItemProperty $k -ErrorAction SilentlyContinue).AppsUseLightTheme)

Start-Sleep -Seconds 2
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
