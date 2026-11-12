@echo off
setlocal
title USB Web Launcher - Local Input Lab
pushd "%~dp0..\.."
if errorlevel 1 exit /b 1
set "DOTNET_EXE=%ProgramFiles%\dotnet\dotnet.exe"
if not exist "%DOTNET_EXE%" goto missing
if not exist "tests\UsbWebLauncher.Tests\bin\Debug\net8.0-windows10.0.19041.0\UsbWebLauncher.Tests.dll" goto missing
set "DOTNET_CLI_HOME=%CD%\.dotnet-home"
set "PATH=%ProgramFiles%\dotnet;%PATH%"
set "USB_WEB_LAUNCHER_RUN_INPUT_LAB=1"
set "USB_WEB_LAUNCHER_INPUT_LAB_WAIT_FOR_START=1"
if /I "%~1"=="--check" goto check
echo Local synthetic input test only. No bank or saved PIN is used.
echo Close USB Web Launcher before continuing.
echo In the test window, click Start local test once.
echo Then leave the mouse and keyboard untouched until that window closes.
echo.
"%DOTNET_EXE%" test tests/UsbWebLauncher.Tests/UsbWebLauncher.Tests.csproj --no-build --no-restore -p:ResolveLocalProductVersion=false --filter "FullyQualifiedName~SyntheticPage_ComparesLegacyKeyEvents" --logger "console;verbosity=detailed" --logger trx --results-directory "artifacts\input-lab\manual"
set "RESULT=%ERRORLEVEL%"
echo.
echo Test exit code: %RESULT%
echo Results: %CD%\artifacts\input-lab\manual
popd
pause
exit /b %RESULT%

:check
"%DOTNET_EXE%" --version
set "RESULT=%ERRORLEVEL%"
popd
exit /b %RESULT%

:missing
echo The .NET SDK or compiled local test assembly was not found.
popd
pause
exit /b 1
