# Build a fresh x64 component. Use a new directory if a prior component is resident.
param([string]$Zig="zig.exe", [string]$OutDir=(Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference="Stop"
$zigExe=(Get-Command $Zig -ErrorAction Stop).Source
$dest=[IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$dll=Join-Path $dest 'DesktopKit.Xaml.dll'

if((Test-Path -LiteralPath $dll)){throw "Choose a clean output directory (-OutDir)."}
$tmp=Join-Path $dest 'obj'
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$oldGlobal=$env:ZIG_GLOBAL_CACHE_DIR
$oldLocal=$env:ZIG_LOCAL_CACHE_DIR
try {
    if(!$oldGlobal){$env:ZIG_GLOBAL_CACHE_DIR=Join-Path $tmp 'zig-global'}
    if(!$oldLocal){$env:ZIG_LOCAL_CACHE_DIR=Join-Path $tmp 'zig-local'}
    $built=Join-Path $tmp 'DesktopKit.Xaml.dll'
    & $zigExe cc -std=c++17 -shared -O2 -Wno-dll-attribute-on-redeclaration -s -fms-extensions -fno-rtti -fno-exceptions -target x86_64-windows-gnu (Join-Path $PSScriptRoot 'Glass.cpp') -o $built -luser32 -lole32 -lapi-ms-win-core-winrt-l1-1-0 -lapi-ms-win-core-winrt-string-l1-1-0 -luuid
    if($LASTEXITCODE -ne 0){throw 'C++ build failed'}
    $hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $built).Hash
    $meta=Join-Path $PSScriptRoot '..\src\Taskbar\ComponentHash.cs'
    [IO.File]::WriteAllText($meta,('namespace DesktopKit; internal static class Build { public const string Hash = "'+$hash+'"; }'))
    Copy-Item -LiteralPath $built -Destination $dll
    Get-FileHash -LiteralPath $dll
} finally {$env:ZIG_GLOBAL_CACHE_DIR=$oldGlobal;$env:ZIG_LOCAL_CACHE_DIR=$oldLocal}
