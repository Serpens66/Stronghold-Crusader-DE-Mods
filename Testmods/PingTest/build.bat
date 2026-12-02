@echo off
setlocal EnableExtensions
cd /d "%~dp0"
for %%A in (%*) do (
  if /I not "%%~A"=="/nopause" if /I not "%%~A"=="/noinstall" exit /b 2
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Build.ps1"
exit /b %ERRORLEVEL%
