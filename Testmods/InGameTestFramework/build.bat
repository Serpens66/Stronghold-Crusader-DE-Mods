@echo off
setlocal EnableExtensions
set "INGAMETEST_NOPAUSE=0"
set "INGAMETEST_NOINSTALL="
for %%A in (%*) do if /I "%%~A"=="/nopause" set "INGAMETEST_NOPAUSE=1"
for %%A in (%*) do if /I "%%~A"=="/noinstall" set "INGAMETEST_NOINSTALL=-NoInstall"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %INGAMETEST_NOINSTALL%
set "INGAMETEST_RESULT=%ERRORLEVEL%"
if "%INGAMETEST_NOPAUSE%"=="0" pause
exit /b %INGAMETEST_RESULT%
