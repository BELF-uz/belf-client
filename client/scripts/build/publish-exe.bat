@echo off
cd /d "%~dp0..\.."
echo This compatibility wrapper calls the canonical BELF build script.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\build-client.ps1" -SkipInstaller
if %errorLevel% neq 0 (
    echo Build failed. Please ensure .NET SDK is installed.
    pause
    exit /b 1
)

echo.
echo Build successful!
echo The files are located at: artifacts\client\build\
pause
