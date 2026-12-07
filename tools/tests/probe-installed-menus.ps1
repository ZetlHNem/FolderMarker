# Interactive integration check scoped to an empty test Explorer window.
param(
    [ValidateSet('Open','RightClick','Classic','Dump','Hover','Click','Escape','SelectBoth','Shot')][string]$Action = 'Dump',
    [string]$Name = '',
    [string]$Root = '',
    [string]$Shot = 'menu.png'
)
$ErrorActionPreference = 'Stop'
if (-not $Name) { $Name = -join @([char]0x6587,[char]0x4ef6,[char]0x5939,[char]0x6807,[char]0x8bb0) }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class MenuProbeInput {
 [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, IntPtr extra);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
}
'@
[MenuProbeInput]::SetProcessDPIAware() | Out-Null
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
if (-not $Root) { $Root = Join-Path $repo 'build\menu-integration' }
function FindName($element, $text) {
    $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $text))
}
function Windows {
    $shell = New-Object -ComObject Shell.Application
    @($shell.Windows()) | Where-Object {
        try { ([uri]$_.LocationURL).LocalPath.TrimEnd('\') -ieq $Root.TrimEnd('\') } catch { $false }
    }
}
function PopupElements {
    [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { $_.Current.ClassName -in @('#32768','Xaml_WindowedPopupClass','Microsoft.UI.Content.PopupWindowSiteBridge') }
}
if ($Action -eq 'Open') {
    New-Item -ItemType Directory -Path (Join-Path $Root 'Folder A'),(Join-Path $Root 'Folder B') -Force | Out-Null
    Start-Process -FilePath explorer.exe -ArgumentList ('"' + $Root + '"') -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds(15)
    do { $window = @(Windows) | Select-Object -First 1; if ($window) { break }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $deadline)
    if (-not $window) { throw 'Test Explorer window did not appear' }
    [MenuProbeInput]::ShowWindow([IntPtr]$window.HWND,9) | Out-Null
    [MenuProbeInput]::SetWindowPos([IntPtr]$window.HWND,[IntPtr]::Zero,80,80,1000,650,0x40) | Out-Null
    [MenuProbeInput]::SetForegroundWindow([IntPtr]$window.HWND) | Out-Null
    Start-Sleep -Milliseconds 600
    "OPEN: HWND=$($window.HWND)"
    exit
}
$window = @(Windows) | Select-Object -First 1
if (-not $window) { throw 'Open the isolated test Explorer window first' }
$owner = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$window.HWND)
if ($Action -in @('RightClick','Classic','SelectBoth')) {
    [MenuProbeInput]::SetForegroundWindow([IntPtr]$window.HWND) | Out-Null
    $item = FindName $owner 'Folder A'
    if (-not $item) { throw 'Test folder item not found' }
    $rect = $item.Current.BoundingRectangle
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [MenuProbeInput]::SetCursorPos([int]($rect.Left + [Math]::Min(50,$rect.Width / 2)),[int]($rect.Top + $rect.Height / 2)) | Out-Null
    [MenuProbeInput]::mouse_event(2,0,0,0,[IntPtr]::Zero)
    [MenuProbeInput]::mouse_event(4,0,0,0,[IntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    if ($Action -eq 'SelectBoth') {
        $first = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $first.Select()
        $second = FindName $owner 'Folder B'
        if (-not $second) { throw 'Second test folder item not found' }
        $second.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
        'SELECTED BOTH'; exit
    }
    if ($Action -eq 'Classic') { [System.Windows.Forms.SendKeys]::SendWait('+{F10}') }
    else { [MenuProbeInput]::mouse_event(8,0,0,0,[IntPtr]::Zero); [MenuProbeInput]::mouse_event(16,0,0,0,[IntPtr]::Zero) }
    Start-Sleep -Milliseconds 600
}
if ($Action -eq 'Escape') { [System.Windows.Forms.SendKeys]::SendWait('{ESC}{ESC}{ESC}'); exit }
if ($Action -in @('Hover','Click')) {
    $hit = $null
    foreach ($popup in @(PopupElements)) { $hit = FindName $popup $Name; if ($hit) { break } }
    if (-not $hit) { $hit = FindName $owner $Name }
    if (-not $hit) { throw "Menu item not found: $Name" }
    $rect = $hit.Current.BoundingRectangle
    [MenuProbeInput]::SetCursorPos([int]($rect.Left + $rect.Width / 2),[int]($rect.Top + $rect.Height / 2)) | Out-Null
    if ($Action -eq 'Click') { [MenuProbeInput]::mouse_event(2,0,0,0,[IntPtr]::Zero); [MenuProbeInput]::mouse_event(4,0,0,0,[IntPtr]::Zero) }
    Start-Sleep -Milliseconds 600
}
if ($Action -eq 'Shot') {
    $bmp = [System.Drawing.Bitmap]::new(1100,760)
    $graphics = [System.Drawing.Graphics]::FromImage($bmp)
    $graphics.CopyFromScreen(60,60,0,0,[System.Drawing.Size]::new(1100,760))
    $bmp.Save((Join-Path $Root $Shot),[System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bmp.Dispose()
    "SHOT: $(Join-Path $Root $Shot)"
}
foreach ($popup in @(PopupElements)) {
    "POPUP: $($popup.Current.ClassName)"
    $popup.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) |
        ForEach-Object { if ($_.Current.Name) { "  $($_.Current.ControlType.ProgrammaticName): $($_.Current.Name)" } }
}
if ($Action -eq 'Dump') {
    $owner.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) |
        ForEach-Object { if ($_.Current.Name) { "  $($_.Current.ControlType.ProgrammaticName): $($_.Current.Name)" } }
}
