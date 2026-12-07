param(
    [string]$SetupExe = "",
    [string]$OutDir = ""
)
$ErrorActionPreference = "Continue"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class IV {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
}
"@

$root = Split-Path -Parent $PSScriptRoot
if ($SetupExe -eq "") { $SetupExe = Join-Path $root 'dist\FolderMarker-setup-v3.0.0.exe' }
if ($OutDir -eq "") { $OutDir = Join-Path $root 'verify_shots\setupflow' }
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

function Shot($h, $path) {
    $r = New-Object IV+RECT
    $hr = [IV]::DwmGetWindowAttribute($h, 9, [ref]$r, [System.Runtime.InteropServices.Marshal]::SizeOf($r))
    if ($hr -ne 0) { [IV]::GetWindowRect($h, [ref]$r) | Out-Null }
    $w = $r.R - $r.L; $ht = $r.B - $r.T
    if ($w -le 0 -or $ht -le 0) { Write-Output "  截图失败：窗口尺寸异常"; return }
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("  saved " + $path + " " + $w + "x" + $ht)
}

function FindByName($h, $name) {
    $rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    $cond = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $rootEl.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function WaitWindow($pattern, $seconds) {
    $end = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $end) {
        $c = Get-Process -ErrorAction SilentlyContinue |
             Where-Object { $_.ProcessName -like $pattern -and $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowTitle -ne '' } |
             Select-Object -First 1
        if ($null -ne $c) { return $c }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

Write-Output "== 清场 =="
Get-Process | Where-Object { $_.ProcessName -like 'FolderMarker*' } | ForEach-Object { try { $_.Kill() } catch { } }
Start-Sleep -Milliseconds 1200

Write-Output "== 启动安装包 =="
$sw = [Diagnostics.Stopwatch]::StartNew()
$loader = [System.Diagnostics.Process]::Start($SetupExe)
Write-Output ("  loader pid=" + $loader.Id)

# 解压阶段不允许出现任何窗口。窗口是否真的没上屏由 tools\probe_shell_window.ps1
# 抓屏验证（这里只看进程有没有主窗口，分层透明窗口仍算「窗口」，不适合做判据）。
Write-Output ("  解压阶段（窗口外观见 probe_shell_window.ps1）")

Write-Output "== 等 WinUI 安装界面 =="
$ui = WaitWindow 'FolderMarker' 60
if ($null -eq $ui) { Write-Output "  !! 没等到安装界面"; exit 1 }
$sw.Stop()
Write-Output ("  ui pid=" + $ui.Id + "  出现耗时 " + $sw.ElapsedMilliseconds + "ms")
$h = $ui.MainWindowHandle
[IV]::ShowWindow($h, 9) | Out-Null
[IV]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040) | Out-Null
[IV]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 900
Shot $h (Join-Path $OutDir 'winui-welcome.png')

Write-Output "== 点「安装」=="
$btn = FindByName $h "安装"
if ($null -eq $btn) { Write-Output "  !! 找不到按钮"; exit 1 }
$rect = $btn.Current.BoundingRectangle
$cx = [int]($rect.Left + $rect.Width / 2)
$cy = [int]($rect.Top + $rect.Height / 2)
[IV]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 260
[IV]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 90
[IV]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Write-Output ("  点击 @ " + $cx + "," + $cy)

Start-Sleep -Milliseconds 1500
Shot $h (Join-Path $OutDir 'winui-progress.png')

Write-Output "== 等完成 =="
for ($i = 0; $i -lt 80; $i++) {
    Start-Sleep -Seconds 2
    $ui.Refresh()
    if ($ui.HasExited) { Write-Output "  !! 安装界面退出"; break }
    $h = $ui.MainWindowHandle
    $c = FindByName $h "完成"
    if ($null -ne $c) { Write-Output "  完成页已出现"; break }
}
Start-Sleep -Milliseconds 700
if (-not $ui.HasExited) { Shot $h (Join-Path $OutDir 'winui-done.png') }

Write-Output "== 点完成并观察清理 =="
$fin = FindByName $h "完成"
if ($null -ne $fin) {
    $r2 = $fin.Current.BoundingRectangle
    [IV]::SetCursorPos([int]($r2.Left + $r2.Width / 2), [int]($r2.Top + $r2.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 250
    [IV]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [IV]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    Write-Output "  已点完成"
}
Start-Sleep -Seconds 10
$left = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'FolderMarker*' }
Write-Output ("  残留进程: " + (($left | ForEach-Object { $_.ProcessName + '#' + $_.Id }) -join ', '))
Write-Output ("  is-* 目录数: " + ((Get-ChildItem $env:TEMP -Directory -Filter 'is-*' -ErrorAction SilentlyContinue | Measure-Object).Count))
Write-Output "== done =="
