param([switch]$Installed)

# Check whether the main window has an icon handle (Alt+Tab / task view shows a
# generic placeholder when WM_GETICON returns 0). ASCII only.

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class WI {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
}
"@

$exe = if ($Installed) { Join-Path $env:LOCALAPPDATA "Programs\FolderMarker\FolderMarker.exe" }
       else { "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe" }

for ($i = 0; $i -lt 20; $i++) {
  $p = Get-Process FolderMarker -ErrorAction SilentlyContinue
  if (-not $p) { break }
  $p | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep -Milliseconds 250
}

Start-Process $exe -ArgumentList "--page=marks"
$proc = $null
for ($i = 0; $i -lt 20; $i++) {
  Start-Sleep -Seconds 1
  $proc = Get-Process FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -ne "" } | Select-Object -First 1
  if ($proc) { Start-Sleep -Milliseconds 800; break }
}
if (-not $proc) { Write-Output "no window"; exit 1 }
$h = $proc.MainWindowHandle

# WM_GETICON = 0x007F, ICON_SMALL2 = 2, ICON_BIG = 1, ICON_SMALL = 0
$small = [WI]::SendMessage($h, 0x007F, [IntPtr]2, [IntPtr]0)
$big   = [WI]::SendMessage($h, 0x007F, [IntPtr]1, [IntPtr]0)
Write-Output ("target  " + $exe)
Write-Output ("hwnd    " + $h)
Write-Output ("ICON_SMALL2 = " + $small + $(if ($small -ne 0) { "  (set)" } else { "  (NULL -> task list shows placeholder)" }))
Write-Output ("ICON_BIG    = " + $big + $(if ($big -ne 0) { "  (set)" } else { "  (NULL)" }))

Get-Process FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
