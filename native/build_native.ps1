# 构建 EveryNothing 原生 Hook 组件（32/64 位 DLL + HookHost exe）
# 本机 MSVC 仅带有 cl/link 与 onecore 运行库，没有桌面 C++ 头文件/CRT 库；
# native 源码因此不包含任何 SDK/CRT 头文件，链接时使用 /NODEFAULTLIB，只依赖 Windows 导入库。
$ErrorActionPreference = 'Stop'

$nativeDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$root = Split-Path -Parent $nativeDir
$hooksDir = Join-Path $root 'Hooks'
$objRoot = Join-Path $root '_build\native'
New-Item -ItemType Directory -Force -Path $hooksDir, $objRoot | Out-Null

# 定位 MSVC 编译器
$cl = $null
$candidates = @(
    'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Tools\MSVC',
    'C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Tools\MSVC',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC'
)
foreach ($base in $candidates) {
    if (-not (Test-Path $base)) { continue }
    $ver = Get-ChildItem $base -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
    if ($ver -and (Test-Path (Join-Path $ver.FullName 'bin\Hostx64\x64\cl.exe'))) {
        $cl = Join-Path $ver.FullName 'bin\Hostx64\x64\cl.exe'
        break
    }
}
if (-not $cl) {
    $found = Get-ChildItem 'C:\Program Files\Microsoft Visual Studio' -Recurse -Filter cl.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match 'Hostx64\\x64\\cl\.exe$' } | Select-Object -First 1
    if ($found) { $cl = $found.FullName }
}
if (-not $cl) { throw '找不到 MSVC cl.exe' }
$link = Join-Path (Split-Path -Parent $cl) 'link.exe'
if (-not (Test-Path $link)) { throw "找不到 link.exe: $link" }

# 定位 Windows SDK 导入库目录
$sdkLib = $null
$sdkRoot = 'C:\Program Files (x86)\Windows Kits\10\Lib'
if (Test-Path $sdkRoot) {
    $versions = Get-ChildItem $sdkRoot -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending
    foreach ($v in $versions) {
        if ((Test-Path (Join-Path $v.FullName 'um\x64\kernel32.lib')) -and (Test-Path (Join-Path $v.FullName 'um\x86\kernel32.lib'))) {
            $sdkLib = $v.FullName
            break
        }
    }
}
if (-not $sdkLib) { throw '找不到 Windows SDK 10 导入库目录' }

$cl86 = Join-Path (Split-Path -Parent $cl) '..\x86\cl.exe'
$link86 = Join-Path (Split-Path -Parent $cl) '..\x86\link.exe'

function Invoke-Arch([string]$arch) {
    $bits = if ($arch -eq 'x86') { 32 } else { 64 }
    $machine = if ($arch -eq 'x64') { 'X64' } else { 'X86' }
    $useCl = if ($arch -eq 'x86') { (Resolve-Path $cl86).Path } else { $cl }
    $useLink = if ($arch -eq 'x86') { (Resolve-Path $link86).Path } else { $link }
    $libDir = Join-Path $sdkLib "um\$arch"
    $outDir = Join-Path $objRoot $arch
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    $dllOut = Join-Path $hooksDir "EveryNothingHook$bits.dll"
    $hostOut = Join-Path $hooksDir "EveryNothingHookHost$bits.exe"
    $hookObj = Join-Path $outDir 'hook.obj'
    $hostObj = Join-Path $outDir 'host.obj'

    & $useCl /nologo /c /O2 /GS- /Zl /GR- /EHs-c- /EHa- /DUNICODE /D_UNICODE `
        (Join-Path $nativeDir 'EveryNothingHook.cpp') /Fo"$hookObj"
    if ($LASTEXITCODE -ne 0) { throw "编译 EveryNothingHook.cpp ($arch) 失败" }

    & $useLink /nologo /DLL /NODEFAULTLIB /MACHINE:$machine /ENTRY:DllMainCRTStartup `
        "/LIBPATH:$libDir" "/OUT:$dllOut" "/IMPLIB:$(Join-Path $outDir "hook$bits.lib")" `
        "$hookObj" kernel32.lib user32.lib comctl32.lib shell32.lib ole32.lib
    if ($LASTEXITCODE -ne 0) { throw "链接 EveryNothingHook$bits.dll 失败" }

    & $useCl /nologo /c /O2 /GS- /Zl /GR- /EHs-c- /EHa- /DUNICODE /D_UNICODE `
        (Join-Path $nativeDir 'EveryNothingHookHost.cpp') /Fo"$hostObj"
    if ($LASTEXITCODE -ne 0) { throw "编译 EveryNothingHookHost.cpp ($arch) 失败" }

    & $useLink /nologo /SUBSYSTEM:WINDOWS /NODEFAULTLIB /MACHINE:$machine /ENTRY:HostEntry `
        "/LIBPATH:$libDir" "/OUT:$hostOut" "$hostObj" kernel32.lib user32.lib shell32.lib
    if ($LASTEXITCODE -ne 0) { throw "链接 EveryNothingHookHost$bits.exe 失败" }

    Remove-Item (Join-Path $hooksDir "EveryNothingHook$bits.lib"), (Join-Path $hooksDir "EveryNothingHook$bits.exp") -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $outDir "hook$bits.exp") -Force -ErrorAction SilentlyContinue
}

Invoke-Arch 'x64'
Invoke-Arch 'x86'

foreach ($f in @(
    (Join-Path $hooksDir 'EveryNothingHook32.dll'), (Join-Path $hooksDir 'EveryNothingHook64.dll'),
    (Join-Path $hooksDir 'EveryNothingHookHost32.exe'), (Join-Path $hooksDir 'EveryNothingHookHost64.exe'))) {
    if (-not (Test-Path $f)) { throw "缺少原生构建产物: $f" }
    $fi = Get-Item $f
    Write-Host ("  {0}  ({1:N0} 字节)" -f $fi.Name, $fi.Length)
}