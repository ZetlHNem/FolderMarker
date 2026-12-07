# Verify: during a fast edge-drag resize, newly exposed window area should NOT flash white.
# Captures frames at high rate while simulating a drag on the right edge, then reports
# how many frames contain near-white pixels (250,250,250+) in the window region.
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class RF {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
}
"@

$dir = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\resize_frames"
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
Get-ChildItem $dir -Filter *.png -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$h = $p.MainWindowHandle
[void][RF]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 500

$r = New-Object RF+RECT
[void][RF]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
Write-Output ("start size: " + ($r.R-$r.L) + "x" + ($r.B-$r.T))

# drag right edge outward fast, capture continuously in parallel steps
# NOTE: the resize grip lives in the invisible border OUTSIDE the DWM frame -> use GetWindowRect
$wr = New-Object RF+RECT
[void][RF]::GetWindowRect($h, [ref]$wr)
$sx = $wr.R - 1; $sy = [int](($wr.T + $wr.B) / 2)
Write-Output ("drag grip at (" + $sx + "," + $sy + ") winrect=" + $wr.L + ".." + $wr.R)
[void][RF]::SetCursorPos($sx, $sy)
Start-Sleep -Milliseconds 250
[RF]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)   # LEFTDOWN on edge -> resize mode

$sw = [Diagnostics.Stopwatch]::StartNew()
$idx = 0
for ($i = 1; $i -le 10; $i++) {
    [void][RF]::SetCursorPos($sx + ($i * 35), $sy)   # pull outward fast
    # capture 2 frames between steps
    for ($k = 0; $k -lt 2; $k++) {
        $rr = New-Object RF+RECT
        [void][RF]::DwmGetWindowAttribute($h, 9, [ref]$rr, 16)
        $w = [Math]::Min(1400, $rr.R - $rr.L); $ht = [Math]::Min(900, $rr.B - $rr.T)
        if ($w -gt 0 -and $ht -gt 0) {
            $bmp = New-Object System.Drawing.Bitmap($w, $ht)
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            $g.CopyFromScreen($rr.L, $rr.T, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
            $g.Dispose()
            $bmp.Save((Join-Path $dir ("f{0:D3}.png" -f $idx)), [System.Drawing.Imaging.ImageFormat]::Png)
            $bmp.Dispose()
            $idx++
        }
    }
}
[RF]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)   # LEFTUP
Start-Sleep -Milliseconds 300

$r2 = New-Object RF+RECT
[void][RF]::DwmGetWindowAttribute($h, 9, [ref]$r2, 16)
Write-Output ("end size: " + ($r2.R-$r2.L) + "x" + ($r2.B-$r2.T))
Write-Output ("captured $idx frames in $($sw.ElapsedMilliseconds)ms")

# analyze: count near-white AND near-black pixels per frame (sample every 6th pixel)
Get-ChildItem $dir -Filter *.png | Sort-Object Name | ForEach-Object {
    $bmp = [System.Drawing.Bitmap]::FromFile($_.FullName)
    $white = 0; $black = 0; $total = 0
    for ($y = 10; $y -lt $bmp.Height - 10; $y += 6) {
        for ($x = 10; $x -lt $bmp.Width - 10; $x += 6) {
            $c = $bmp.GetPixel($x, $y); $total++
            if ($c.R -ge 250 -and $c.G -ge 250 -and $c.B -ge 250) { $white++ }
            elseif ($c.R -le 8 -and $c.G -le 8 -and $c.B -le 8) { $black++ }
        }
    }
    $bmp.Dispose()
    $wp = if ($total) { [Math]::Round(100.0 * $white / $total, 1) } else { 0 }
    $bp = if ($total) { [Math]::Round(100.0 * $black / $total, 1) } else { 0 }
    Write-Output ("{0}: white {1}%  black {2}%" -f $_.Name, $wp, $bp)
}
