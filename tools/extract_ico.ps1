param(
    [string]$IcoPath,
    [string]$OutDir
)

# 解析 PNG 压缩帧的 ICO，把每一帧原样导出成 png
$bytes = [System.IO.File]::ReadAllBytes($IcoPath)
if ([BitConverter]::ToUInt16($bytes, 0) -ne 0) { throw "not an ico: $IcoPath" }
$count = [BitConverter]::ToUInt16($bytes, 4)
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$base = [System.IO.Path]::GetFileNameWithoutExtension($IcoPath)

for ($i = 0; $i -lt $count; $i++) {
    $o = 6 + 16 * $i
    $w = $bytes[$o]
    $h = $bytes[$o + 1]
    if ($w -eq 0) { $w = 256 }
    if ($h -eq 0) { $h = 256 }
    $size = [BitConverter]::ToUInt32($bytes, $o + 8)
    $off = [BitConverter]::ToUInt32($bytes, $o + 12)
    $sizes = "$w" + "x$h"
    $out = Join-Path $OutDir ("{0}_{1}.png" -f $base, $sizes)
    $buf = New-Object byte[] $size
    [Array]::Copy($bytes, $off, $buf, 0, $size)
    [System.IO.File]::WriteAllBytes($out, $buf)
    Write-Output ("  frame $i : $sizes  (" + $size + " bytes)")
}
