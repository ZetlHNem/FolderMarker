# Export the tray icon (icons\menu.ico, the one TrayWin32 loads) to PNG so it can be eyeballed.
# ASCII only.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ico = "C:\Users\EDY\AppData\Local\Programs\FolderMarker\icons\menu.ico"
$dst = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\menu-ico.png"

$icon = New-Object System.Drawing.Icon($ico, 32, 32)
$bmp = $icon.ToBitmap()
$out = New-Object System.Drawing.Bitmap(128, 128)
$g = [System.Drawing.Graphics]::FromImage($out)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.Clear([System.Drawing.Color]::FromArgb(243, 243, 243))
$g.DrawImage($bmp, 0, 0, 128, 128)
$out.Save($dst, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $out.Dispose(); $bmp.Dispose(); $icon.Dispose()
Write-Output ("saved " + $dst)
