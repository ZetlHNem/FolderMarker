param([int]$GroupY = 254, [int]$ClickX = 200, [int]$Count = 16, [int]$W = 900, [int]$H = 760)

# Same dense probe, but with the user's real marked.txt (read-only) - single group / single row case.
# ASCII only.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class RP {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
"@

$bin  = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$proj = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker"
$dir  = Join-Path $proj "verify_shots\real"
$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$settings = Join-Path $data "settings.txt"
New-Item -ItemType Directory -Force -Path $dir | Out-Null

@("WindowWidth=$W","WindowHeight=$H","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") |
    Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200

$env:FM_ANIM_TRACE = "1"
Start-Process $bin
Start-Sleep -Seconds 7
$proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "no window"; exit 1 }
$hwnd = $proc.MainWindowHandle
[void][RP]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
[void][RP]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 900

$r = New-Object RP+RECT
[void][RP]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
$ww = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap($ww, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$log = New-Object System.Collections.Generic.List[string]

function Snap([string]$name) {
  $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
  $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
  $log.Add("$name, $($sw.ElapsedMilliseconds)")
}

Snap "a-full.png"
[void][RP]::SetCursorPos($r.L + $ClickX, $r.T + $GroupY)
Start-Sleep -Milliseconds 80
[void][RP]::mouse_event(2,0,0,0,[IntPtr]::Zero)
[void][RP]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Snap "b-click.png"
for ($i = 0; $i -lt $Count; $i++) { Snap ("b-" + $i.ToString("00") + ".png") }

Start-Sleep -Milliseconds 500
[void][RP]::SetCursorPos($r.L + $ClickX, $r.T + $GroupY)
Start-Sleep -Milliseconds 80
[void][RP]::mouse_event(2,0,0,0,[IntPtr]::Zero)
[void][RP]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Snap "c-click.png"
for ($i = 0; $i -lt $Count; $i++) { Snap ("c-" + $i.ToString("00") + ".png") }

$log -join "`n" | Set-Content (Join-Path $dir "times.txt") -Encoding Ascii
Write-Output ($log -join "`n")
$g.Dispose(); $bmp.Dispose()
Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
