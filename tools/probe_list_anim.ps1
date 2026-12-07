param([int]$GroupY = 346, [int]$ClickX = 200, [int]$Count = 40, [string]$Tag = "p")

# Dense sampling probe: crop only the row block, save every ~15ms, dump timestamps.
# ASCII only.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class LP {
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
$dir  = Join-Path $proj "verify_shots\probe"
$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$marked = Join-Path $data "marked.txt"
$settings = Join-Path $data "settings.txt"
New-Item -ItemType Directory -Force -Path $dir | Out-Null

$backup = Join-Path $proj "verify_shots\marked.bak"
if (Test-Path $marked) { Copy-Item $marked $backup -Force } else { Set-Content $backup "" -Encoding UTF8 }
$lines = @("$proj")
foreach ($s in @("ui","ui\Pages","src","src\core","tools","dist","bin","obj","icons","packaging")) { $lines += (Join-Path $proj $s) }
foreach ($s in @("obj","dist")) { $lines += (Join-Path $proj "obj\$s") }
$lines | Set-Content $marked -Encoding UTF8
@("WindowWidth=900","WindowHeight=760","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") |
    Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200

try {
  Start-Process $bin
  Start-Sleep -Seconds 7
  $proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
  $hwnd = $proc.MainWindowHandle
  [void][LP]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
  [void][LP]::SetForegroundWindow($hwnd)
  Start-Sleep -Milliseconds 900

  $r = New-Object LP+RECT
  [void][LP]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
  $cw = 700; $ch = 380; $cx = 78; $cy = 330     # row block region inside window
  $bmp = New-Object System.Drawing.Bitmap($cw, $ch)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  $log = New-Object System.Collections.Generic.List[string]

  function Snap([string]$name) {
    $g.CopyFromScreen($r.L + $cx, $r.T + $cy, 0, 0, (New-Object System.Drawing.Size($cw, $ch)))
    $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $log.Add("$name, $($sw.ElapsedMilliseconds)")
  }

  Snap "p-before.png"
  [void][LP]::SetCursorPos($r.L + $ClickX, $r.T + $GroupY)
  Start-Sleep -Milliseconds 80
  [void][LP]::mouse_event(2,0,0,0,[IntPtr]::Zero)
  [void][LP]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  Snap "p-click.png"
  for ($i = 0; $i -lt $Count; $i++) { Snap ("p-" + $i.ToString("00") + ".png") }

  Start-Sleep -Milliseconds 400
  [void][LP]::SetCursorPos($r.L + $ClickX, $r.T + $GroupY)
  Start-Sleep -Milliseconds 80
  [void][LP]::mouse_event(2,0,0,0,[IntPtr]::Zero)
  [void][LP]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  Snap "q-click.png"
  for ($i = 0; $i -lt $Count; $i++) { Snap ("q-" + $i.ToString("00") + ".png") }

  $log -join "`n" | Set-Content (Join-Path $dir "times.txt") -Encoding Ascii
  Write-Output ($log -join "`n")
  $g.Dispose(); $bmp.Dispose()
}
finally {
  Copy-Item $backup $marked -Force
  Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  Write-Output "restored"
}
