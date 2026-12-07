param(
    [string]$Exe = "",
    [string]$OutDir = "",
    [ValidateSet("install", "uninstall")]
    [string]$Action = "install",
    [int]$Wait = 6
)
$ErrorActionPreference = "Continue"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class SU {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool altTab);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
}
"@

$root = Split-Path -Parent $PSScriptRoot
if ($Exe -eq "") { $Exe = Join-Path $root "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe" }
if ($OutDir -eq "") { $OutDir = Join-Path $root "verify_shots" }
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

function Shot($h, $path) {
    $r = New-Object SU+RECT
    $hr = [SU]::DwmGetWindowAttribute($h, 9, [ref]$r, [System.Runtime.InteropServices.Marshal]::SizeOf($r))
    if ($hr -ne 0) { [SU]::GetWindowRect($h, [ref]$r) | Out-Null }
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

function ClickElement($el) {
    $rect = $el.Current.BoundingRectangle
    if ($rect.Width -le 0) { Write-Output "  按钮矩形异常"; return $false }
    $cx = [int]($rect.Left + $rect.Width / 2)
    $cy = [int]($rect.Top + $rect.Height / 2)
    [SU]::SetCursorPos($cx, $cy) | Out-Null
    Start-Sleep -Milliseconds 260
    [SU]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [SU]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    Write-Output ("  点击 " + $el.Current.Name + " @ " + $cx + "," + $cy)
    return $true
}

Write-Output "== 清场 =="
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch { } }
Start-Sleep -Milliseconds 1000

Write-Output "== 启动 $Action 界面 =="
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.Arguments = $(if ($Action -eq "install") { "setup" } else { "uninstall" })
$psi.UseShellExecute = $false
$psi.WorkingDirectory = (Split-Path -Parent $Exe)
$p = [System.Diagnostics.Process]::Start($psi)
Write-Output ("  pid=" + $p.Id)
Start-Sleep -Seconds $Wait
$p.Refresh()
if ($p.HasExited) { Write-Output ("  !! 启动即退出 exit=" + $p.ExitCode); exit 1 }

$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { Write-Output "  !! 没有主窗口"; exit 1 }
[SU]::ShowWindow($h, 9) | Out-Null
[SU]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040) | Out-Null
[SU]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 700

Shot $h (Join-Path $OutDir ($Action + "-1.png"))

$target = $(if ($Action -eq "install") { "安装" } else { "卸载" })
Write-Output ("== 找「" + $target + "」按钮 ==")
$btn = FindByName $h $target
if ($null -eq $btn) { Write-Output "  !! 找不到按钮"; try { $p.Kill() } catch { }; exit 1 }
ClickElement $btn | Out-Null

Start-Sleep -Milliseconds 1400
Shot $h (Join-Path $OutDir ($Action + "-2.png"))

Write-Output "== 等完成（最多 150 秒）=="
$finish = $null
for ($i = 0; $i -lt 75; $i++) {
    Start-Sleep -Seconds 2
    $p.Refresh()
    if ($p.HasExited) { Write-Output ("  !! 进程退出 exit=" + $p.ExitCode); break }
    $h = $p.MainWindowHandle
    foreach ($n in @("完成", "关闭")) {
        $c = FindByName $h $n
        if ($null -ne $c) { $finish = $c; break }
    }
    if ($null -ne $finish) { break }
    if ($i % 3 -eq 0) { Shot $h (Join-Path $OutDir ($Action + "-2b.png")) }
}

Start-Sleep -Milliseconds 800
if (-not $p.HasExited) {
    $h = $p.MainWindowHandle
    Shot $h (Join-Path $OutDir ($Action + "-3.png"))
    $p.Refresh()
    Write-Output ("  HasExited=" + $p.HasExited)
}

$fin = FindByName $h "完成"
if ($null -ne $fin) {
    ClickElement $fin | Out-Null
    Write-Output "  已点完成"
}
Start-Sleep -Seconds 10
$inst = Join-Path $env:LOCALAPPDATA 'Programs\FolderMarker'
$left = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'FolderMarker*' }
Write-Output ("  残留进程: " + (($left | ForEach-Object { $_.ProcessName + '#' + $_.Id }) -join ', '))
Write-Output ("  程序目录还在: " + (Test-Path $inst))
Write-Output "== done =="
