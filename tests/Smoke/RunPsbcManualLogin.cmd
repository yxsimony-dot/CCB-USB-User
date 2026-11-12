@echo off
setlocal
title USB Web Launcher - PSBC Manual Web Login
pushd "%~dp0..\.."
if errorlevel 1 exit /b 1
set "APP_DIR=%CD%\artifacts\publish\win-x64-psbc-manual-focus-20261112"
if not exist "%APP_DIR%\UsbWebLauncher.App.exe" goto missing
if not exist "%APP_DIR%\broker\UsbWebLauncher.NativePromptBroker.exe" goto missing
if /I "%~1"=="--check" goto check
powershell.exe -NoProfile -NonInteractive -Command "if (Get-Process -Name UsbWebLauncher.App -ErrorAction SilentlyContinue) { exit 1 }"
if errorlevel 1 goto running
set "USBWEBLAUNCHER_PSBC_INPUT_ENCODING="
set "USBWEBLAUNCHER_PSBC_INPUT_TRACE="
echo Opening the manual webpage login build. Native UKey authentication is unchanged.
echo The empty second password control is focused once when the active page permits it.
echo Enter the second password and click Login yourself on the bank webpage.
start "" /D "%APP_DIR%" "%APP_DIR%\UsbWebLauncher.App.exe"
set "RESULT=%ERRORLEVEL%"
popd
exit /b %RESULT%

:check
echo Manual login application and frozen broker are present. No application started.
popd
exit /b 0

:running
echo Close the existing USB Web Launcher normally before opening this build.
popd
pause
exit /b 1

:missing
echo The manual webpage login package is not available.
popd
pause
exit /b 1
