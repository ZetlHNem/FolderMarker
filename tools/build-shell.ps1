# Strict build-only path: fresh native DLL + sparse package, no registration,
# Explorer restart, certificate creation/import, installed-file fallback or cleanup.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$zig = Join-Path $root 'tools\zig\zig.exe'
$sdk = Join-Path $root 'tools\sdktools\bin\10.0.22621.0\x64'
$payload = Join-Path $root 'bin\x64\Release\net8.0-windows10.0.19041.0\win-x64'
$pfx = Join-Path $root 'build\FolderMarker.pfx'
$makepri = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.windows.sdk.buildtools') -Recurse -Filter makepri.exe |
    Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1 -ExpandProperty FullName
foreach ($required in @($zig, "$sdk\mt.exe", "$sdk\makeappx.exe", "$sdk\signtool.exe", $pfx, "$payload\FolderMarker.exe", $makepri)) {
    if (-not $required -or -not (Test-Path -LiteralPath $required)) { throw "Missing existing build input: $required" }
}
$stage = Join-Path $root ('build\shell-stage-' + [guid]::NewGuid().ToString('N'))
$package = Join-Path $stage 'package'
New-Item -ItemType Directory -Path $package -Force | Out-Null
$native = Join-Path $stage 'FolderMarker.Shell.dll'
& $zig cc -shared -O2 -o $native "$root\src\shell\shell_native.c" "$root\src\shell\property_page.c" "$root\src\shell\folder_note_store.c" -lole32 -lshlwapi -luser32 -lkernel32 -lcomctl32 -lgdi32
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $native)) { throw 'Fresh native compilation failed; no fallback allowed' }
& "$sdk\mt.exe" -nologo -manifest "$root\src\shell\shell.manifest" "-outputresource:$native;#2"
if ($LASTEXITCODE -ne 0) { throw 'Native manifest embedding failed' }
Copy-Item -LiteralPath "$root\packaging\AppxManifest.xml" -Destination $package
Copy-Item -LiteralPath "$root\packaging\Assets" -Destination $package -Recurse
Copy-Item -LiteralPath "$payload\FolderMarker.exe" -Destination $package
$config = Join-Path $stage 'priconfig.xml'
& $makepri createconfig /cf $config /dq zh-CN /pv 10.0.0 /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'PRI config failed' }
& $makepri new /pr $package /cf $config /of "$package\resources.pri" /in FolderMarkerShell /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Package PRI generation failed' }
$msix = Join-Path $stage 'FolderMarkerShell.msix'
& "$sdk\makeappx.exe" pack /d $package /p $msix /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Sparse packaging failed' }
# Reuse the project's existing signing key only. This does not install its cert.
& "$sdk\signtool.exe" sign /fd SHA256 /a /f $pfx /p fm $msix
if ($LASTEXITCODE -ne 0) { throw 'Package signing failed' }
New-Item -ItemType Directory -Path "$root\dist" -Force | Out-Null
Copy-Item -LiteralPath $native -Destination "$root\build\FolderMarker.Shell.dll" -Force
Copy-Item -LiteralPath $msix -Destination "$root\dist\FolderMarkerShell.msix" -Force
Copy-Item -LiteralPath $native, $msix -Destination $payload -Force
[xml]$manifest = Get-Content -LiteralPath "$package\AppxManifest.xml" -Encoding UTF8
"DONE: shell package $($manifest.Package.Identity.Version)"
"DLL: $native"
"MSIX: $msix"
'Build only; no installed files or registration changed.'
