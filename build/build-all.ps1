<#
.SYNOPSIS
  Builds FileLens for every supported Windows architecture.

.DESCRIPTION
  Produces, for each architecture (x64 and arm64):

    dist/FileLens-万览-<version>-win-<arch>/           the portable folder
    dist/FileLens-万览-<version>-win-<arch>.zip       the portable zip
    dist/FileLens-万览-<version>-win-<arch>-安装程序.exe

  Two details matter and are easy to get wrong:

  1. The app is unpackaged (WindowsPackageType=None), so it needs
     filelens.pri and the compiled *.xbf files at runtime. `dotnet publish`
     drops them and the app crashes in MainWindow's constructor. The payload
     is therefore packed from the Release BUILD output.

  2. The native runtime files differ per architecture (coreclr, clrjit,
     the WebView2 loader, ...). Each architecture must be built and packed
     on its own; never reuse one payload for another architecture.

.PARAMETER Architectures
  Which architectures to build. Default: x64, arm64.

.PARAMETER Version
  Product version stamped into the folder names, zips and installer.

.PARAMETER SkipInstaller
  Build only the portable folder and zip.
#>
[CmdletBinding()]
param(
    [string[]] $Architectures = @('x64', 'arm64'),
    [string] $Version = '1.0.0',
    [switch] $SkipInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root      = Split-Path -Parent $PSScriptRoot
$appProj   = Join-Path $root 'filelens\filelens.csproj'
$setupProj = Join-Path $root 'installer\FileLens.Setup.csproj'
$dist      = Join-Path $root 'dist'
$buildRoot = Join-Path $root 'build\out'

$displayNames = @{ 'x64' = 'x64'; 'arm64' = 'ARM64' }

function Remove-DirectoryIfExists([string] $path) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
}

function Stop-RunningApp {
    # The app (and a previous installer run) locks the exe, which makes MSBuild
    # fail with MSB3021/MSB3027 if it is still alive.
    foreach ($name in 'filelens', 'FileLens-Setup') {
        Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Milliseconds 400
}

function Invoke-Step([string] $label, [scriptblock] $action) {
    Write-Host ''
    Write-Host "── $label" -ForegroundColor Cyan
    & $action
    if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) {
        throw "步骤失败：$label（退出码 $LASTEXITCODE）"
    }
}

New-Item -ItemType Directory -Force -Path $dist, $buildRoot | Out-Null

foreach ($arch in $Architectures) {
    $rid      = "win-$arch"
    $platform = if ($arch -eq 'arm64') { 'ARM64' } else { 'x64' }
    $label    = $displayNames[$arch]

    $buildDir = Join-Path $root "filelens\bin\$platform\Release\net10.0-windows10.0.26100.0\$rid"
    $payload  = Join-Path $buildRoot "payload-$arch.zip"
    $folder   = Join-Path $dist "FileLens-万览-$Version-$rid"
    $zip      = Join-Path $dist "FileLens-万览-$Version-$rid.zip"
    $setupExe = Join-Path $dist "FileLens-万览-$Version-$rid-安装程序.exe"

    Write-Host ''
    Write-Host "════ $label ════" -ForegroundColor Green

    Stop-RunningApp
    Remove-DirectoryIfExists $buildDir
    Remove-DirectoryIfExists $folder
    Remove-Item -LiteralPath $zip, $setupExe -Force -ErrorAction SilentlyContinue

    Invoke-Step "[$label] 编译应用" {
        & dotnet build $appProj -c Release -p:Platform=$platform -p:RuntimeIdentifier=$rid `
            -p:Version=$Version -p:FileVersion="$Version.0" -p:AssemblyVersion="$Version.0" `
            -v:minimal --nologo
    }

    if (-not (Test-Path (Join-Path $buildDir 'filelens.exe'))) {
        throw "[$label] 编译输出缺少 filelens.exe：$buildDir"
    }
    # These two are what `dotnet publish` would have silently dropped.
    foreach ($required in 'filelens.pri', 'App.xbf', 'MainPage.xbf') {
        if (-not (Test-Path (Join-Path $buildDir $required))) {
            throw "[$label] 编译输出缺少 $required（打包后的程序会在启动时崩溃）"
        }
    }

    Invoke-Step "[$label] 复制便携版目录" {
        Copy-Item -LiteralPath $buildDir -Destination $folder -Recurse -Force
    }

    Invoke-Step "[$label] 压缩便携版" {
        Compress-Archive -Path (Join-Path $folder '*') -DestinationPath $zip -CompressionLevel Optimal
    }

    if (-not $SkipInstaller) {
        # The installer embeds the payload zip as a manifest resource, so it has
        # to exist at the path the csproj points at before publishing.
        Copy-Item -LiteralPath $zip -Destination (Join-Path $root 'installer\payload.zip') -Force

        Invoke-Step "[$label] 构建安装程序" {
            & dotnet publish $setupProj -c Release -p:RuntimeIdentifier=$rid -p:Version=$Version `
                -p:FileVersion="$Version.0" -p:AssemblyVersion="$Version.0" `
                -o (Join-Path $buildRoot "setup-$arch") -v:minimal --nologo
        }

        $produced = Join-Path $buildRoot "setup-$arch\FileLens-Setup.exe"
        if (-not (Test-Path $produced)) { throw "[$label] 未生成安装程序：$produced" }
        Copy-Item -LiteralPath $produced -Destination $setupExe -Force
    }

    Write-Host ''
    Write-Host "[$label] 完成：" -ForegroundColor Green
    Get-Item $zip, $setupExe -ErrorAction SilentlyContinue |
        Select-Object Name, @{n = '大小 (MB)'; e = { [math]::Round($_.Length / 1MB, 1) } } |
        Format-Table -AutoSize | Out-String -Width 100 | Write-Host
}

Stop-RunningApp
Remove-Item -LiteralPath (Join-Path $root 'installer\payload.zip') -Force -ErrorAction SilentlyContinue

Write-Host "全部架构构建完成，产物在 $dist" -ForegroundColor Green
