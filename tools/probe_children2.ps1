# Reliable child-window enumeration (C# delegate, not PS scriptblock).
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;
public class CW2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  private delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
  public static List<string> List(IntPtr parent) {
    var res = new List<string>();
    EnumChildWindows(parent, (h, l) => {
      var sb = new StringBuilder(256);
      GetClassName(h, sb, 256);
      RECT r; GetWindowRect(h, out r);
      res.Add(string.Format("0x{0:X} class={1} rect=({2},{3})-({4},{5}) {6}x{7}",
        h.ToInt64(), sb.ToString(), r.L, r.T, r.R, r.B, r.R-r.L, r.B-r.T));
      return true;
    }, IntPtr.Zero);
    return res;
  }
}
"@

$p = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
     Where-Object { $_.Path -like "*WorkBuddy*" -and $_.MainWindowHandle -ne 0 } |
     Select-Object -First 1
if (-not $p) { Write-Output "no test window"; exit 1 }
$h = $p.MainWindowHandle
Write-Output ("main hwnd=0x{0:X}" -f $h.ToInt64())
$lines = [CW2]::List($h)
if ($lines.Count -eq 0) { Write-Output "  (no child windows)" }
foreach ($l in $lines) { Write-Output ("  " + $l) }
