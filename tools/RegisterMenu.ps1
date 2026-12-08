# FolderMarker 新版右键菜单注册脚本（随安装包分发，由安装器 -File 调用）
# 用法：
#   RegisterMenu.ps1 -MsixPath <msix> -AppDir <安装目录>        # 注册/保活
#   RegisterMenu.ps1 -Uninstall -AppDir <安装目录>              # 卸载
# 退出码：0 = 成功（或已是最新），2 = 失败（详见日志）
param(
    [string]$MsixPath,
    [string]$AppDir = "$env:LOCALAPPDATA\FolderMarker",
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'
$log = Join-Path $AppDir 'register_menu.log'

function Log($msg) {
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '  ' + $msg
    try { Add-Content -LiteralPath $log -Value $line -Encoding UTF8 } catch { }
    Write-Output $msg
}

function Get-MsixVersion($path) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        $entry = $zip.Entries | Where-Object { $_.FullName -eq 'AppxManifest.xml' } | Select-Object -First 1
        if (-not $entry) { return $null }
        $sr = New-Object System.IO.StreamReader($entry.Open())
        $xml = [xml]$sr.ReadToEnd()
        $sr.Close()
        return [version]$xml.Package.Identity.Version
    } finally { $zip.Dispose() }
}

function Get-PackageExternalPath([string]$PackageFullName) {
    if (-not ('FolderMarker.MenuPackagePaths' -as [type])) {
        # Win32Exception lives in System.dll; PowerShell 5.1 的 Add-Type 默认不引用它，
        # 不显式引用会编译失败，导致每次安装都走进「保守重新注册」分支。
        Add-Type -ReferencedAssemblies 'System.dll' -TypeDefinition @"
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
namespace FolderMarker {
    public static class MenuPackagePaths {
        // PackagePathType_EffectiveExternal = 5 (Windows 10 2004+).
        [DllImport("kernelbase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagePathByFullName2(
            string packageFullName, int pathType, ref uint pathLength, StringBuilder path);
        public static string GetExternalPath(string packageFullName) {
            uint length = 0;
            int code = GetPackagePathByFullName2(packageFullName, 5, ref length, null);
            if (code != 122) throw new Win32Exception(code, "Cannot query external package path");
            if (length < 2 || length > 32768) throw new InvalidOperationException("Invalid external path length");
            var path = new StringBuilder((int)length);
            code = GetPackagePathByFullName2(packageFullName, 5, ref length, path);
            if (code != 0) throw new Win32Exception(code);
            if (path.Length == 0) throw new InvalidOperationException("Empty external package path");
            return path.ToString();
        }
    }
}
"@
    }
    return [FolderMarker.MenuPackagePaths]::GetExternalPath($PackageFullName)
}

function Get-MenuRegistrationDecision($Package, [version]$WantVersion, [string]$AppDir) {
    if (-not $Package) {
        return [pscustomobject]@{ NeedsRegistration = $true; Reason = '未安装菜单扩展包，执行注册' }
    }
    if ([string]$Package.Status -ne 'Ok') {
        return [pscustomobject]@{ NeedsRegistration = $true; Reason = ('扩展包状态异常: ' + $Package.Status + '，执行修复注册') }
    }
    if ([version]$Package.Version -ne $WantVersion) {
        return [pscustomobject]@{ NeedsRegistration = $true; Reason = ('扩展包版本变化: ' + $Package.Version + ' -> ' + $WantVersion + '，更新注册') }
    }
    try {
        $external = Get-PackageExternalPath $Package.PackageFullName
        if ([string]::IsNullOrWhiteSpace($external)) { throw '包接口返回了空外部目录' }
        if (-not (Test-Path -LiteralPath $external -PathType Container)) { throw ('外部目录不存在: ' + $external) }
        if (-not (Test-Path -LiteralPath $AppDir -PathType Container)) { throw ('目标目录不存在: ' + $AppDir) }
        $actual = (Resolve-Path -LiteralPath $external -ErrorAction Stop).ProviderPath.TrimEnd('\')
        $target = (Resolve-Path -LiteralPath $AppDir -ErrorAction Stop).ProviderPath.TrimEnd('\')
        if ($actual -ieq $target) {
            return [pscustomobject]@{ NeedsRegistration = $false; Reason = '已注册且版本、外部目录、包状态一致，跳过（外部 DLL 已随安装替换）' }
        }
        return [pscustomobject]@{ NeedsRegistration = $true; Reason = ('外部目录变化: ' + $actual + ' -> ' + $target + '，重新注册') }
    } catch {
        return [pscustomobject]@{ NeedsRegistration = $true; Reason = ('外部目录读取失败: ' + $_.Exception.Message + '，保守执行重新注册') }
    }
}

try {
    $pkg = Get-AppxPackage -Name FolderMarkerShell

    if ($Uninstall) {
        if ($pkg) {
            $pkg | Remove-AppxPackage
            Log '已卸载菜单扩展包'
        } else {
            Log '未安装菜单扩展包，无需卸载'
        }
        exit 0
    }

    if (-not (Test-Path -LiteralPath $MsixPath)) { Log ('找不到 msix: ' + $MsixPath); exit 2 }

    $want = Get-MsixVersion $MsixPath
    if (-not $want) { throw 'MSIX 缺少有效的包版本，未修改现有注册' }
    Log ('目标版本: ' + $want + ' / 当前: ' + $(if ($pkg) { $pkg.Version } else { '无' }))

    # InstallLocation 是 WindowsApps 中的包目录，不是 sparse 包绑定的外部目录。
    $decision = Get-MenuRegistrationDecision $pkg $want $AppDir
    Log $decision.Reason
    if (-not $decision.NeedsRegistration) { exit 0 }

    if ($pkg) {
        try { $pkg | Remove-AppxPackage; Log '已卸载旧版本包' }
        catch { Log ('卸载旧包失败（继续尝试安装）: ' + $_.Exception.Message) }
    }

    $added = $false
    $needMachineTrust = $false
    try {
        Add-AppxPackage -Path $MsixPath -ExternalLocation $AppDir -AllowUnsigned -ErrorAction Stop
        $added = $true
        Log 'AllowUnsigned 注册成功'
    } catch {
        Log ('AllowUnsigned 失败: ' + $_.Exception.Message)
        try {
            Add-AppxPackage -Path $MsixPath -ExternalLocation $AppDir -ErrorAction Stop
            $added = $true
            Log '签名注册成功（证书已受信任）'
        } catch {
            $msg = $_.Exception.Message
            Log ('签名注册失败: ' + $msg)
            # 0x800B0109：签名根证书不受信任。AppX 部署服务跑在 SYSTEM 上下文，
            # 不查 CurrentUser 证书存储，必须导入 LocalMachine\TrustedPeople。
            if ($msg -match '0x800B0109') { $needMachineTrust = $true }
        }
    }

    if ($added) { exit 0 }
    # 退出码 3 = 需要把证书导入 LocalMachine（安装器据此 UAC 抬权后重试）
    if ($needMachineTrust) { Log '需要 LocalMachine 证书信任（0x800B0109）'; exit 3 }
    exit 2
} catch {
    Log ('异常: ' + $_.Exception.Message)
    exit 2
}
