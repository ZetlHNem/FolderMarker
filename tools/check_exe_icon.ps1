param([string]$Exe)

# 检查 exe 是否内嵌图标，并把图标导出成 png 供查看
Add-Type -AssemblyName System.Drawing
$exe = (Resolve-Path $Exe).Path
Write-Output ("exe: " + $exe)

$icons = [System.Drawing.Icon]::ExtractAssociatedIcon($exe)
if ($icons -eq $null) {
    Write-Output "  => 没有关联图标（ExtractAssociatedIcon 返回 null）"
} else {
    Write-Output ("  => 有图标，尺寸 " + $icons.Width + "x" + $icons.Height)
    $out = Join-Path (Split-Path $exe -Parent) '_exe_icon.png'
    $icons.ToBitmap().Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("  导出: " + $out)
}

$v = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
Write-Output ("FileVersion: " + $v.FileVersion)
Write-Output ("ProductName: " + $v.ProductName)
