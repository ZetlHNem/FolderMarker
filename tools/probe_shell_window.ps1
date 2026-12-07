# Take timed full-screen shots right after launching the installer shell.
param(
    [string]$SetupExe = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe',
    [string]$OutDir = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\verify_shots\shellwin'
)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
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
Get-ChildItem -LiteralPath $env:TEMP -Directory -Filter 'is-*.tmp' -ErrorAction SilentlyContinue |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 800

$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $SetupExe -PassThru
Shot (Join-Path $OutDir 't1.png'); Write-Output ("shot1 " + $sw.ElapsedMilliseconds)
Start-Sleep -Milliseconds 250
Shot (Join-Path $OutDir 't2.png'); Write-Output ("shot2 " + $sw.ElapsedMilliseconds)
Start-Sleep -Milliseconds 400
Shot (Join-Path $OutDir 't3.png'); Write-Output ("shot3 " + $sw.ElapsedMilliseconds)
Start-Sleep -Milliseconds 700
Shot (Join-Path $OutDir 't4.png'); Write-Output ("shot4 " + $sw.ElapsedMilliseconds)

# wait for the WinUI window, then leave things clean
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Date) -lt $deadline) {
    $ui = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($ui) { break }
    Start-Sleep -Milliseconds 50
}
Write-Output ("winui at " + $sw.ElapsedMilliseconds + "ms")
if ($ui) { $ui.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 3
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
