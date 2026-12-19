@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
if not exist "%~dp0add-controller.ps1" (
    echo [错误] 找不到 add-controller.ps1，请先把压缩包完整解压后再运行。
    pause
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0add-controller.ps1" %*
exit /b %errorlevel%