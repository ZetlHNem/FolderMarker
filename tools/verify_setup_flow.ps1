# 全流程：点安装 -> 等完成 -> 正常关窗 -> 看 _setup 有没有被自己删掉。
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe'
)
$ErrorActionPreference = 'Continue'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DPIF {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
'@
[void][DPIF]::SetProcessDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function FindBtn($h, $name) {
    try {
        $rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($h)
        $cond = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $name)
        return $rootEl.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    } catch { return $null }
}

function ClickCenter($el) {
    $r = $el.Current.BoundingRectangle
    $x = [int]($r.Left + $r.Width / 2)
    $y = [int]($r.Top + $r.Height / 2)
    [void][DPIF]::SetCursorPos($x, $y)
    Start-Sleep -Milliseconds 250
    [DPIF]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [DPIF]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    return "$x,$y"
}

$setupDir = Join-Path $env:LOCALAPPDATA 'FolderMarker\_setup'

Write-Output '== 清场 =='
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
if (Test-Path $setupDir) { try { Remove-Item -LiteralPath $setupDir -Recurse -Force -ErrorAction Stop } catch { Write-Output '  _setup 清不掉（可能被占用）' } }
Start-Sleep -Milliseconds 800

$sw = [Diagnostics.Stopwatch]::StartNew()
Start-Process -FilePath $SetupExe | Out-Null

$ui = $null
$deadline = (Get-Date).AddSeconds(60)
while ((Get-Date) -lt $deadline) {
    $ui = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($ui) { break }
    Start-Sleep -Milliseconds 120
}
if (-not $ui) { Write-Output '!! 安装窗口没起来'; exit 1 }
Write-Output ("安装窗口 {0}ms" -f $sw.ElapsedMilliseconds)
Start-Sleep -Milliseconds 900

$h = $ui.MainWindowHandle
$btn = FindBtn $h '安装'
if (-not $btn) { Write-Output '!! 没找到安装按钮'; exit 1 }
Write-Output ('点安装 @ ' + (ClickCenter $btn))

Write-Output '== 等完成页 =='
$fin = $null
for ($i = 0; $i -lt 45; $i++) {
    Start-Sleep -Seconds 1
    $ui.Refresh()
    if ($ui.HasExited) { Write-Output '!! 安装界面提前退出'; break }
    $h = $ui.MainWindowHandle
    if ($h -eq [IntPtr]::Zero) { continue }
    $fin = FindBtn $h '完成'
    if ($fin) { Write-Output ("完成页 {0}ms" -f $sw.ElapsedMilliseconds); break }
}

$filesBefore = 0
if (Test-Path $setupDir) { $filesBefore = (Get-ChildItem $setupDir -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count }
Write-Output ("完成时 _setup 文件数: " + $filesBefore)

Write-Output '== 正常关窗（等价于点完成）=='
if ($fin) { [void](ClickCenter $fin) } else { [void]$ui.CloseMainWindow() }
Start-Sleep -Milliseconds 400
if (-not $ui.HasExited) { [void]$ui.CloseMainWindow() }

for ($i = 0; $i -lt 16; $i++) {
    Start-Sleep -Seconds 1
    $exists = Test-Path $setupDir
    $n = 0
    if ($exists) { $n = (Get-ChildItem $setupDir -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count }
    Write-Output ("  {0,2}s  _setup={1,-5} files={2}" -f $i, $exists, $n)
    if (-not $exists) { break }
}

Write-Output '== 汇总 =='
$left = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'FolderMarker*' }
Write-Output ('残留进程: ' + (($left | ForEach-Object { $_.ProcessName + '#' + $_.Id }) -join ', '))
$inst = Join-Path $env:LOCALAPPDATA 'Programs\FolderMarker'
if (Test-Path $inst) { Write-Output ('安装目录文件数: ' + (Get-ChildItem $inst -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count) }
Write-Output '== done =='
