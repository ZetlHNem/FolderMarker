# 连拍：看启动卡什么时候退场、安装窗口什么时候接手。
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\cardgone'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class W {
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n);
}
'@

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

function Shot($path) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Left, $b.Top, 0, 0, (New-Object System.Drawing.Size($b.Width, $b.Height)))
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Get-Process -Name '*setup-v3*' -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 600

$sw = [Diagnostics.Stopwatch]::StartNew()
Start-Process -FilePath $SetupExe | Out-Null

$lines = @()
for ($i = 1; $i -le 18; $i++) {
    Start-Sleep -Milliseconds 300
    Shot (Join-Path $OutDir ("s{0:d2}.png" -f $i))
    $card = [W]::FindWindow($null, '文件夹标记 安装程序')
    $setup = [W]::FindWindow($null, '安装 文件夹标记')
    $lines += ("{0,5}ms  card={1,-10} setup={2}" -f $sw.ElapsedMilliseconds,
        $(if ($card -ne [IntPtr]::Zero -and [W]::IsWindowVisible($card)) { 'visible' } else { '-' }),
        $(if ($setup -ne [IntPtr]::Zero -and [W]::IsWindowVisible($setup)) { 'visible' } else { '-' }))
}
$lines | ForEach-Object { Write-Output $_ }
Write-Output "shots -> $OutDir"
