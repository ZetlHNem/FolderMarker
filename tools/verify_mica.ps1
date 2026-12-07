# 把安装窗口搬到壁纸上，抓窗口特写，看 Mica 有没有真的透出来。
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\mica'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class MV {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

function ShotRect([int]$x, [int]$y, [int]$w, [int]$h, [string]$path, [bool]$zoom) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $g.Dispose()
    if ($zoom) {
        $big = New-Object System.Drawing.Bitmap(($w * 2), ($h * 2))
        $g2 = [System.Drawing.Graphics]::FromImage($big)
        $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
        $g2.DrawImage($bmp, 0, 0, ($w * 2), ($h * 2))
        $g2.Dispose()
        $big.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        $big.Dispose()
    } else {
        $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose()
}

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 700

$sw = [Diagnostics.Stopwatch]::StartNew()
Start-Process -FilePath $SetupExe | Out-Null

# 等 WinUI 安装窗口
$hwnd = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(40)
while ((Get-Date) -lt $deadline) {
    $p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($p) { $hwnd = $p.MainWindowHandle; break }
    Start-Sleep -Milliseconds 60
}
if ($hwnd -eq [IntPtr]::Zero) { Write-Output '!! 安装窗口没起来'; exit 1 }
Write-Output ("窗口出现 {0}ms" -f $sw.ElapsedMilliseconds)

Start-Sleep -Milliseconds 1200   # 等 Mica 合成 + 内容渲染

# 先原地抓一张，再搬到壁纸的树林区抓一张
$r = New-Object MV+RECT
[void][MV]::GetWindowRect($hwnd, [ref]$r)
$m = 40
ShotRect ($r.Left - $m) ($r.Top - $m) (($r.Right - $r.Left) + $m * 2) (($r.Bottom - $r.Top) + $m * 2) (Join-Path $OutDir 'win-center.png') $true

$vs = [System.Windows.Forms.SystemInformation]::VirtualScreen
$tx = $vs.Right - ($r.Right - $r.Left) - 120
$ty = $vs.Top + 160
for ($i = 0; $i -lt 10; $i++) {
    [void][MV]::SetWindowPos($hwnd, [IntPtr]::Zero, $tx, $ty, 0, 0, 0x0001 -bor 0x0004)
    Start-Sleep -Milliseconds 140
    [void][MV]::GetWindowRect($hwnd, [ref]$r)
    if ([math]::Abs($r.Left - $tx) -lt 4) { break }
}
Start-Sleep -Milliseconds 700
[void][MV]::GetWindowRect($hwnd, [ref]$r)
ShotRect ($r.Left - $m) ($r.Top - $m) (($r.Right - $r.Left) + $m * 2) (($r.Bottom - $r.Top) + $m * 2) (Join-Path $OutDir 'win-wallpaper.png') $true

# 全屏，确认启动卡不在了
$b = $vs
ShotRect $b.Left $b.Top $b.Width $b.Height (Join-Path $OutDir 'screen.png') $false
Write-Output ("done {0}ms  rect={1},{2} {3}x{4}" -f $sw.ElapsedMilliseconds, $r.Left, $r.Top, ($r.Right - $r.Left), ($r.Bottom - $r.Top))
