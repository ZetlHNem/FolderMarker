param([int]$W = 900, [int]$H = 760, [string]$Tag = "log", [int]$Theme = 1, [string]$Page = "log", [int]$ClickX = -1, [int]$ClickY = -1, [int]$ClickWaitMs = 700)

# Launch, open the Log page through the hamburger overlay, screenshot.
# ASCII only.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class LG {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
}
"@

$bin  = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$dir  = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots"
$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$settings = Join-Path $data "settings.txt"

# 截图要固定主题/尺寸，但绝不能把用户自己的设置弄丢：先备份，结束时原样还原
$settingsBackup = Join-Path $env:TEMP "fm-settings-backup.txt"
$hadSettings = Test-Path $settings
if ($hadSettings) { Copy-Item $settings $settingsBackup -Force }

@("WindowWidth=$W","WindowHeight=$H","Paused=0","Theme=$Theme","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") |
    Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200

Start-Process $bin -ArgumentList ("--page=" + $Page)
# 冷启动 + 首次页面构建可能要几秒，轮询等窗口出现（最多 20s）
try {
$proc = $null
for ($i = 0; $i -lt 20; $i++) {
  Start-Sleep -Seconds 1
  $proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -ne "" } | Select-Object -First 1
  if ($proc) { Start-Sleep -Milliseconds 600; break }
}
if (-not $proc) { Write-Output "no window"; exit 1 }
$hwnd = $proc.MainWindowHandle
# 桌面上可能压着别的全屏/最大化窗口（截图会抓到别人的画面），
# 所以反复顶到最前，直到前台窗口真的是它再截。
for ($i = 0; $i -lt 12; $i++) {
  [void][LG]::SetWindowPos($hwnd, [IntPtr](-2), 0, 0, 0, 0, 0x0043)   # HWND_NOTOPMOST
  [void][LG]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)   # HWND_TOPMOST
  [void][LG]::BringWindowToTop($hwnd)
  [void][LG]::SetForegroundWindow($hwnd)
  Start-Sleep -Milliseconds 250
  if ([LG]::GetForegroundWindow() -eq $hwnd) { break }
}
Write-Output ("foreground ok: " + ([LG]::GetForegroundWindow() -eq $hwnd))
Start-Sleep -Milliseconds 600

$r = New-Object LG+RECT
[void][LG]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$ww = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap($ww, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)

function Shoot([string]$name) {
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
  $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
}

function Click([int]$x, [int]$y) {
  [void][LG]::SetCursorPos($r.L + $x, $r.T + $y)
  Start-Sleep -Milliseconds 120
  [void][LG]::mouse_event(2,0,0,0,[IntPtr]::Zero)
  [void][LG]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  Start-Sleep -Milliseconds 700
}

Shoot ("$Tag-wide.png")
if ($ClickX -ge 0) {
  Click $ClickX $ClickY
  Start-Sleep -Milliseconds $ClickWaitMs
  Shoot ("$Tag-click.png")
}
if ($Page -eq "log") {
  Click 700 148          # 只看异常
  Shoot ("$Tag-errors.png")
  Click 604 148          # 数据源下拉
  Start-Sleep -Milliseconds 500
  Shoot ("$Tag-source.png")
}
Write-Output ("done " + $ww + "x" + $hh)
$g.Dispose(); $bmp.Dispose()
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
# 进程退出时会把自己缓存的设置整份写回 settings.txt，必须等它彻底没了再还原
for ($i = 0; $i -lt 20; $i++) {
  Start-Sleep -Milliseconds 200
  if (-not (Get-Process -Name FolderMarker -ErrorAction SilentlyContinue)) { break }
}
Start-Sleep -Milliseconds 400
if ($hadSettings) { Copy-Item $settingsBackup $settings -Force }
}
finally {
  Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  for ($i = 0; $i -lt 20; $i++) {
    Start-Sleep -Milliseconds 200
    if (-not (Get-Process -Name FolderMarker -ErrorAction SilentlyContinue)) { break }
  }
  Start-Sleep -Milliseconds 300
  if ($hadSettings) { Copy-Item $settingsBackup $settings -Force }
}
