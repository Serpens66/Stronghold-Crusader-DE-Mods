@echo off
setlocal
pwsh.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "result=%ERRORLEVEL%"
if /i not "%~1"=="/nopause" pause
exit /b %result%
