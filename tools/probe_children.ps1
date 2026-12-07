# Enumerate child windows of the FolderMarker main window: class names + rects.
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class CW {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
}
"@

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$h = $p.MainWindowHandle
$sb = New-Object System.Text.StringBuilder 256
[void][CW]::GetClassName($h, $sb, 256)
Write-Output ("main hwnd=0x{0:X} class={1}" -f $h.ToInt64(), $sb.ToString())

$cb = {
    param($ch, $l)
    $s = New-Object System.Text.StringBuilder 256
    [void][CW]::GetClassName($ch, $s, 256)
    $r = New-Object CW+RECT
    [void][CW]::GetWindowRect($ch, [ref]$r)
    $vis = [CW]::IsWindowVisible($ch)
    Write-Output ("  child 0x{0:X} class={1} vis={2} rect=({3},{4})-({5},{6}) {7}x{8}" -f `
        $ch.ToInt64(), $s.ToString(), $vis, $r.L, $r.T, $r.R, $r.B, ($r.R-$r.L), ($r.B-$r.T))
    return $true
}
[void][CW]::EnumChildWindows($h, $cb, [IntPtr]::Zero)
