@echo off
setlocal
set "SHCDE_DEVDIAG="
for %%A in (%*) do if /I "%%~A"=="/devdiag" set "SHCDE_DEVDIAG=1"
if not defined SHCDE_DEVDIAG (
    echo Use build.bat /devdiag.
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1"
exit /b %ERRORLEVEL%
