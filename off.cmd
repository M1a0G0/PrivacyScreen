@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if not exist build\PrivacyScreen.exe (
    call build.cmd
    if errorlevel 1 (
        pause
        exit /b 1
    )
)
start "" "%~dp0build\PrivacyScreen.exe"
