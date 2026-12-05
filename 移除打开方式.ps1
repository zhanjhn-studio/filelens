$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $here 'FileLens.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    $exe = Join-Path $here 'dist\FileLens\FileLens.exe'
}
$listFile = Join-Path $here 'open-with-extensions.txt'
if (-not (Test-Path -LiteralPath $listFile)) {
    $listFile = Join-Path $here 'dist\FileLens\open-with-extensions.txt'
}
if (-not (Test-Path -LiteralPath $listFile)) {
    $listFile = Join-Path $here 'assets\open-with-extensions.txt'
}
$extensions = @()
if (Test-Path -LiteralPath $listFile) {
    $extensions = Get-Content -LiteralPath $listFile | Where-Object { $_ -match '^[a-z0-9]+$' }
}

$cu = [Microsoft.Win32.Registry]::CurrentUser
$appKey = 'Software\Classes\Applications\FileLens.exe'
$progId = 'FileLens.File'
$progKey = 'Software\Classes\FileLens.File'

function Remove-Tree([string]$Path) {
    try { $cu.DeleteSubKeyTree($Path, $false) } catch { }
}

function Remove-OpenWithList([string]$Ext) {
    $path = "Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.$Ext\OpenWithList"
    $key = $cu.OpenSubKey($path, $true)
    if (-not $key) { return }
    try {
        $remove = @()
        foreach ($name in $key.GetValueNames()) {
            if ($name -ne 'MRUList' -and $key.GetValue($name) -eq 'FileLens.exe') { $remove += $name }
        }
        if ($remove.Count -eq 0) { return }
        $mru = [string]$key.GetValue('MRUList', '')
        foreach ($name in $remove) {
            $key.DeleteValue($name, $false)
            $mru = $mru.Replace($name, '')
        }
        if ($mru.Length -gt 0) {
            $key.SetValue('MRUList', $mru, [Microsoft.Win32.RegistryValueKind]::String)
        } else {
            $key.DeleteValue('MRUList', $false)
        }
    }
    finally { $key.Close() }
}

Remove-Tree $appKey
Remove-Tree $progKey
Remove-Tree 'Software\FileLens'

$registered = $cu.OpenSubKey('Software\RegisteredApplications', $true)
if ($registered) {
    try { $registered.DeleteValue('FileLens', $false) }
    finally { $registered.Close() }
}

foreach ($ext in $extensions) {
    $openWith = $cu.OpenSubKey("Software\Classes\.$ext\OpenWithProgids", $true)
    if ($openWith) {
        try { $openWith.DeleteValue($progId, $false) }
        finally { $openWith.Close() }
    }
    Remove-OpenWithList $ext
}

try {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class FileLensShellNotify {
    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
'@
    [FileLensShellNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
} catch { }

Write-Host ""
Write-Host "已从 Windows 打开方式中移除 FileLens 万览。" -ForegroundColor Green
exit 0
