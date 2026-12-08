<#
.SYNOPSIS
    Removes every registry entry and shortcut created by Register-FileLens.ps1.

.DESCRIPTION
    Only touches the per-user (HKCU) entries FileLens itself created.
    Your file associations and other applications are left untouched.
#>
[CmdletBinding()]
param(
    [switch]$KeepShortcuts
)

$ErrorActionPreference = 'SilentlyContinue'

function Remove-KeySafe([string]$Path) {
    if (Test-Path $Path) {
        Remove-Item -Path $Path -Recurse -Force
        Write-Host "  已移除 $Path"
    }
}

Write-Host '正在撤销 FileLens 的注册…'

# ProgID + app capabilities
Remove-KeySafe 'HKCU:\Software\Classes\FileLens.Viewer'
Remove-KeySafe 'HKCU:\Software\FileLens'

# RegisteredApplications value
$appReg = 'HKCU:\Software\RegisteredApplications'
if (Test-Path $appReg) {
    Remove-ItemProperty -Path $appReg -Name 'FileLens' -Force
    Write-Host "  已从「打开方式」列表移除"
}

# Context menu entries
Remove-KeySafe 'HKCU:\Software\Classes\*\shell\FileLens'
Remove-KeySafe 'HKCU:\Software\Classes\Directory\shell\FileLens'

# Shortcuts
if (-not $KeepShortcuts) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    if ($desktop) {
        $p = Join-Path $desktop 'FileLens 万览.lnk'
        if (Test-Path $p) { Remove-Item $p -Force; Write-Host "  已删除 $p" }
    }
    $startDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
    $p2 = Join-Path $startDir 'FileLens 万览.lnk'
    if (Test-Path $p2) { Remove-Item $p2 -Force; Write-Host "  已删除 $p2" }
}

# Refresh Explorer
try {
    Add-Type -Namespace Win32 -Name Shell2 -MemberDefinition `
        '[System.Runtime.InteropServices.DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, int f, System.IntPtr a, System.IntPtr b);'
    [Win32.Shell2]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
} catch { }

Write-Host ''
Write-Host '完成。FileLens 的注册信息已全部清除。' -ForegroundColor Green