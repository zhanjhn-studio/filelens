@echo off
setlocal
chcp 65001 >nul
title FileLens 万览
cd /d "%~dp0"
set PYTHONUTF8=1

where python >nul 2>&1
if not errorlevel 1 (
  python server.py %*
  goto :finish
)

where py >nul 2>&1
if not errorlevel 1 (
  py -3 server.py %*
  goto :finish
)

echo.
echo  [错误] 没有找到 Python 3。
echo  请先安装 Python 3.10 或更高版本，并勾选 "Add Python to PATH"。
echo.
pause
goto :eof

:finish
if errorlevel 1 (
  echo.
  echo  FileLens 已退出。按任意键关闭此窗口。
  pause >nul
)
endlocal
