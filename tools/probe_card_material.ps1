# 只看启动卡的材质：抓整屏（含卡片四周的桌面）+ 卡片特写 2x。
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir  = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\material'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @'
using System;
using System.Runtime.InteropServices;
public class M {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
foreach ($f in (Get-ChildItem -LiteralPath $OutDir -Filter '*.png' -ErrorAction SilentlyContinue)) {
    try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { }
}

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
foreach ($d in (Get-ChildItem -LiteralPath $env:TEMP -Directory -Filter 'is-*.tmp' -ErrorAction SilentlyContinue)) {
    try { Remove-Item -LiteralPath $d.FullName -Recurse -Force -ErrorAction Stop } catch { }
}
Start-Sleep -Milliseconds 700

function Save($bmp, $path) {
    $big = New-Object System.Drawing.Bitmap(($bmp.Width * 2), ($bmp.Height * 2))
    $g2 = [System.Drawing.Graphics]::FromImage($big)
    $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g2.DrawImage($bmp, 0, 0, ($bmp.Width * 2), ($bmp.Height * 2))
    $g2.Dispose()
    $big.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $big.Dispose()
}

$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $SetupExe -PassThru

$card = $null
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) {
    $c = Get-Process -Name 'FolderMarker-setup*' -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowTitle -ne '' } |
         Select-Object -First 1
    if ($c) { $card = $c; break }
    Start-Sleep -Milliseconds 40
}
if (-not $card) { Write-Output '!! no card window'; exit 1 }
Start-Sleep -Milliseconds 600

$hwnd = $card.MainWindowHandle
$r = New-Object M+RECT
[void][M]::GetWindowRect($hwnd, [ref]$r)
$ww = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
Write-Output ("card at {0},{1}  {2}x{3}  t={4}ms" -f $r.Left, $r.Top, $ww, $hh, $sw.ElapsedMilliseconds)

# 1) 卡片特写
$bmp = New-Object System.Drawing.Bitmap($ww, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
$g.Dispose()
Save $bmp (Join-Path $OutDir 'card-2x.png')

# 2) 取卡片中心、左上角、右侧的像素，和卡片外 40px 的桌面像素做对比
function Px($x, $y) { $bmp.GetPixel($x, $y) }
$cx = [int]($ww / 2); $cy = [int]($hh / 2)
Write-Output ("像素 卡内中心   #{0:X2}{1:X2}{2:X2}" -f (Px $cx ($hh - 60)).R, (Px $cx ($hh - 60)).G, (Px $cx ($hh - 60)).B)
Write-Output ("像素 卡内左下   #{0:X2}{1:X2}{2:X2}" -f (Px 30 ($hh - 20)).R, (Px 30 ($hh - 20)).G, (Px 30 ($hh - 20)).B)
$bmp.Dispose()

# 3) 整屏（含卡片四周）
$sw2 = [M]::GetSystemMetrics(0); $sh2 = [M]::GetSystemMetrics(1)
$full = New-Object System.Drawing.Bitmap($sw2, $sh2)
$gf = [System.Drawing.Graphics]::FromImage($full)
$gf.CopyFromScreen(0, 0, 0, 0, (New-Object System.Drawing.Size($sw2, $sh2)))
$gf.Dispose()
$cropX = [Math]::Max(0, $r.Left - 160); $cropY = [Math]::Max(0, $r.Top - 120)
$cw = [Math]::Min($sw2 - $cropX, $ww + 320); $ch = [Math]::Min($sh2 - $cropY, $hh + 240)
$crop = $full.Clone((New-Object System.Drawing.Rectangle($cropX, $cropY, $cw, $ch)), $full.PixelFormat)
Save $crop (Join-Path $OutDir 'context-2x.png')
$full.Save((Join-Path $OutDir 'screen.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$crop.Dispose(); $full.Dispose()

# 收尾：关掉卡片，杀掉进程
try { $card.Kill() } catch {}
Start-Sleep -Milliseconds 800
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Write-Output 'done'
