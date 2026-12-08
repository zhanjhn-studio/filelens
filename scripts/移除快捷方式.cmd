@echo off
setlocal
chcp 65001 >nul
title FileLens 万览 - 移除快捷方式

echo.
echo  正在移除 FileLens 的快捷方式与系统注册...
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Unregister-FileLens.ps1"

echo.
pause