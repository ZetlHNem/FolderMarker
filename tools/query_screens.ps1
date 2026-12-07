# Print screen bounds and DPI for a window. ASCII only.
param([long]$Hwnd = 0)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class DPIQ {
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
}
"@
[System.Windows.Forms.Screen]::AllScreens | ForEach-Object {
    Write-Output ("screen: " + $_.Bounds + " primary=" + $_.Primary + " wa=" + $_.WorkingArea)
}
if ($Hwnd -ne 0) {
    Write-Output ("dpi=" + [DPIQ]::GetDpiForWindow([IntPtr]$Hwnd))
}
