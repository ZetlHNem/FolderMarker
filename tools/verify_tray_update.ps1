# Verify the tray menu shows the "new version" item above 打开管理.
# ASCII only (PS 5.1 reads BOM-less UTF-8 as ANSI).
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class TU {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
}
"@

$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$vf = Join-Path $data "update_available.txt"
$exe = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$out = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\tray-update-item.png"
$result = Join-Path $env:TEMP "fm_traymenu_verify_result.txt"

# inject a fake new version so the menu item must appear
[System.IO.File]::WriteAllText($vf, "v9.9.9")
if (Test-Path $result) { Remove-Item $result -Force }

# pop the menu at a fixed spot on screen (menu grows down-right)
$x = 500; $y = 300
[void][TU]::SetCursorPos($x, $y)
$argLine = "traymenu `"$result`" $x $y"
$p = Start-Process -FilePath $exe -ArgumentList $argLine -PassThru
Start-Sleep -Seconds 5
Write-Output ("menu pid=" + $p.Id + " alive=" + (-not $p.HasExited))

# full-screen capture so we see the flyout wherever it anchored
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap($bounds.Width, $bounds.Height)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$bmp.Save($out)
$g.Dispose(); $bmp.Dispose()

# cleanup: menu process + injected version file
try { $p.Kill() } catch {}
if (Test-Path $vf) { Remove-Item $vf -Force }
Write-Output ("saved: " + $out)
