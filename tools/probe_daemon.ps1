param(
    [string]$Exe = "",
    [string]$Out = "",
    [int]$Wait = 6
)
$ErrorActionPreference = "Continue"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class PW {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
}
"@

$root = Split-Path -Parent $PSScriptRoot
if ($Exe -eq "") { $Exe = Join-Path $root "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe" }
if ($Out -eq "") { $Out = Join-Path $root "verify_shots\probe-daemon.png" }
$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$pidFile = Join-Path $data "watch.pid"

Write-Output "== 1. 清场：杀掉所有 FolderMarker，删 watch.pid =="
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Output ("  kill " + $_.Id + " " + $_.StartTime)
    try { $_.Kill() } catch { }
}
Start-Sleep -Milliseconds 1200
if (Test-Path $pidFile) { Remove-Item $pidFile -Force -ErrorAction SilentlyContinue }
Write-Output ("  watch.pid exists = " + (Test-Path $pidFile))

Write-Output "== 2. 启动 daemon 页 =="
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.Arguments = "--page=daemon"
$psi.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($psi)
Write-Output ("  pid=" + $p.Id)
Start-Sleep -Seconds $Wait
$p.Refresh()
if ($p.HasExited) { Write-Output ("  !! 窗口进程启动即退出 exit=" + $p.ExitCode); exit 1 }

$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { Write-Output "  !! 无主窗口"; exit 1 }
Write-Output ("  hwnd=" + $h)
[PW]::ShowWindow($h, 9) | Out-Null
[PW]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040) | Out-Null
Start-Sleep -Milliseconds 800

Write-Output "== 3. 找「启动守护」按钮 =="
$rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($h)
$cond = [System.Windows.Automation.PropertyCondition]::new(
    [System.Windows.Automation.AutomationElement]::NameProperty, "启动守护")
$btn = $rootEl.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($null -eq $btn) {
    Write-Output "  !! 找不到按钮，列出前 25 个可交互元素："
    $all = $rootEl.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $i = 0
    foreach ($e in $all) {
        if ($e.Current.Name -ne "") {
            Write-Output ("     [" + $e.Current.ControlType.ProgrammaticName + "] " + $e.Current.Name)
            $i++; if ($i -ge 25) { break }
        }
    }
    exit 1
}
Write-Output ("  找到：" + $btn.Current.ControlType.ProgrammaticName + " " + $btn.Current.Name)

Write-Output "== 4. 真实鼠标点击（UIA 只用来定位，不用 Invoke，避免走跨线程入口）=="
$rect = $btn.Current.BoundingRectangle
if ($rect.Width -le 0) { Write-Output "  !! 按钮矩形异常"; exit 1 }
$cx = [int]($rect.Left + $rect.Width / 2)
$cy = [int]($rect.Top + $rect.Height / 2)
Write-Output ("  按钮矩形 " + $rect.Left + "," + $rect.Top + " " + $rect.Width + "x" + $rect.Height + " -> 点 " + $cx + "," + $cy)
[PW]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 300
[PW]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 90
[PW]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Write-Output "  鼠标点击已发送"

Write-Output "== 5. 等 4 秒看窗口是否还活着 =="
Start-Sleep -Seconds 4
$p.Refresh()
Write-Output ("  HasExited = " + $p.HasExited)
if ($p.HasExited) {
    Write-Output ("  !! 崩溃，exit=" + $p.ExitCode)
} else {
    Write-Output "  OK 窗口存活"
}
$pidVal = "(无)"
if (Test-Path $pidFile) { $pidVal = (Get-Content $pidFile -Raw).Trim() }
Write-Output ("  watch.pid = " + $pidVal)
$w = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $p.Id }
if ($w) { Write-Output ("  守护进程: " + (($w | ForEach-Object { $_.Id }) -join ",")) }
else { Write-Output "  守护进程: (无)" }

Write-Output "== 6. 截图 =="
$r = New-Object PW+RECT
[PW]::GetWindowRect($h, [ref]$r) | Out-Null
$cw = $r.R - $r.L; $ch = $r.B - $r.T
if ($cw -gt 0 -and $ch -gt 0) {
    $bmp = New-Object System.Drawing.Bitmap($cw, $ch)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    $ok = [PW]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc)
    if (-not $ok) { $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($cw, $ch))) }
    $g.Dispose()
    $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("  saved " + $Out + " " + $cw + "x" + $ch)
}

if (-not $p.HasExited) { try { $p.Kill() } catch { } }
Write-Output "== done =="
