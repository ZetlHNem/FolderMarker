# Move the installer card onto the wallpaper area so rounded corners / shadow are visible.
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$Out = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\card\corner.png'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class W2 {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 600
Start-Process -FilePath $SetupExe | Out-Null

$hwnd = [IntPtr]::Zero
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) {
    $c = Get-Process -Name 'FolderMarker-setup*' -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowTitle -ne '' } |
         Select-Object -First 1
    if ($c) { $hwnd = $c.MainWindowHandle; break }
    Start-Sleep -Milliseconds 40
}
if ($hwnd -eq [IntPtr]::Zero) { Write-Output "!! no card"; exit 1 }

# 搬到右侧壁纸上；Inno 在 Show 时可能又把它顶回屏幕中央，所以重试到位置稳住为止
$r = New-Object W2+RECT
for ($i = 0; $i -lt 12; $i++) {
    [void][W2]::SetWindowPos($hwnd, [IntPtr]::Zero, 1760, 380, 0, 0, 0x0001 -bor 0x0004)
    Start-Sleep -Milliseconds 120
    [void][W2]::GetWindowRect($hwnd, [ref]$r)
    if ([math]::Abs($r.Left - 1760) -lt 4) { break }
}
Start-Sleep -Milliseconds 500
[void][W2]::GetWindowRect($hwnd, [ref]$r)
[void][W2]::GetWindowRect($hwnd, [ref]$r)
$m = 50
$bx = $r.Left - $m; $by = $r.Top - $m
$bw = ($r.Right - $r.Left) + $m * 2; $bh = ($r.Bottom - $r.Top) + $m * 2
$bmp = New-Object System.Drawing.Bitmap($bw, $bh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($bx, $by, 0, 0, (New-Object System.Drawing.Size($bw, $bh)))
$g.Dispose()
$big = New-Object System.Drawing.Bitmap(($bw * 2), ($bh * 2))
$g2 = [System.Drawing.Graphics]::FromImage($big)
$g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g2.DrawImage($bmp, 0, 0, ($bw * 2), ($bh * 2))
$g2.Dispose()
$big.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$big.Dispose(); $bmp.Dispose()
Write-Output ("saved " + $Out + "  rect=" + $r.Left + "," + $r.Top + " " + ($r.Right-$r.Left) + "x" + ($r.Bottom-$r.Top))

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
