# 从进程启动的第一帧开始抓固定区域，覆盖窗口 Show 的全过程
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir  = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\startup'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class SF {
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
}
'@
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
foreach ($f in (Get-ChildItem -LiteralPath $OutDir -Filter '*.png' -ErrorAction SilentlyContinue)) {
    try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { }
}
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 500

# 卡片居中偏上；多留一圈边距，能看出滑入动画
$sw = [SF]::GetSystemMetrics(0); $sh = [SF]::GetSystemMetrics(1)
$w = 520; $h = 240
$x = [int](($sw - $w) / 2); $y = [int](($sh - $h) / 2 - 30)
Write-Output ("capture {0},{1} {2}x{3}" -f $x, $y, $w, $h)

$p = Start-Process -FilePath $SetupExe -PassThru
$stopwatch = [Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt 110; $i++) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $g.Dispose()
    $bmp.Save((Join-Path $OutDir ('s{0:D3}.png' -f $i)), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Start-Sleep -Milliseconds 15
}
Write-Output ("110 帧 / {0}ms" -f $stopwatch.ElapsedMilliseconds)
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
