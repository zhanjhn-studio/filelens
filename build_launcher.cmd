@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [错误] 未找到 .NET Framework 4.x C# 编译器。
  pause
  exit /b 1
)

if not exist "dist\FileLens" mkdir "dist\FileLens"
if not exist "dist\FileLens\_internal" (
  echo [错误] 请先运行 build_exe.cmd 生成 dist\FileLensServer。
  pause
  exit /b 1
)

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

echo 启动器已生成：dist\FileLens\FileLens.exe
pause
