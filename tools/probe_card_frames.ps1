# 高频连拍启动卡：定位「从上往下卡帧」是逐行重绘撕裂、控件逐块出现，还是窗口滑入动画
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir  = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\frames'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class FW {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
foreach ($f in (Get-ChildItem -LiteralPath $OutDir -Filter '*.png' -ErrorAction SilentlyContinue)) {
    try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { }
}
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
    Start-Sleep -Milliseconds 15
}
if ($hwnd -eq [IntPtr]::Zero) { Write-Output 'no card'; exit 1 }

$r = New-Object FW+RECT
[void][FW]::GetWindowRect($hwnd, [ref]$r)
$w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
Write-Output ("card {0},{1} {2}x{3}" -f $r.Left, $r.Top, $w, $h)

$sw = [Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt 60; $i++) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $g.Dispose()
    $bmp.Save((Join-Path $OutDir ('f{0:D2}.png' -f $i)), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Start-Sleep -Milliseconds 25
}
Write-Output ("60 帧完成，耗时 {0}ms" -f $sw.ElapsedMilliseconds)
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
