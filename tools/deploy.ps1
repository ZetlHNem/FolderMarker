# 把构建产物整份同步到运行目录。
#
# 为什么要整份拷：WinUI 3 的界面不是编进 dll 的，而是 bin 下的
# ui\*.xbf / ui\Pages\*.xbf 散文件 + resources.pri。只换 exe/dll 会出现
# 「新代码配旧界面」——典型症状是打开某一页立刻退出，事件日志里是
# InvalidCastException: Unable to cast IInspectable to ComboBox
# （XAML 连接 ID 和生成的 Connect 对不上）。
#
# 用法：先 tools\build.ps1，再 powershell -File tools\deploy.ps1
param([switch]$KeepTray)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $root "bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"
$app = Join-Path $env:LOCALAPPDATA "Programs\FolderMarker"

if (-not (Test-Path (Join-Path $bin "FolderMarker.exe"))) { throw "先跑 tools\build.ps1" }
if (-not (Test-Path $app)) { throw "运行目录不存在：$app" }

Get-Process FolderMarker -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

# 整份同步（不删运行目录里 bin 没有的东西，比如 FolderMarkerShell.msix）
Copy-Item (Join-Path $bin '*') $app -Recurse -Force -Exclude '*.pdb'

Write-Output "已同步到 $app"
foreach ($f in @("FolderMarker.exe", "FolderMarker.dll", "resources.pri")) {
    $i = Get-Item (Join-Path $app $f) -ErrorAction SilentlyContinue
    if ($i) { Write-Output ("  {0,-20} {1}" -f $f, $i.LastWriteTime.ToString("HH:mm:ss")) }
}
$p = Join-Path $app "ui\Pages\SettingsPage.xbf"
if (Test-Path $p) { Write-Output ("  SettingsPage.xbf     " + (Get-Item $p).LastWriteTime.ToString("HH:mm:ss")) }

if (-not $KeepTray) {
    Write-Output "托盘未自动拉起：从开始菜单打开一次「文件夹标记」即可（会同时拉起托盘）。"
}
