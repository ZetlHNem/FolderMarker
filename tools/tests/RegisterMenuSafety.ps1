param([switch]$CheckInstalledBinding)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$source = Join-Path $root 'tools\RegisterMenu.ps1'
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($source, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count) { throw $parseErrors[0] }
$functions = @($ast.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.FunctionDefinitionAst] })
$definitions = ($functions | ForEach-Object { $_.Extent.Text }) -join [Environment]::NewLine
$main = ($ast.EndBlock.Statements | Where-Object { $_ -isnot [System.Management.Automation.Language.FunctionDefinitionAst] } |
    ForEach-Object { $_.Extent.Text }) -join [Environment]::NewLine
$testDir = Join-Path $root ('build\register-menu-tests-' + [guid]::NewGuid().ToString('N'))
$first = Join-Path $testDir '原目录 [A]'
$second = Join-Path $testDir 'new directory B'
New-Item -ItemType Directory -Path $first, $second -Force | Out-Null
$script:passed = 0

function Check([bool]$condition, [string]$message) {
    if (-not $condition) { throw $message }
}
function Test-Case([string]$name, [scriptblock]$action) {
    & $action
    $script:passed++
    Write-Output ('PASS ' + $name)
}
function New-Fixture {
    return @{
        Package = [pscustomobject]@{
            PackageFullName = 'FolderMarkerShell_1.0.0.40_x64__test'
            Version = '1.0.0.40'; Status = 'Ok'
            InstallLocation = 'C:\Program Files\WindowsApps\intentionally-different'
        }
        Want = [version]'1.0.0.40'; AppDir = $first; External = $first
        MsixPath = $source; ReadError = ''; AllowUnsignedFailure = $false
        SignedFailure = $false; Uninstall = $false
    }
}
function Invoke-IsolatedRegistration($fixture) {
    # Run the actual production flow in a separate runspace. All registration,
    # package discovery and log writes are intercepted before executing it.
    $runner = [powershell]::Create()
    try {
        $setup = {
            param($definitions, $main, $fixture)
            . ([scriptblock]::Create($definitions))
            $script:Removes = 0
            $script:Queries = 0
            $script:Adds = New-Object 'System.Collections.Generic.List[bool]'
            $script:Messages = New-Object 'System.Collections.Generic.List[string]'
            function Get-AppxPackage { param($Name) return $fixture.Package }
            function Get-MsixVersion { param($path) return $fixture.Want }
            function Get-PackageExternalPath {
                param($PackageFullName)
                $script:Queries++
                if ($fixture.ReadError) { throw $fixture.ReadError }
                return $fixture.External
            }
            function Log($msg) { $script:Messages.Add([string]$msg) }
            function Remove-AppxPackage {
                [CmdletBinding()]
                param([Parameter(ValueFromPipeline = $true)]$Package)
                process { $script:Removes++ }
            }
            function Add-AppxPackage {
                [CmdletBinding()]
                param($Path, $ExternalLocation, [switch]$AllowUnsigned)
                $script:Adds.Add([bool]$AllowUnsigned)
                if ($AllowUnsigned -and $fixture.AllowUnsignedFailure) { throw 'mock unsigned failure' }
                if (-not $AllowUnsigned -and $fixture.SignedFailure) { throw 'mock signed failure' }
            }
            $MsixPath = $fixture.MsixPath
            $AppDir = $fixture.AppDir
            $Uninstall = $fixture.Uninstall
            & ([scriptblock]::Create($main))
        }
        $runner.AddScript($setup.ToString()).AddArgument($definitions).AddArgument($main).AddArgument($fixture) | Out-Null
        $null = $runner.Invoke()
        if ($runner.HadErrors) { throw ($runner.Streams.Error | Out-String) }
        return [pscustomobject]@{
            Removes = $runner.Runspace.SessionStateProxy.GetVariable('Removes')
            Queries = $runner.Runspace.SessionStateProxy.GetVariable('Queries')
            Adds = @($runner.Runspace.SessionStateProxy.GetVariable('Adds'))
            Messages = @($runner.Runspace.SessionStateProxy.GetVariable('Messages'))
        }
    } finally { $runner.Dispose() }
}

