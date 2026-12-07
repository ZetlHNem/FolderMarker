# 启动 WinUI3 程序并截取窗口（CopyFromScreen，取窗口矩形区域）
# 用法：shoot_winui.ps1 -Exe <exe路径> -Out <png> [-Wait 6]
param(
    [Parameter(Mandatory=$true)][string]$Exe,
    [Parameter(Mandatory=$true)][string]$Out,
    [int]$Wait = 6,
    [string]$DotnetRoot = "",
    [string]$AppArgs = "",
    # Mica / 亚克力是 DWM 在窗口后面合成的，不在 XAML 渲染树里：
    # PrintWindow 只能抓到一层底色，要看材质必须从屏幕抓。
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
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  // GetWindowRect 含 DWM 的不可见调整边框，抓屏会多出几十像素桌面。
  // DWMWA_EXTENDED_FRAME_BOUNDS(9) 才是真正看得见的窗口矩形。
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
}
"@

# 批量截图时上一个实例可能还留着同位置窗口，CopyFromScreen 会抓到残影，先清干净
$exeName = [System.IO.Path]::GetFileNameWithoutExtension($Exe)
Get-Process -Name $exeName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 900

Write-Output "step1"
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.Arguments = $AppArgs
$psi.UseShellExecute = $false
if ($DotnetRoot -ne "") { $env:DOTNET_ROOT = $DotnetRoot }
Write-Output "step2"
$p = [System.Diagnostics.Process]::Start($psi)
Write-Output ("pid=" + $p.Id)
Start-Sleep -Seconds $Wait
$p.Refresh()
if ($p.HasExited) { Write-Output ("进程退出，exit=" + $p.ExitCode); exit 1 }

Write-Output ("exited=" + $p.HasExited)
$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { Write-Output "无主窗口"; exit 1 }
# 非交互会话里 SetForegroundWindow 常失败，CopyFromScreen 会抓到别的程序。
# 直接把窗口设为 TOPMOST，保证屏幕矩形里就是目标窗口。
[W32]::ShowWindow($h, 9) | Out-Null            # SW_RESTORE
[W32]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040) | Out-Null
[W32]::SwitchToThisWindow($h, $true)
[W32]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 900

$r = New-Object W32+RECT
$hr = [W32]::DwmGetWindowAttribute($h, 9, [ref]$r, [System.Runtime.InteropServices.Marshal]::SizeOf($r))
if ($hr -ne 0) {
    [W32]::GetWindowRect($h, [ref]$r) | Out-Null
    Write-Output "DWM 边界取不到，回退 GetWindowRect"
}
$w = $r.R - $r.L; $ht = $r.B - $r.T
if ($w -le 0 -or $ht -le 0) { Write-Output "窗口尺寸异常"; exit 1 }
Write-Output ("rect " + $w + "x" + $ht)
$bmp = New-Object System.Drawing.Bitmap($w, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
if ($Screen) {
    # 直接抓屏幕，连 DWM 合成的 Mica 一起抓进来
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
    Write-Output "抓屏模式（含 Mica）"
} else {
    # 直接抓窗口 DC（PW_RENDERFULLCONTENT）：不受系统搜索浮层等 TOPMOST 窗口干扰
    $hdc = $g.GetHdc()
    $ok = [W32]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc)
    if (-not $ok) {
        $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
        Write-Output "PrintWindow 失败，回退抓屏"
    }
}
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ("saved " + $Out + " " + $w + "x" + $ht)
Start-Sleep -Milliseconds 300
try { $p.Kill() } catch { }
try { $p.WaitForExit(3000) | Out-Null } catch { }
Start-Sleep -Milliseconds 1400
