param([int]$GroupY = 254, [int]$ClickX = 200)

# Inject a few test entries into marked.txt (backed up + restored), then burst-capture
# the marks list while a group collapses and expands. ASCII only.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class LA2 {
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
$dir  = Join-Path $proj "verify_shots\list_frames"
$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$marked = Join-Path $data "marked.txt"
$backup = Join-Path $proj "verify_shots\marked.bak"
$settings = Join-Path $data "settings.txt"
New-Item -ItemType Directory -Force -Path $dir | Out-Null

# ---------- test data ----------
if (Test-Path $marked) { Copy-Item $marked $backup -Force } else { Set-Content $backup "" -Encoding UTF8 }
$subs = @("ui","ui\Pages","src","src\core","tools","dist","bin","obj","icons","packaging")
$lines = @("$proj")
foreach ($s in $subs) { $lines += (Join-Path $proj $s) }
foreach ($s in @("obj","dist")) { $lines += (Join-Path $proj "obj\$s") }
$lines | Set-Content $marked -Encoding UTF8

@("WindowWidth=900","WindowHeight=760","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") |
    Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200

$restored = $false
function Restore-Data {
  if (-not $restored) {
    Copy-Item $backup $marked -Force
    $script:restored = $true
    Write-Output "marked.txt restored"
  }
}

try {
  Start-Process $bin
  Start-Sleep -Seconds 7

  $proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
  if (-not $proc) { Write-Output "no test window"; exit 1 }
  $hwnd = $proc.MainWindowHandle
  [void][LA2]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
  [void][LA2]::SetForegroundWindow($hwnd)
  Start-Sleep -Milliseconds 900

  $r = New-Object LA2+RECT
  [void][LA2]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
  $ww = $r.R - $r.L; $hh = $r.B - $r.T
  $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
  $g = [System.Drawing.Graphics]::FromImage($bmp)

  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  function Shoot([string]$name) {
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
    $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("  " + $name + " @" + $sw.ElapsedMilliseconds + "ms")
  }

  Shoot "a-full.png"

  # 收起
  [void][LA2]::SetCursorPos($r.L + $ClickX, $r.T + $GroupY)
  Start-Sleep -Milliseconds 100
  [void][LA2]::mouse_event(2,0,0,0,[IntPtr]::Zero)
  [void][LA2]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  for ($i = 0; $i -lt 8; $i++) { Shoot ("b-col-" + $i.ToString("00") + ".png") }
  Start-Sleep -Milliseconds 600
  Shoot "c-collapsed.png"

  # 展开
  [void][LA2]::mouse_event(2,0,0,0,[IntPtr]::Zero)
  [void][LA2]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  for ($i = 0; $i -lt 10; $i++) { Shoot ("d-exp-" + $i.ToString("00") + ".png") }
  Start-Sleep -Milliseconds 600
  Shoot "e-expanded.png"

  $g.Dispose(); $bmp.Dispose()
  Write-Output ("done " + $ww + "x" + $hh)
}
finally {
  Restore-Data
  Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}
