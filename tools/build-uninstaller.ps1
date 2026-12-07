param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root 'bin\x64\Release\net8.0-windows10.0.19041.0\win-x64'
}
$zig = Join-Path $root 'tools\zig\zig.exe'
$rc = Join-Path $root 'tools\sdktools\bin\10.0.22621.0\x64\rc.exe'
foreach ($inputFile in @($zig, $rc)) {
    if (-not (Test-Path -LiteralPath $inputFile)) { throw "Missing build tool: $inputFile" }
}
$stage = Join-Path $root ('build\uninstaller-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$resource = Join-Path $stage 'uninstaller.res'
$exe = Join-Path $stage 'Uninstall.exe'
Push-Location $root
try {
    & $rc /nologo /c65001 /fo $resource 'src\uninstaller\uninstaller.rc'
    if ($LASTEXITCODE -ne 0) { throw 'Uninstaller resource compilation failed' }
    & $zig cc -Os -s '-Wl,--subsystem,windows' 'src\uninstaller\main.c' $resource -o $exe -luser32 -lshell32 -lkernel32
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $exe)) { throw 'Uninstaller compilation failed' }
    Copy-Item -LiteralPath $exe -Destination (Join-Path $OutputDirectory 'Uninstall.exe') -Force
    Write-Output "DONE: $(Join-Path $OutputDirectory 'Uninstall.exe')"
} finally { Pop-Location }
