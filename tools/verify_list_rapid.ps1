param([int]$GroupY = 346, [int]$ClickX = 200, [int]$W = 600, [int]$H = 400)

# Rapid double-click on a group header (cancel path) + narrow window sanity shots.
# ASCII only.

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class RC {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
}
"@

$bin  = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$proj = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker"
$dir  = Join-Path $proj "verify_shots\probe"
$data = Join-Path $env:LOCALAPPDATA "FolderMarker"
$marked = Join-Path $data "marked.txt"
$settings = Join-Path $data "settings.txt"
$backup = Join-Path $proj "verify_shots\marked.bak"

if (Test-Path $marked) { Copy-Item $marked $backup -Force } else { Set-Content $backup "" -Encoding UTF8 }
$lines = @("$proj")
foreach ($s in @("ui","ui\Pages","src","src\core","tools","dist","bin","obj","icons","packaging")) { $lines += (Join-Path $proj $s) }
foreach ($s in @("obj","dist")) { $lines += (Join-Path $proj "obj\$s") }
$lines | Set-Content $marked -Encoding UTF8
@("WindowWidth=$W","WindowHeight=$H","Paused=0","Theme=1","Material=1","SolidOpacity=100","DarkScrim=1","MaterialDensity=0") |
    Set-Content $settings -Encoding Ascii

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1200

try {
  Start-Process $bin
  Start-Sleep -Seconds 7
  $proc = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -ne "" } | Select-Object -First 1
  $hwnd = $proc.MainWindowHandle
  for ($i = 0; $i -lt 12; $i++) {
    [void][RC]::SetWindowPos($hwnd, [IntPtr](-2), 0, 0, 0, 0, 0x0043)
    [void][RC]::SetWindowPos($hwnd, [IntPtr](-1), 0, 0, 0, 0, 0x0043)
    [void][RC]::BringWindowToTop($hwnd)
    [void][RC]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 250
    if ([RC]::GetForegroundWindow() -eq $hwnd) { break }
  }
  Start-Sleep -Milliseconds 600

  $r = New-Object RC+RECT
  [void][RC]::DwmGetWindowAttribute($hwnd, 9, [ref]$r, 16)
  $ww = $r.R - $r.L; $hh = $r.B - $r.T
  $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  function Shoot([string]$name) {
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
    $bmp.Save((Join-Path $dir $name), [System.Drawing.Imaging.ImageFormat]::Png)
  }
  function Click() {
    [void][RC]::SetCursorPos($r.L + $ClickX, $r.T + $GroupY)
    Start-Sleep -Milliseconds 60
    [void][RC]::mouse_event(2,0,0,0,[IntPtr]::Zero)
    [void][RC]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  }

  Shoot "r-narrow.png"
  Click; Start-Sleep -Milliseconds 90; Click        # 折叠中再点一次 -> 走 Cancel 路径
  Start-Sleep -Milliseconds 900
  Shoot "r-rapid1.png"
  Click; Start-Sleep -Milliseconds 900
  Shoot "r-after.png"
  Write-Output ("done " + $ww + "x" + $hh)
  $g.Dispose(); $bmp.Dispose()
}
finally {
  Copy-Item $backup $marked -Force
  Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  Write-Output "restored"
}
