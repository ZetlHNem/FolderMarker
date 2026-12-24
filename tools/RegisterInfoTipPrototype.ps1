[CmdletBinding()]
param(
    [switch]$Unregister,
    [string]$DllPath = (Join-Path $PSScriptRoot '..\build\FolderMarker.Shell.iquery-prototype2.dll')
)

$ErrorActionPreference = 'Stop'
$clsid = '6F1D3A2B-8C7E-4B1A-9E25-3D5C8A0F7B48'
$iid = '00021500-0000-0000-C000-000000000046'
$clsidKey = "HKCU:\Software\Classes\CLSID\{$clsid}"
$serverKey = "$clsidKey\InprocServer32"
$shellKeys = @(
    "HKCU:\Software\Classes\Directory\shellex\{$iid}",
    "HKCU:\Software\Classes\Folder\shellex\{$iid}"
)

if ($Unregister) {
    foreach ($key in $shellKeys) {
        if (Test-Path -LiteralPath $key) {
            $item = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
            if ($item -and [string]$item.'(default)' -eq "{$clsid}") {
                Remove-Item -LiteralPath $key -Force
            }
        }
    }
    if (Test-Path -LiteralPath $clsidKey) {
        Remove-Item -LiteralPath $clsidKey -Recurse -Force
    }
    Write-Output "UNREGISTERED: $clsid"
    return
}

$resolvedDll = (Resolve-Path -LiteralPath $DllPath).Path
New-Item -Path $serverKey -Force | Out-Null
Set-ItemProperty -LiteralPath $serverKey -Name '(default)' -Value $resolvedDll
Set-ItemProperty -LiteralPath $serverKey -Name ThreadingModel -Value 'Apartment'

foreach ($key in $shellKeys) {
    New-Item -Path $key -Force | Out-Null
    Set-ItemProperty -LiteralPath $key -Name '(default)' -Value "{$clsid}"
}

Write-Output "REGISTERED: $clsid"
Write-Output "DLL: $resolvedDll"
Write-Output "SHELL EXTENSION: $iid (Directory, Folder)"
