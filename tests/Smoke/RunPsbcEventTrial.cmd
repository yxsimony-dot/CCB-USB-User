@echo off
setlocal
echo The bank input trial is retired. Opening the manual webpage login entry instead.
call "%~dp0RunPsbcManualLogin.cmd" %*
exit /b %ERRORLEVEL%
