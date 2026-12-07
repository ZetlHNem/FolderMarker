# FolderMarker 3.0 one-click build.
# 1) WinUI 3 app (in-process engine) -> bin\x64\Release\net8.0-windows10.0.19041.0
# 2) copy runtime assets + exe stub for MSIX
# 3) native shell extension + signed sparse MSIX
# 4) Inno Setup installer -> dist\FolderMarker-setup-v3.0.0.exe
param([switch]$SkipInstaller, [switch]$SkipClean)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Output "=== [1/4] Build WinUI 3 app ==="
if ($SkipClean) {
    & (Join-Path $root "tools\build.ps1")
} else {
    & (Join-Path $root "tools\build.ps1") -Clean
}
if ($LASTEXITCODE -ne 0) { throw "app build failed" }

$out = Join-Path $root "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"
$exe = Join-Path $out "FolderMarker.exe"
if (-not (Test-Path $exe)) { throw "exe missing: $exe" }

Write-Output "=== [2/4] Copy runtime assets + trim locales ==="
$iconsDst = Join-Path $out "icons"
New-Item -ItemType Directory -Force -Path $iconsDst | Out-Null
Copy-Item (Join-Path $root "icons\*.ico") $iconsDst -Force

# WinUI 3 会带 80+ 个语言目录（每个只有 2 个 .mui，约 16KB），
# 全铺在安装根目录很乱。中文用户只需 zh-CN + zh-TW + en-US 后备，其余删掉。
# 语言目录名有三段式的（az-Latn-AZ / sr-Cyrl-BA / ca-Es-VALENCIA），
# 只写 xx-XX 一条正则会漏掉它们 —— 上一版就漏了 8 个。
$keepLocales = @('zh-CN', 'zh-TW', 'en-US', 'en-us')
$extraLocales = @(Get-ChildItem -LiteralPath $out -Directory | Where-Object {
    ($_.Name -match '^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8}){1,2}$') -and ($keepLocales -notcontains $_.Name)
})
foreach ($d in $extraLocales) {
    if (-not $d.FullName.StartsWith([IO.Path]::GetFullPath($out) + '\', [StringComparison]::OrdinalIgnoreCase) -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected locale cleanup target' }
    Remove-Item -LiteralPath $d.FullName -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Output ("  多余语言目录: 清理 " + $extraLocales.Count + " 个")

# 清掉调试/运行残留：pdb 调试符号、崩溃转储器、测试跑出来的日志。
# 这些东西占了根目录又没用，装到用户机器上只会显得乱。
foreach ($junk in @('*.pdb', 'createdump.exe', '*.log')) {
    $files = @(Get-ChildItem -LiteralPath $out -Filter $junk -File -ErrorAction SilentlyContinue)
    foreach ($f in $files) {
        Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue
    }
}

$buildDir = Join-Path $root "build"
New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
Copy-Item $exe (Join-Path $buildDir "FolderMarker.exe") -Force

Write-Output "=== [3/4] Build shell extension + signed MSIX ==="
& (Join-Path $root "tools\build-shell.ps1")
if ($LASTEXITCODE -ne 0) { throw "shell build failed" }
if (-not (Test-Path (Join-Path $root "dist\FolderMarkerShell.msix"))) { throw "MSIX build failed" }

if ($SkipInstaller) {
    Write-Output ("DONE (no installer): " + $exe)
    exit 0
}

Write-Output "=== [4/4] Build installer ==="
$iscc = Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 7\ISCC.exe"
if (-not (Test-Path $iscc)) { $iscc = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" }
if (-not (Test-Path $iscc)) { $iscc = "C:\Program Files\Inno Setup 7\ISCC.exe" }
if (-not (Test-Path $iscc)) { $iscc = "C:\Program Files (x86)\Inno Setup 7\ISCC.exe" }
if (-not (Test-Path $iscc)) { throw "Inno Setup not found" }
Write-Output ("ISCC: " + $iscc)
& $iscc (Join-Path $root "FolderMarker.iss")
if ($LASTEXITCODE -ne 0) { throw "installer build failed" }

# 装完用户会看到的目录结构：程序根目录只应该剩运行时 + exe，
# 语言目录 ≤ 3 个，resources / icons / Assets / ui 各就各位。
Write-Output "=== 安装目录预览 ==="
$rootFiles = @(Get-ChildItem -LiteralPath $out -File)
$dirs = @(Get-ChildItem -LiteralPath $out -Directory)
Write-Output ("  根目录文件: " + $rootFiles.Count + " 个")
Write-Output ("  子目录: " + (($dirs | ForEach-Object { $_.Name }) -join ', '))
$locales = @($dirs | Where-Object { $_.Name -match '^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8}){1,2}$' })
Write-Output ("  语言目录: " + $locales.Count + " 个（" + (($locales | ForEach-Object { $_.Name }) -join ', ') + "）")

Write-Output "DONE"
