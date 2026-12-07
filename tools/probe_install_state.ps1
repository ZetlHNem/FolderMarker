# 点完安装之后逐帧记录窗口状态，看清它到底是切到完成页还是被关掉了。
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\state'
)
$ErrorActionPreference = 'Continue'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DPI {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
}
'@
[void][DPI]::SetProcessDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class MS {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
'@
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

function Shot($path) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Left, $b.Top, 0, 0, (New-Object System.Drawing.Size($b.Width, $b.Height)))
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 700
Start-Process -FilePath $SetupExe | Out-Null

$ui = $null
$deadline = (Get-Date).AddSeconds(60)
while ((Get-Date) -lt $deadline) {
    $ui = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($ui) { break }
    Start-Sleep -Milliseconds 100
}
if (-not $ui) { Write-Output '!! no window'; exit 1 }
Start-Sleep -Milliseconds 800

$h = $ui.MainWindowHandle
$rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($h)
$cond = [System.Windows.Automation.PropertyCondition]::new(
    [System.Windows.Automation.AutomationElement]::NameProperty, '安装')
$btn = $rootEl.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
if (-not $btn) { Write-Output '!! no button'; exit 1 }
$br = $btn.Current.BoundingRectangle
$cx = [int]($br.Left + $br.Width / 2)
$cy = [int]($br.Top + $br.Height / 2)
Write-Output ("button at {0},{1}" -f $cx, $cy)
[MS]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 260
[MS]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 90
[MS]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
Write-Output 'clicked install'

for ($i = 1; $i -le 14; $i++) {
    Start-Sleep -Milliseconds 700
    $alive = -not $ui.HasExited
    $title = ''
    $handle = 0
    if ($alive) {
        try { $ui.Refresh(); $title = $ui.MainWindowTitle; $handle = $ui.MainWindowHandle } catch { }
    }
    $names = ''
    if ($alive -and $handle -ne 0) {
        try {
            $r2 = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
            $all = $r2.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            $names = ($all | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | '
        } catch { }
    }
    Write-Output ("{0,2}  alive={1,-5} hwnd={2,-10} title=[{3}]" -f $i, $alive, $handle, $title)
    if ($i -in 2, 6, 14) {
        Shot (Join-Path $OutDir ("f{0:d2}.png" -f $i))
        if ($names) { Write-Output ('    elements: ' + $names.Substring(0, [Math]::Min(220, $names.Length))) }
    }
}
