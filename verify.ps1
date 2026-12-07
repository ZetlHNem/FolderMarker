# FolderMarker 3.0 local verification (run on your own machine, no sandbox).
#   powershell -ExecutionPolicy Bypass -File verify.ps1
#   powershell -ExecutionPolicy Bypass -File verify.ps1 -Shots    # also capture all 6 pages
param([switch]$Shots, [int]$Wait = 6)

$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $root "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"
$exe = Join-Path $out "FolderMarker.exe"
$shoot = Join-Path $root "tools\shoot_winui.ps1"

if (-not (Test-Path $exe)) { throw "exe not found, run tools\build.ps1 first: $exe" }

Write-Output "=== 1) Self-test ==="
& $exe selftest 2>&1
Write-Output ("selftest exit code: " + $LASTEXITCODE)

Write-Output "=== 2) Independence check ==="
$oldExe = Join-Path $env:LOCALAPPDATA "FolderMarker\FolderMarker.exe"
Write-Output ("legacy engine exe present: " + (Test-Path $oldExe) + " (3.0 works regardless)")

Write-Output "=== 3) Version ==="
$v = (Get-Item $exe).VersionInfo
Write-Output ("exe FileVersion: " + $v.FileVersion)

if ($Shots) {
    Write-Output "=== 4) Capture 6 pages ==="
    $shotDir = Join-Path $root "verify_shots"
    New-Item -ItemType Directory -Force -Path $shotDir | Out-Null
    $pages = @("marks", "daemon", "roots", "log", "settings", "about")
    foreach ($p in $pages) {
        $png = Join-Path $shotDir ("3.0-" + $p + ".png")
        Write-Output ("  -> " + $p)
        & $shoot -Exe $exe -Out $png -Wait $Wait -AppArgs "--page=$p" 2>&1 | Out-Null
        if (Test-Path $png) {
            Write-Output ("     OK " + [math]::Round((Get-Item $png).Length/1KB,1) + " KB")
        } else {
            Write-Output "     FAILED"
        }
    }
    Write-Output ("shots dir: " + $shotDir)
}
