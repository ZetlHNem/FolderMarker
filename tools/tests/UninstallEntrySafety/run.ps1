$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..\..')).Path
$stage = Join-Path $root ('build\uninstall-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
& (Join-Path $root 'tools\build-uninstaller.ps1') -OutputDirectory $stage
$peer = Join-Path $stage 'peer.exe'
& (Join-Path $root 'tools\zig\zig.exe') cc -Os -s '-Wl,--subsystem,windows' (Join-Path $PSScriptRoot 'peer.c') -o $peer -lkernel32
if ($LASTEXITCODE -ne 0) { throw 'Fake uninstall component build failed' }
& (Join-Path $root 'tools\dotnet\dotnet.exe') run --project (Join-Path $PSScriptRoot 'UninstallEntrySafety.csproj') -c Release -- (Join-Path $stage 'Uninstall.exe') $peer
if ($LASTEXITCODE -ne 0) { throw 'Uninstall entry checks failed' }
