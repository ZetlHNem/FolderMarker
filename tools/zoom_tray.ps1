# Crop + upscale the notification-area strip so the tray icon is readable.
# ASCII only.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$src = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\tray-area.png"
$dst = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\tray-zoom.png"

$img = [System.Drawing.Image]::FromFile($src)
# strip is 560x96; icons sit around y=58..86, x=215..340
$crop = New-Object System.Drawing.Rectangle(200, 52, 160, 36)
$out = New-Object System.Drawing.Bitmap(640, 144)
$g = [System.Drawing.Graphics]::FromImage($out)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$g.DrawImage($img, (New-Object System.Drawing.Rectangle(0, 0, 640, 144)), $crop, [System.Drawing.GraphicsUnit]::Pixel)
$out.Save($dst, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $out.Dispose(); $img.Dispose()
Write-Output ("saved " + $dst)
