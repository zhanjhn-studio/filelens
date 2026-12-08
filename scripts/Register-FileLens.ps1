<#
.SYNOPSIS
    Registers FileLens with Windows so it can be launched from a shortcut,
    the Start menu, or right-click "Open with".

.DESCRIPTION
    Creates per-user registry entries only (HKCU), so no administrator rights
    are needed and nothing is installed system-wide. Run Unregister-FileLens.ps1
    to undo everything.

.PARAMETER ExePath
    Path to filelens.exe. Defaults to the release build, then the debug build.

.PARAMETER DesktopShortcut
    Also create a shortcut on the desktop.

.PARAMETER StartMenu
    Also create a Start menu entry.

.EXAMPLE
    .\Register-FileLens.ps1 -DesktopShortcut -StartMenu
#>
[CmdletBinding()]
param(
    [string]$ExePath,
    [switch]$DesktopShortcut,
    [switch]$StartMenu
)

$ErrorActionPreference = 'Stop'

# ── Locate the executable ───────────────────────────────────────────
if (-not $ExePath) {
    $candidates = @(
        (Join-Path $PSScriptRoot '..\filelens\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\publish\filelens.exe'),
        (Join-Path $PSScriptRoot '..\filelens\bin\Release\net10.0-windows10.0.26100.0\win-x64\publish\filelens.exe'),
        (Join-Path $PSScriptRoot '..\filelens\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\filelens.exe'),
        (Join-Path $PSScriptRoot '..\filelens\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe'),
        (Join-Path $PSScriptRoot '..\filelens\bin\Debug\net10.0-windows10.0.26100.0\win-x64\filelens.exe')
    )
    $ExePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1

    # Fall back to a search so a custom configuration still works.
    if (-not $ExePath) {
        $ExePath = Get-ChildItem -Path (Join-Path $PSScriptRoot '..\filelens\bin') `
            -Recurse -Filter 'filelens.exe' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1 -ExpandProperty FullName
    }
}

if (-not $ExePath -or -not (Test-Path $ExePath)) {
    Write-Error "找不到 filelens.exe。请先构建项目，或用 -ExePath 指定路径。"
}

$ExePath = (Resolve-Path $ExePath).Path
$AppDir  = Split-Path $ExePath -Parent
$Icon    = Join-Path $AppDir 'Assets\AppIcon.ico'
if (-not (Test-Path $Icon)) { $Icon = $ExePath }

# Shell entries use the built-in Windows "preview" (magnifier) glyph rather
# than the product logo, so the context menu reads as an action, not a brand.
$PreviewIconDll = Join-Path $env:SystemRoot 'System32\imageres.dll'
$PreviewIconRef = "$PreviewIconDll,-166"
# Fall back to the app icon only when the system image library is unavailable.
if (-not (Test-Path $PreviewIconDll)) { $PreviewIconRef = "$Icon,0" }

Write-Host "FileLens     : $ExePath"
Write-Host "图标         : $Icon"
Write-Host ''

# ── 1. Application registration (ProgID) ────────────────────────────
$progId = 'FileLens.Viewer'
$root   = "HKCU:\Software\Classes\$progId"

New-Item -Path $root -Force | Out-Null
Set-ItemProperty -Path $root -Name '(Default)'   -Value 'FileLens 万览'
Set-ItemProperty -Path $root -Name 'FriendlyTypeName' -Value 'FileLens 万览'

New-Item -Path "$root\DefaultIcon" -Force | Out-Null
Set-ItemProperty -Path "$root\DefaultIcon" -Name '(Default)' -Value "$Icon,0"

New-Item -Path "$root\shell\open\command" -Force | Out-Null
Set-ItemProperty -Path "$root\shell\open\command" -Name '(Default)' -Value "`"$ExePath`" `"%1`""

# "Browse with FileLens" so it can open a folder too.
New-Item -Path "$root\shell\browse\command" -Force | Out-Null
Set-ItemProperty -Path "$root\shell\browse" -Name '(Default)' -Value '用 FileLens 浏览'
Set-ItemProperty -Path "$root\shell\browse\command" -Name '(Default)' -Value "`"$ExePath`" --path `"%1`""

Write-Host '[1/4] 已注册应用程序类型 (ProgID)'

# ── 2. Application Capabilities for Open-With ───────────────────────
$caps = 'HKCU:\Software\FileLens\Capabilities'
New-Item -Path $caps -Force | Out-Null
Set-ItemProperty -Path $caps -Name 'ApplicationName'    -Value 'FileLens 万览'
Set-ItemProperty -Path $caps -Name 'ApplicationDescription' -Value '本地优先的全格式文件预览器'
Set-ItemProperty -Path $caps -Name 'ApplicationIcon'    -Value $PreviewIconRef

New-Item -Path "$caps\FileAssociations" -Force | Out-Null
# Formats FileLens renders natively, plus a few generic text ones.
$associations = @{
    '.txt'='文本'; '.md'='Markdown'; '.json'='JSON'; '.log'='日志'; '.csv'='CSV'
    '.png'='PNG 图像'; '.jpg'='JPEG 图像'; '.jpeg'='JPEG 图像'; '.gif'='GIF 图像'
    '.webp'='WebP 图像'; '.bmp'='位图'; '.ico'='图标'; '.svg'='SVG 矢量图'
    '.pdf'='PDF 文档'; '.mp4'='视频'; '.mp3'='音频'; '.wav'='音频'
    '.zip'='压缩包'; '.epub'='电子书'; '.ttf'='字体'; '.otf'='字体'
    '.stl'='3D 模型'; '.obj'='3D 模型'; '.ply'='3D 模型'; '.glb'='3D 模型'
    '.gcode'='GCODE'; '.srt'='字幕'; '.sqlite'='SQLite 数据库'
}
foreach ($ext in $associations.Keys) {
    Set-ItemProperty -Path "$caps\FileAssociations" -Name $ext -Value $progId
}

$appReg = 'HKCU:\Software\RegisteredApplications'
if (-not (Test-Path $appReg)) { New-Item -Path $appReg -Force | Out-Null }
Set-ItemProperty -Path $appReg -Name 'FileLens' -Value 'Software\FileLens\Capabilities'

Write-Host '[2/4] 已注册「打开方式」条目（' + $associations.Count + ' 种格式）'

# ── 3. Context menu on every file / directory ───────────────────────
# Built with reg.exe because "*" is a literal key name that PowerShell's
# provider path parsing treats as a wildcard and would enumerate globally.
$exeQuoted = '"' + $ExePath + '" "%1"'
$contextTargets = @(
    'HKCU\Software\Classes\*\shell\FileLens',
    'HKCU\Software\Classes\Directory\shell\FileLens'
)
foreach ($key in $contextTargets) {
    & reg.exe add "$key" /ve /d "用 FileLens 预览" /f | Out-Null
    & reg.exe add "$key" /v Icon /d "$PreviewIconRef" /f | Out-Null
    & reg.exe add "$key\command" /ve /d "$exeQuoted" /f | Out-Null
}
Write-Host '[3/4] 已添加右键菜单「用 FileLens 预览」'

# ── 4. Shortcuts ────────────────────────────────────────────────────
function New-Shortcut([string]$LinkPath) {
    try {
        $shell = New-Object -ComObject WScript.Shell
        $lnk = $shell.CreateShortcut($LinkPath)
        $lnk.TargetPath       = $ExePath
        $lnk.WorkingDirectory = $AppDir
        $lnk.IconLocation     = "$Icon,0"
        $lnk.Description      = 'FileLens 万览 · 看清每一种文件'
        $lnk.Save()
        return $true
    }
    catch {
        Write-Warning "创建快捷方式失败：$LinkPath — $($_.Exception.Message)"
        return $false
    }
}

$created = @()
$failed = @()
if ($DesktopShortcut -or (-not $StartMenu)) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    if ($desktop) {
        $p = Join-Path $desktop 'FileLens 万览.lnk'
        if (New-Shortcut $p) { $created += $p } else { $failed += $p }
    }
}
if ($StartMenu) {
    $startDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
    if (Test-Path -LiteralPath $startDir) {
        $p = Join-Path $startDir 'FileLens 万览.lnk'
        if (New-Shortcut $p) { $created += $p } else { $failed += $p }
    }
}
foreach ($p in $created) { Write-Host "       快捷方式: $p" }
if ($failed.Count -gt 0) {
    Write-Host '[4/4] 部分快捷方式未创建（其余注册已完成）' -ForegroundColor Yellow
} else {
    Write-Host '[4/4] 已创建快捷方式'
}

# ── Refresh Explorer so new entries appear immediately ──────────────
try {
    Add-Type -Namespace Win32 -Name Shell -MemberDefinition `
        '[System.Runtime.InteropServices.DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, int f, System.IntPtr a, System.IntPtr b);'
    [Win32.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
} catch { }

Write-Host ''
Write-Host '完成。FileLens 现在可以：' -ForegroundColor Green
Write-Host '  · 从桌面 / 开始菜单快捷方式启动'
Write-Host '  · 在文件右键菜单选择「用 FileLens 预览」'
Write-Host '  · 在「打开方式」列表中选择 FileLens'
Write-Host ''
Write-Host '撤销：.\Unregister-FileLens.ps1'