try {
    Test-Case 'same version and external directory skip every registration call' {
        $r = Invoke-IsolatedRegistration (New-Fixture)
        Check ($r.Queries -eq 1 -and $r.Removes -eq 0 -and $r.Adds.Count -eq 0) 'did not skip'
        Check (($r.Messages -join '') -match '跳过') 'missing skip reason'
    }
    Test-Case 'case and trailing slash do not trigger registration' {
        $f = New-Fixture; $f.External = $first.ToUpperInvariant() + '\'
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 0 -and $r.Adds.Count -eq 0) 'path normalization failed'
    }
    Test-Case 'moved external directory registers the new location' {
        $f = New-Fixture; $f.External = $second
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 1 -and $r.Adds.Count -eq 1) 'move did not register'
        Check (($r.Messages -join '') -match '外部目录变化') 'wrong move reason'
    }
    Test-Case 'changed version registers without depending on path discovery' {
        $f = New-Fixture; $f.Want = [version]'1.0.0.41'; $f.ReadError = 'must not query'
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Queries -eq 0 -and $r.Removes -eq 1 -and $r.Adds.Count -eq 1) 'version update failed'
        Check (($r.Messages -join '') -match '版本变化') 'wrong version reason'
    }
    Test-Case 'missing package registers without trying to uninstall' {
        $f = New-Fixture; $f.Package = $null
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 0 -and $r.Adds.Count -eq 1) 'fresh registration failed'
    }
    Test-Case 'unhealthy package is repaired even when version matches' {
        $f = New-Fixture; $f.Package.Status = 'Modified'
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Queries -eq 0 -and $r.Removes -eq 1 -and $r.Adds.Count -eq 1) 'repair failed'
        Check (($r.Messages -join '') -match '状态异常') 'wrong repair reason'
    }
    Test-Case 'path API failure is logged and conservatively re-registers' {
        $f = New-Fixture; $f.ReadError = 'mock API unavailable'
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 1 -and $r.Adds.Count -eq 1) 'fallback failed'
        Check (($r.Messages -join '') -match '外部目录读取失败:.*mock API unavailable') 'lost API error'
    }
    Test-Case 'empty external directory cannot be mistaken for current directory' {
        $f = New-Fixture; $f.External = ''
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 1 -and $r.Adds.Count -eq 1) 'empty path skipped'
    }
    Test-Case 'missing external directory triggers repair' {
        $f = New-Fixture; $f.External = Join-Path $testDir 'missing'
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 1 -and $r.Adds.Count -eq 1) 'missing path skipped'
    }
    Test-Case 'failed unsigned registration retains signed fallback' {
        $f = New-Fixture; $f.External = $second; $f.AllowUnsignedFailure = $true
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Adds.Count -eq 2 -and $r.Adds[0] -and -not $r.Adds[1]) 'signed fallback failed'
    }
    Test-Case 'both registration failures retain actionable logs' {
        $f = New-Fixture; $f.External = $second; $f.AllowUnsignedFailure = $true; $f.SignedFailure = $true
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Adds.Count -eq 2 -and ($r.Messages -join '') -match 'mock signed failure') 'failure was hidden'
    }
    Test-Case 'uninstall never queries external directory or adds a package' {
        $f = New-Fixture; $f.Uninstall = $true
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Queries -eq 0 -and $r.Removes -eq 1 -and $r.Adds.Count -eq 0) 'uninstall regressed'
    }
    Test-Case 'missing MSIX leaves the current registration untouched' {
        $f = New-Fixture; $f.MsixPath = Join-Path $testDir 'missing.msix'
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 0 -and $r.Adds.Count -eq 0) 'missing payload changed registration'
    }
    Test-Case 'missing manifest version leaves the current registration untouched' {
        $f = New-Fixture; $f.Want = $null
        $r = Invoke-IsolatedRegistration $f
        Check ($r.Removes -eq 0 -and $r.Adds.Count -eq 0) 'invalid payload changed registration'
        Check (($r.Messages -join '') -match '缺少有效的包版本') 'missing manifest error'
    }
    if ($CheckInstalledBinding) {
        . ([scriptblock]::Create($definitions))
        Test-Case 'real Windows API reads installed binding and recommends skip (read-only)' {
            $pkg = Get-AppxPackage -Name FolderMarkerShell
            Check ($null -ne $pkg) 'no installed package available'
            $target = Join-Path $env:LOCALAPPDATA 'Programs\FolderMarker'
            $external = Get-PackageExternalPath $pkg.PackageFullName
            Check ($external.TrimEnd('\') -ieq $target.TrimEnd('\')) 'unexpected actual binding'
            $r = Get-MenuRegistrationDecision $pkg ([version]$pkg.Version) $target
            Check (-not $r.NeedsRegistration) $r.Reason
        }
    }
    Write-Output ('RESULT: ' + $script:passed + ' passed; no real registration or log writes')
} finally {
    $resolved = (Resolve-Path -LiteralPath $testDir).Path
    $allowed = (Resolve-Path -LiteralPath (Join-Path $root 'build')).Path + '\register-menu-tests-'
    if (-not $resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe cleanup path' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
