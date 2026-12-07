# 采样 WinUI 安装窗口的真实背景色，用来对卡片的材质色
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class MW {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 500
$exe = Join-Path $env:LOCALAPPDATA 'Programs\FolderMarker\FolderMarker.exe'
if (-not (Test-Path $exe)) { Write-Output 'not installed'; exit 1 }
$p = Start-Process -FilePath $exe -ArgumentList 'setup' -PassThru
Start-Sleep -Seconds 4
$p.Refresh()
$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { Write-Output 'no window'; exit 1 }
$r = New-Object MW+RECT
[void][MW]::GetWindowRect($h, [ref]$r)
$w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
Write-Output ("win {0},{1} {2}x{3}" -f $r.Left, $r.Top, $w, $hh)
$bmp = New-Object System.Drawing.Bitmap($w, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $hh)))
$g.Dispose()
foreach ($pt in @(@(14, 120), @(14, 200), @(20, ($hh-60)), @(($w/2), 60), @(($w-20), 160))) {
  $c = $bmp.GetPixel([int]$pt[0], [int]$pt[1])
  Write-Output ("  ({0},{1}) #{2:X2}{3:X2}{4:X2}" -f [int]$pt[0], [int]$pt[1], $c.R, $c.G, $c.B)
}
$bmp.Save('C:/Users/EDY/WorkBuddy/2026-11-06-14-47-56/FolderMarker/verify_shots/material/winui-window.png', [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
try { $p.Kill() } catch {}
