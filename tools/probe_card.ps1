# Capture just the installer card window (not the whole desktop), multiple frames.
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir  = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\card'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @'
using System;
using System.Runtime.InteropServices;
public class W {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowRgn(IntPtr h, IntPtr hRgn);
  [DllImport("gdi32.dll")] public static extern IntPtr CreateRectRgn(int a, int b, int c, int d);
  public static int RgnKind(IntPtr h) {
    var r = CreateRectRgn(0,0,1,1);
    int k = GetWindowRgn(h, r);
    return k;
  }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

function Shot($hwnd, $path) {
    $r = New-Object W+RECT
    [void][W]::GetWindowRect($hwnd, [ref]$r)
    $ww = [int]($r.Right - $r.Left); $hh = [int]($r.Bottom - $r.Top)
    if ($ww -le 0 -or $hh -le 0) { return "empty" }
    $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
    $g.Dispose()
    # 放大 2 倍便于看细节
    $big = New-Object System.Drawing.Bitmap(($ww * 2), ($hh * 2))
    $g2 = [System.Drawing.Graphics]::FromImage($big)
    $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g2.DrawImage($bmp, 0, 0, ($ww * 2), ($hh * 2))
    $g2.Dispose()
    $big.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $big.Dispose(); $bmp.Dispose()
    return "$ww x $hh @ $($r.Left),$($r.Top)"
}

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Get-ChildItem -LiteralPath $env:TEMP -Directory -Filter 'is-*.tmp' -ErrorAction SilentlyContinue |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 700

$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $SetupExe -PassThru

$hwnd = [IntPtr]::Zero
$proc = $null
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) {
    $c = Get-Process -Name 'FolderMarker-setup*' -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowTitle -ne '' } |
         Select-Object -First 1
    if ($c) { $hwnd = $c.MainWindowHandle; $proc = $c; break }
    Start-Sleep -Milliseconds 40
}
Write-Output ("card hwnd at " + $sw.ElapsedMilliseconds + "ms  proc=" + $(if ($proc) { $proc.ProcessName } else { 'none' }))
Write-Output ("window region kind: " + [W]::RgnKind($hwnd) + "  (0=none 1=simple 2=complex/rounded 3=error)")
if ($hwnd -eq [IntPtr]::Zero) { Write-Output "!! no card window"; exit 1 }

$i = 0
foreach ($wait in @(0, 500, 900, 1500)) {
    if ($wait -gt 0) { Start-Sleep -Milliseconds $wait }
    $i++
    $info = Shot $hwnd (Join-Path $OutDir ("card-{0}.png" -f $i))
    Write-Output ("  frame{0} t={1}ms  {2}" -f $i, $sw.ElapsedMilliseconds, $info)
}

# 等 WinUI 安装窗口，然后收尾
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Date) -lt $deadline) {
    $ui = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($ui) { break }
    Start-Sleep -Milliseconds 60
}
Write-Output ("winui at " + $sw.ElapsedMilliseconds + "ms")
if ($ui) { $ui.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 3
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
