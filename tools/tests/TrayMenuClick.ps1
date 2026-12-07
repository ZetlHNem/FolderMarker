param(
    [string]$ExePath = "$env:LOCALAPPDATA\Programs\FolderMarker\FolderMarker.exe",
    [ValidateSet('Invoke', 'Pointer')][string]$Mode = 'Invoke',
    [switch]$MissingResultDirectory
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (-not ('TrayMenuClickNative' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class TrayMenuClickNative {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowW(string c, string n);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h,int m,IntPtr w,IntPtr l);
    public delegate bool EnumWindowProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowProc callback, IntPtr data);
    public static IntPtr[] ProcessWindows(int target) {
        var windows = new System.Collections.Generic.List<IntPtr>();
        EnumWindows((window, data) => { uint pid; GetWindowThreadProcessId(window, out pid); if (pid == target) windows.Add(window); return true; }, IntPtr.Zero);
        return windows.ToArray();
    }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w,out uint pid);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
}
"@
}
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$output = Join-Path $root ('build\tray-click-' + $Mode + '-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $output | Out-Null
$result = Join-Path $output 'result.txt'
# Standalone menu helper only: no tray parent exists to dispatch the selected command.
if ($MissingResultDirectory) {
    # Remove only the empty directory just created above; never recursively delete.
    Remove-Item -LiteralPath $output
}
$run = Start-Process -FilePath $ExePath -ArgumentList @('traymenu', ('"' + $result + '"'), '100', '100') -WindowStyle Hidden -PassThru
$saved = New-Object TrayMenuClickNative+Point
$null = [TrayMenuClickNative]::GetCursorPos([ref]$saved)
try {
    $item = $null
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        Start-Sleep -Milliseconds 250
        if ($run.HasExited) { throw ('Menu helper exited before selection: ' + $run.ExitCode) }
        foreach ($hwnd in [TrayMenuClickNative]::ProcessWindows($run.Id)) {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
            if (-not $window) { continue }
            $elements = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($element in $elements) {
                if ($element.Current.ClassName -eq 'MenuFlyoutItem' -and $element.Current.Name.Contains('管理')) {
                    $item = $element
                    break
                }
            }
            if ($item) { break }
        }
        if ($item) { break }
    }
    if (-not $item) { throw 'Menu item not found within 7.5 seconds' }
    if ($Mode -eq 'Invoke') {
        $pattern = $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $pattern.Invoke()
    } else {
        $rect = $item.Current.BoundingRectangle
        $point = New-Object TrayMenuClickNative+Point
        $point.X = [int]($rect.X + $rect.Width / 2)
        $point.Y = [int]($rect.Y + $rect.Height / 2)
        [uint32]$hitPid = 0
        $null = [TrayMenuClickNative]::GetWindowThreadProcessId([TrayMenuClickNative]::WindowFromPoint($point), [ref]$hitPid)
        Write-Output ("Expected helper PID=$($run.Id); hit PID=$hitPid; item rectangle=$rect")
        if ($hitPid -ne $run.Id) { throw 'Target belongs to another process; no pointer input sent' }
        $null = [TrayMenuClickNative]::SetCursorPos($point.X, $point.Y)
        Start-Sleep -Milliseconds 100
        $null = [TrayMenuClickNative]::GetWindowThreadProcessId([TrayMenuClickNative]::WindowFromPoint($point), [ref]$hitPid)
        if ($hitPid -ne $run.Id) { throw 'Target changed before click; no pointer input sent' }
        [TrayMenuClickNative]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
        [TrayMenuClickNative]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    }
    if (-not $run.WaitForExit(4000)) { throw 'Menu did not exit after selection' }
    if (-not (Test-Path -LiteralPath $result)) { throw 'Menu produced no command result' }
    $command = (Get-Content -LiteralPath $result -Raw).Trim()
    Write-Output ("RESULT=$command; OUTPUT=$output")
    if ($command -ne '1') { throw ('Open management selection returned ' + $command + ', expected 1') }
} finally {
    $null = [TrayMenuClickNative]::SetCursorPos($saved.X, $saved.Y)
    if (-not $run.HasExited) { Stop-Process -Id $run.Id -Force; $null = $run.WaitForExit(2000) }
}
