# EveryNothing 构建脚本（单 exe，.NET Framework 4.8，Win10/11 自带运行时）
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
$src  = Join-Path $root 'src'
$obj  = Join-Path $root '_build'
$out  = Join-Path $root 'EveryNothing.exe'
New-Item -ItemType Directory -Force -Path $obj | Out-Null

# ---------- 1. 生成图标 ----------
$ico = Join-Path $obj 'app.ico'
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    function New-AppBitmap([int]$size) {
        # 无背景色：透明底，只画一个蓝色放大镜（圆环在左上、手柄朝右下，与旧图标同方向，整体略放大）
        $bmp = New-Object System.Drawing.Bitmap($size, $size)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $w = [float]$size
        $h = [float]$size
        $c1 = [System.Drawing.Color]::FromArgb(255, 74, 150, 255)
        $c2 = [System.Drawing.Color]::FromArgb(255, 22, 84, 210)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.PointF(0, 0)),
            (New-Object System.Drawing.PointF($w, $h)), $c1, $c2)

        $penW = [float][Math]::Max(1.4, $size * 0.125)
        $pen = New-Object System.Drawing.Pen($brush, $penW)
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

        # 圆环：直径 0.54*size，位于左上（比旧版 0.40 更大）
        $d = [float]($size * 0.54)
        $cx = [float]($size * 0.10)
        $cy = [float]($size * 0.08)
        $g.DrawEllipse($pen, $cx, $cy, $d, $d)

        # 手柄：从圆环右下边缘沿 45° 伸向右下角
        $p1 = [float]($size * 0.59)
        $p2 = [float]($size * 0.88)
        $g.DrawLine($pen, $p1, $p1, $p2, $p2)

        $pen.Dispose(); $brush.Dispose(); $g.Dispose()
        return $bmp
    }

    $sizes = @(16, 24, 32, 48, 64, 128, 256)
    $blobs = @()
    foreach ($s in $sizes) {
        $bmp = New-AppBitmap $s
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $blobs += ,@($s, $ms.ToArray())
        $bmp.Dispose(); $ms.Dispose()
    }

    $fs = [System.IO.File]::Create($ico)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$blobs.Count)
    $offset = 6 + 16 * $blobs.Count
    foreach ($b in $blobs) {
        $size = [int]$b[0]; $data = [byte[]]$b[1]
        $bw.Write([byte]$(if ($size -ge 256) { 0 } else { $size }))
        $bw.Write([byte]$(if ($size -ge 256) { 0 } else { $size }))
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([UInt16]1); $bw.Write([UInt16]32)
        $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
        $offset += $data.Length
    }
    foreach ($b in $blobs) { $bw.Write([byte[]]$b[1]) }
    $bw.Flush(); $bw.Close(); $fs.Close()
    Write-Host "图标已生成: $ico"
}

# ---------- 2. 定位编译工具 ----------
$csc = $null
foreach ($p in @(
    'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe')) {
    if (Test-Path $p) { $csc = $p; break }
}
if (-not $csc) {
    $csc = (Get-ChildItem 'C:\Program Files\Microsoft Visual Studio' -Recurse -Filter csc.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -like '*Roslyn*' } | Select-Object -First 1).FullName
}
if (-not $csc) { $csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' }

$ref = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.6.2'
if (-not (Test-Path (Join-Path $ref 'System.Windows.Forms.dll'))) { $ref = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8' }
if (-not (Test-Path (Join-Path $ref 'System.Windows.Forms.dll'))) {
    $ref = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
}

Write-Host "编译器: $csc"
Write-Host "引用库: $ref"

# ---------- 2.5 构建原生 Hook 组件（方案 B） ----------
Write-Host "构建原生 Hook 组件..."
& (Join-Path $root 'native\build_native.ps1')
if ($LASTEXITCODE -ne 0) { throw "原生组件构建失败 (exit $LASTEXITCODE)" }

$sources = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }

$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug-', '/warn:4',
    '/langversion:7.3',
    "/out:$out",
    "/win32icon:$ico",
    "/win32manifest:$(Join-Path $src 'app.manifest')",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:Microsoft.VisualBasic.dll',
    "/r:$(Join-Path $ref 'UIAutomationClient.dll')",
    "/r:$(Join-Path $ref 'UIAutomationTypes.dll')",
    "/r:$(Join-Path $ref 'WindowsBase.dll')",
    "/r:$(Join-Path $ref 'Microsoft.CSharp.dll')"
)
$cscArgs += $sources
Write-Host "参数数量: $($cscArgs.Count)"

& $csc @cscArgs
$code = $LASTEXITCODE
if ($code -ne 0) { throw "编译失败 (exit $code)" }

$fi = Get-Item $out
Write-Host ("构建完成: {0}  ({1:N0} 字节)" -f $fi.FullName, $fi.Length)



