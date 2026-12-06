@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"
set PYTHONUTF8=1

where python >nul 2>&1
if errorlevel 1 (
  echo [错误] 未找到 Python。构建独立版需要 Python 3.10+。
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

echo 正在构建 Python 本地服务...
python -m PyInstaller FileLens.spec --noconfirm --clean
if errorlevel 1 (
  echo [错误] 服务端构建失败，请查看上方日志。
  pause
  exit /b 1
)

echo 正在组装 FileLens 目录...
if exist "dist\FileLens" rmdir /s /q "dist\FileLens"
mkdir "dist\FileLens"
xcopy "dist\FileLensServer\*" "dist\FileLens\" /E /I /Y >nul
if errorlevel 1 (
  echo [错误] 复制服务端文件失败。
  pause
  exit /b 1
)

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [错误] 未找到 .NET Framework 4.x C# 编译器。
  pause
  exit /b 1
)

echo 正在编译 WebView2 启动器...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
  /out:"dist\FileLens\FileLens.exe" ^
  /win32icon:"assets\filelens.ico" ^
  /win32manifest:"launcher\FileLens.exe.manifest" ^
  /reference:System.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:"vendor\webview2\Microsoft.Web.WebView2.Core.dll" ^
  /reference:"vendor\webview2\Microsoft.Web.WebView2.WinForms.dll" ^
  "launcher\FileLensLauncher.cs"
if errorlevel 1 (
  echo [错误] 启动器编译失败。
  pause
  exit /b 1
)

copy /Y "vendor\webview2\Microsoft.Web.WebView2.Core.dll" "dist\FileLens\" >nul
copy /Y "vendor\webview2\Microsoft.Web.WebView2.WinForms.dll" "dist\FileLens\" >nul
copy /Y "vendor\webview2\WebView2Loader.dll" "dist\FileLens\" >nul
copy /Y "README.md" "dist\FileLens\" >nul
copy /Y "THIRD_PARTY_NOTICES.md" "dist\FileLens\" >nul
copy /Y "注册打开方式.cmd" "dist\FileLens\" >nul
copy /Y "移除打开方式.cmd" "dist\FileLens\" >nul
copy /Y "注册打开方式.ps1" "dist\FileLens\" >nul
copy /Y "移除打开方式.ps1" "dist\FileLens\" >nul
copy /Y "assets\open-with-extensions.txt" "dist\FileLens\" >nul
if exist "licenses" xcopy "licenses" "dist\FileLens\licenses" /E /I /Y >nul
if exist "samples" xcopy "samples" "dist\FileLens\samples" /E /I /Y >nul

echo.
echo 构建完成：dist\FileLens\FileLens.exe
echo 请保留整个 FileLens 文件夹一起分发。
pause
