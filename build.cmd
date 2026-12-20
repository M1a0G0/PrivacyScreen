@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Requires 64-bit Windows with .NET Framework 4.8.
  exit /b 1
)
if not exist build mkdir build
set "FLAGS=/nologo /warnaserror+ /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll"
"%CSC%" %FLAGS% /target:winexe /out:build\PrivacyScreen.exe src\*.cs || exit /b 1
if /i not "%~1"=="test" exit /b 0
"%CSC%" %FLAGS% /main:Tests /out:build\Tests.exe src\*.cs tests\*.cs || exit /b 1
build\Tests.exe
exit /b %errorlevel%
