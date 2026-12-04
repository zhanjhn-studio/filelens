@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"
set PYTHONUTF8=1

where python >nul 2>&1
if errorlevel 1 (
  echo [错误] 未找到 Python。构建 EXE 需要 Python 3.10+。
  pause
  exit /b 1
)

echo 正在检查 PyInstaller...
python -m PyInstaller --version >nul 2>&1
if errorlevel 1 (
  echo 正在安装 PyInstaller...
  python -m pip install --disable-pip-version-check pyinstaller
  if errorlevel 1 (
    echo [错误] PyInstaller 安装失败。
    pause
    exit /b 1
  )
)

echo 正在构建 FileLens.exe...
python -m PyInstaller FileLens.spec --noconfirm --clean
if errorlevel 1 (
  echo [错误] 构建失败，请查看上方日志。
  pause
  exit /b 1
)

echo.
echo 构建完成：dist\FileLens.exe
pause
