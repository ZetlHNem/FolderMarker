# Clean timing: from double-click to WinUI setup window, no screenshot / no window enumeration.
$setup = 'C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker\dist\FolderMarker-setup-v3.0.0.exe'
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Get-ChildItem -LiteralPath $env:TEMP -Directory -Filter 'is-*.tmp' -ErrorAction SilentlyContinue |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 700

$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $setup -PassThru
$deadline = (Get-Date).AddSeconds(40)
$seen = $null
while ((Get-Date) -lt $deadline) {
    $seen = Get-Process -Name FolderMarker -ErrorAction SilentlyContinue |
            Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if ($seen) { break }
    Start-Sleep -Milliseconds 20
}
$sw.Stop()
Write-Output ("cold-ish total to WinUI window: " + $sw.ElapsedMilliseconds + "ms")
if ($seen) { $seen.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 3
Get-Process -Name FolderMarker* -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
