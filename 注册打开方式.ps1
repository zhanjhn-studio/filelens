$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $here 'FileLens.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    $exe = Join-Path $here 'dist\FileLens\FileLens.exe'
}
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Host '[错误] 未找到 FileLens.exe。请保留 FileLens.exe 与 _internal 文件夹。' -ForegroundColor Red
    exit 1
}
$exe = (Resolve-Path -LiteralPath $exe).Path
$listFile = Join-Path $here 'open-with-extensions.txt'
if (-not (Test-Path -LiteralPath $listFile)) {
    $listFile = Join-Path $here 'dist\FileLens\open-with-extensions.txt'
}
if (-not (Test-Path -LiteralPath $listFile)) {
    $listFile = Join-Path $here 'assets\open-with-extensions.txt'
}
if (-not (Test-Path -LiteralPath $listFile)) {
    Write-Host '[错误] 未找到 open-with-extensions.txt。' -ForegroundColor Red
    exit 1
}
$extensions = Get-Content -LiteralPath $listFile | Where-Object { $_ -match '^[a-z0-9]+$' }
if ($extensions.Count -eq 0) {
    Write-Host '[错误] 没有读取到可注册的扩展名。' -ForegroundColor Red
    exit 1
}

$cu = [Microsoft.Win32.Registry]::CurrentUser
$appKey = 'Software\Classes\Applications\FileLens.exe'
$progId = 'FileLens.File'
$progKey = 'Software\Classes\FileLens.File'
$command = '"' + $exe + '" "%1"'
$icon = '"' + $exe + '",0'

function Set-StringValue([string]$Path, [string]$Name, [string]$Value) {
    $key = $cu.CreateSubKey($Path)
    try { $key.SetValue($Name, $Value, [Microsoft.Win32.RegistryValueKind]::String) }
    finally { $key.Close() }
}

function Set-DefaultValue([string]$Path, [string]$Value) {
    $key = $cu.CreateSubKey($Path)
    try { $key.SetValue('', $Value, [Microsoft.Win32.RegistryValueKind]::String) }
    finally { $key.Close() }
}

function Add-OpenWithList([string]$Ext) {
    $path = "Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.$Ext\OpenWithList"
    $key = $cu.CreateSubKey($path)
    try {
        $names = $key.GetValueNames()
        foreach ($name in $names) {
            if ($name -ne 'MRUList' -and $key.GetValue($name) -eq 'FileLens.exe') { return }
        }
        $used = @{}
        foreach ($name in $names) {
            if ($name.Length -eq 1) { $used[$name] = $true }
        }
        $letter = $null
        foreach ($c in 'abcdefghijklmnopqrstuvwxyz'.ToCharArray()) {
            if (-not $used.ContainsKey([string]$c)) { $letter = [string]$c; break }
        }
        if (-not $letter) { return }
        $key.SetValue($letter, 'FileLens.exe', [Microsoft.Win32.RegistryValueKind]::String)
        $mru = [string]$key.GetValue('MRUList', '')
        $mru = $letter + (($mru.ToCharArray() | Where-Object { $_ -ne $letter[0] }) -join '')
        if ($mru.Length -gt 26) { $mru = $mru.Substring(0, 26) }
        $key.SetValue('MRUList', $mru, [Microsoft.Win32.RegistryValueKind]::String)
    }
    finally { $key.Close() }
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

Set-StringValue $appKey 'FriendlyAppName' 'FileLens 万览'
Set-StringValue $appKey 'ApplicationCompany' 'FileLens'
Set-DefaultValue "$appKey\DefaultIcon" $icon
Set-DefaultValue "$appKey\shell\open\command" $command
Set-StringValue $progKey 'FriendlyTypeName' 'FileLens 万览'
Set-DefaultValue "$progKey\DefaultIcon" $icon
Set-DefaultValue "$progKey\shell\open\command" $command

foreach ($ext in $extensions) {
    Set-StringValue "$appKey\SupportedTypes" ".$ext" ''
    $openWith = $cu.CreateSubKey("Software\Classes\.$ext\OpenWithProgids")
    try {
        $openWith.SetValue($progId, [byte[]]@(), [Microsoft.Win32.RegistryValueKind]::None)
    }
    finally {
        $openWith.Close()
    }
    Add-OpenWithList $ext
}

Set-StringValue 'Software\FileLens\Capabilities' 'ApplicationName' 'FileLens 万览'
Set-StringValue 'Software\FileLens\Capabilities' 'ApplicationDescription' '本地运行的全格式文件预览器，支持 3D 模型、Office、PDF、压缩包等。'
foreach ($ext in $extensions) {
    Set-StringValue 'Software\FileLens\Capabilities\FileAssociations' ".$ext" $progId
}
Set-StringValue 'Software\RegisteredApplications' 'FileLens' 'Software\FileLens\Capabilities'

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
} catch {
    # Notification is best-effort; Explorer will also refresh on next open.
}

Write-Host ""
Write-Host "已注册 FileLens 万览到 Windows 打开方式，共 $($extensions.Count) 种扩展名。" -ForegroundColor Green
Write-Host "程序：$exe"
Write-Host "现在可以右键文件 → 打开方式 → FileLens 万览。"
Write-Host "这不会修改当前的默认打开程序。"
exit 0
