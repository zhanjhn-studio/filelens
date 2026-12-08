@echo off
setlocal
chcp 65001 >nul
title FileLens 万览 - 安装快捷方式

echo.
echo  ============================================
echo    FileLens 万览 - 绑定到快捷方式
echo  ============================================
echo.
echo  将要执行：
echo    1. 注册「打开方式」和右键菜单
echo    2. 在桌面创建快捷方式
echo    3. 在开始菜单创建快捷方式
echo.
echo  全部写入当前用户，不需要管理员权限。
echo.

set /p CONFIRM=确认继续？(Y/N):

if /i not "%CONFIRM%"=="Y" (
    echo 已取消。
    pause
    exit /b 0
)

echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Register-FileLens.ps1" -DesktopShortcut -StartMenu

echo.
pause