# Compatibility entry point. Builds a fresh signed sparse package only.
# No installed-file fallback, registration, Explorer restart or certificate import.
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'tools\build-shell.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Shell package build failed' }
