param([switch]$Verify)

# Sync bin -> running dir. Must kill EVERY FolderMarker process (tray keeps the dll loaded,
# a failed copy silently leaves new .xbf next to an old .dll = InvalidCastException on navigate).
# ASCII only.

$ErrorActionPreference = "Stop"
$root = "C:\Users\EDY\WorkBuddy\2026-11-06-14-47-56\FolderMarker"
$bin  = Join-Path $root "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"
$app  = Join-Path $env:LOCALAPPDATA "Programs\FolderMarker"

if (-not (Test-Path (Join-Path $bin "FolderMarker.exe"))) { throw "bin not built" }

for ($i = 0; $i -lt 20; $i++) {
    $p = Get-Process FolderMarker -ErrorAction SilentlyContinue
    if (-not $p) { break }
    $p | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 250
}
$left = Get-Process FolderMarker -ErrorAction SilentlyContinue
if ($left) { throw ("still running: " + ($left.Id -join ",")) }

# Logs are runtime state; keep installed records while replacing the payload.
Copy-Item (Join-Path $bin '*') $app -Recurse -Force -Exclude '*.pdb', '*.log' -ErrorAction Stop

$pairs = @("FolderMarker.exe", "FolderMarker.dll", "resources.pri",
           "ui\Pages\AboutPage.xbf", "ui\Pages\LogPage.xbf", "ui\Pages\MarksPage.xbf",
           "ui\Pages\GeneralPage.xbf")
foreach ($f in $pairs) {
    $b = Get-Item (Join-Path $bin $f) -ErrorAction SilentlyContinue
    $a = Get-Item (Join-Path $app $f) -ErrorAction SilentlyContinue
    if (-not $b -or -not $a) { Write-Output ("MISSING " + $f); continue }
    $ok = ($b.Length -eq $a.Length) -and ($b.LastWriteTime -eq $a.LastWriteTime)
    Write-Output ("{0,-26} {1}  {2} -> {3}" -f $f, ($(if ($ok) { "OK  " } else { "DIFF" })),
        $b.LastWriteTime.ToString("HH:mm:ss"), $a.LastWriteTime.ToString("HH:mm:ss"))
}
