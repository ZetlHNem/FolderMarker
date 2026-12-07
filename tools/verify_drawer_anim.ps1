# Verify drawer expand/collapse animates (intermediate frames), not instant snap.
# ASCII only.
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class DA {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int sz);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  public static IntPtr Find(string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h,l) => {
      if (!IsWindowVisible(h)) return true;
      var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
      if (sb.ToString().Contains(title)) { found = h; return false; }
      return true;
    }, IntPtr.Zero);
    return found;
  }
  public static void Click(int x, int y) {
    SetCursorPos(x, y);
    System.Threading.Thread.Sleep(60);
    mouse_event(0x0002,0,0,0,IntPtr.Zero); mouse_event(0x0004,0,0,0,IntPtr.Zero);
  }
}
"@

$exe = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe"
$dir = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\drawer_frames"
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
$old = @(Get-ChildItem $dir -Filter *.png -ErrorAction SilentlyContinue)
if ($old.Count -gt 0) { Remove-Item -Path $old.FullName -Force -ErrorAction SilentlyContinue }

Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 800
Start-Process $exe
Start-Sleep -Seconds 7

# window title is 文件夹标记; use process main window handle instead (EnumWindows unreliable for WinUI)
$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no window"; exit 1 }
$h = $p.MainWindowHandle
[void][DA]::SetForegroundWindow($h)
# 强制置顶，防止截图抓到别的窗口（环境里前台切换会被拦截）
[void][DA]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0043)   # HWND_TOPMOST | NOMOVE | NOSIZE | SHOWWINDOW
Start-Sleep -Milliseconds 500

$r = New-Object DA+RECT
[void][DA]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
$ww = [int]($r.R - $r.L); $hh = [int]($r.B - $r.T); $rx = [int]$r.L; $ry = [int]$r.T
Write-Output "window ${ww}x${hh}"

function Shoot($name) {
  $b = New-Object System.Drawing.Bitmap($ww, $hh)
  $g = [System.Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen($rx, $ry, 0, 0, $b.Size)
  $b.Save((Join-Path $dir $name))
  $g.Dispose(); $b.Dispose()
}

# navigate to 外观 page: click nav item at left (y~255 in 1180x760 default)
[DA]::Click(($rx+30), ($ry+238))
Start-Sleep -Milliseconds 900

# click theme card header to expand; capture rapid frames during animation
[DA]::Click(($rx+250), ($ry+160))
for ($i=0; $i -lt 12; $i++) {
  Shoot ("ex{0:d2}.png" -f $i)
  Start-Sleep -Milliseconds 30
}
Start-Sleep -Milliseconds 600
Shoot "ex-final.png"

# click again to collapse; capture frames
[DA]::Click(($rx+250), ($ry+160))
for ($i=0; $i -lt 12; $i++) {
  Shoot ("co{0:d2}.png" -f $i)
  Start-Sleep -Milliseconds 30
}
Start-Sleep -Milliseconds 600
Shoot "co-final.png"

Write-Output "frames captured in $dir"
