param([string]$Label = 'animation', [switch]$SetupCompletion)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..\..')).Path
$dotnet = Join-Path $root 'tools\dotnet\dotnet.exe'
$base = Join-Path $root 'obj\stack-probe\'
$payload = Join-Path $root 'build\stack-probe\payload\'
$normal = Join-Path $root 'bin\x64\Release\net8.0-windows10.0.19041.0\win-x64'
$buildArgs = @('build', (Join-Path $root 'FolderMarker.csproj'), '-c', 'Release', '-p:Platform=x64',
    "-p:CustomAfterMicrosoftCommonTargets=$PSScriptRoot\WinUIProbe.targets",
    '-p:StartupObject=FolderMarker.WinUI3.StackProbeProgram',
    "-p:BaseIntermediateOutputPath=$base", "-p:MSBuildProjectExtensionsPath=$base",
    "-p:OutputPath=$payload", '-p:AppendTargetFrameworkToOutputPath=false',
    '-p:AppendRuntimeIdentifierToOutputPath=false', '-p:NuGetAudit=false', '-v:minimal')
# Standalone SDK lacks VS PRI tasks; full build still generates XAML first.
& $dotnet @buildArgs 2>&1 | Out-Null
& $dotnet @buildArgs '-t:Compile'
if ($LASTEXITCODE -ne 0) { throw 'Probe compile failed' }
# Reuse the normal resource index only when every XBF is byte-identical.
$xbf = @('App.xbf', 'MainWindow.xbf', 'ui\SetupWindow.xbf') + @(Get-ChildItem -LiteralPath (Join-Path $normal 'ui\Pages') -Filter '*.xbf' -File |
    ForEach-Object { 'ui\Pages\' + $_.Name })
foreach ($file in $xbf) {
    if ((Get-FileHash -LiteralPath (Join-Path $payload $file)).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $normal $file)).Hash) { throw "XBF differs; rebuild normal output first: $file" }
}
Copy-Item -LiteralPath (Join-Path $normal 'resources.pri') -Destination (Join-Path $payload 'resources.pri') -Force
if ($Label -notmatch '^[a-zA-Z0-9-]+$') { throw 'Label may only contain letters, digits and hyphens' }
$shotRoot = Join-Path $root ('verify_shots\stack-' + $Label + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$settings = Join-Path $env:LOCALAPPDATA 'FolderMarker\settings.txt'
$before = if (Test-Path -LiteralPath $settings) { (Get-FileHash -LiteralPath $settings).Hash } else { $null }
$cases = if ($SetupCompletion) { @('checked', 'unchecked', 'failed', 'launch-failed') } else { @('normal') }
foreach ($case in $cases) {
$shots = if ($SetupCompletion) { Join-Path $shotRoot $case } else { $shotRoot }
$probeArgs = '"' + $shots + '"'
if ($SetupCompletion) { $probeArgs += ' --setup-completion=' + $case }
$run = Start-Process -FilePath (Join-Path $payload 'FolderMarker.exe') -ArgumentList $probeArgs `
    -WorkingDirectory $payload -WindowStyle Hidden -PassThru
if (-not $run.WaitForExit(25000)) { throw "Probe still running: $($run.Id)" }
$after = if (Test-Path -LiteralPath $settings) { (Get-FileHash -LiteralPath $settings).Hash } else { $null }
"OUTPUT: $shots"
"SETTINGS UNCHANGED: $($before -eq $after)"
Get-Content -LiteralPath (Join-Path $shots 'checks.txt')
Get-Content -LiteralPath (Join-Path $shots 'result.txt')
if ($before -ne $after) { throw 'Settings changed during probe' }
if ($run.ExitCode -ne 0) { throw "Probe failed: $($run.ExitCode)" }
}
