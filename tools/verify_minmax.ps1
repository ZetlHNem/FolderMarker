# Verify WM_GETMINMAXINFO min-size: send the message to the window and read back ptMinTrackSize.
# Expect X=600*scale, Y=400*scale (scale = dpi/96).
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class MMQ {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct MINMAXINFO {
    public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
  }
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
}
"@

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$hwnd = $p.MainWindowHandle

# allocate a native MINMAXINFO (40 bytes), prefill with 0, send the message
$size = [System.Runtime.InteropServices.Marshal]::SizeOf([type][MMQ+MINMAXINFO])
$ptr = [System.Runtime.InteropServices.Marshal]::AllocHGlobal($size)
for ($i = 0; $i -lt $size; $i++) { [System.Runtime.InteropServices.Marshal]::WriteByte($ptr, $i, 0) }
[void][MMQ]::SendMessage($hwnd, 0x0024, [IntPtr]::Zero, $ptr)   # WM_GETMINMAXINFO
$mmi = [System.Runtime.InteropServices.Marshal]::PtrToStructure($ptr, [type][MMQ+MINMAXINFO])
[System.Runtime.InteropServices.Marshal]::FreeHGlobal($ptr)

$dpi = [MMQ]::GetDpiForWindow($hwnd)
$scale = $dpi / 96.0
$expX = [int][Math]::Round(600 * $scale)
$expY = [int][Math]::Round(400 * $scale)
Write-Output ("dpi=" + $dpi + " scale=" + [Math]::Round($scale,2))
Write-Output ("ptMinTrackSize = " + $mmi.ptMinTrackSize.X + " x " + $mmi.ptMinTrackSize.Y)
Write-Output ("expected       = " + $expX + " x " + $expY)
if ($mmi.ptMinTrackSize.X -eq $expX -and $mmi.ptMinTrackSize.Y -eq $expY) {
    Write-Output "PASS: min-size limit is active"
} else {
    Write-Output "FAIL: min-size limit not applied"
}
