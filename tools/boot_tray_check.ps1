# Simulate the current HKCU Run command. Requires a clean start and tray enabled.
# The resident host also exists when the tray is off, so check the icon separately.
# ASCII only.

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
if (-not ('FMResidentProbe' -as [type])) {
  Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class FMResidentProbe {
  [StructLayout(LayoutKind.Sequential)]
  private struct IconId { public int size; public IntPtr window; public uint id; public Guid guid; }
  [StructLayout(LayoutKind.Sequential)]
  private struct Rect { public int left, top, right, bottom; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
  public static extern IntPtr FindWindowW(string cls, string name);
  [DllImport("user32.dll")]
  private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
  [DllImport("shell32.dll")]
  private static extern int Shell_NotifyIconGetRect(ref IconId icon, out Rect rect);
  public static uint Owner(IntPtr window) {
    uint pid;
    GetWindowThreadProcessId(window, out pid);
    return pid;
  }
  public static int IconStatus(IntPtr window) {
    var icon = new IconId { size = Marshal.SizeOf(typeof(IconId)), window = window, id = 1 };
    Rect rect;
    return Shell_NotifyIconGetRect(ref icon, out rect);
  }
}
"@
}

$exe = Join-Path $env:LOCALAPPDATA "Programs\FolderMarker\FolderMarker.exe"
$session = (Get-Process -Id $PID).SessionId
function Get-ResidentProcesses {
  Get-Process FolderMarker -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $session }
}
if (Get-ResidentProcesses) { throw 'FolderMarker is already running. Close it manually before testing boot.' }

$boot = Start-Process -FilePath $exe -ArgumentList 'boot' -WorkingDirectory $env:USERPROFILE -WindowStyle Hidden -PassThru
Start-Sleep -Seconds 8
$processes = @(Get-ResidentProcesses)
if ($boot.HasExited -or $processes.Count -ne 1 -or $processes[0].Id -ne $boot.Id) {
  throw 'Expected a single resident process after boot.'
}
$className = 'FolderMarkerResidentHost3'
$h = [FMResidentProbe]::FindWindowW($className, $className)
if ($h -eq [IntPtr]::Zero -or [FMResidentProbe]::Owner($h) -ne $boot.Id) {
  throw 'Resident host not found in the boot process.'
}
$status = [FMResidentProbe]::IconStatus($h)
if ($status -ne 0) { throw "Tray icon not located (HRESULT=$status). Check that the tray is enabled." }
Write-Output "resident pid=$($boot.Id) hwnd=$h tray icon found"
Write-Output ('visible windows=' + [int]($processes[0].MainWindowHandle -ne 0))

$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$w = 560; $hh = 96
$x = $b.Right - $w; $y = $b.Bottom - $hh
$bmp = New-Object System.Drawing.Bitmap($w, $hh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($w, $hh)))
$dir = [System.IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot "..\verify_shots"))
$out = Join-Path $dir.FullName "tray-area.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Write-Output ("shot=" + $out + " screen=" + $b.Width + "x" + $b.Height)
