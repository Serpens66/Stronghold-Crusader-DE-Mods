@echo off
setlocal
set "WINDOWS_MEMORY_DIAG="
for %%A in (%*) do if /I "%%~A"=="/devdiag" set "WINDOWS_MEMORY_DIAG=1"
if not defined WINDOWS_MEMORY_DIAG (
    echo Use build.bat /devdiag. This package is a diagnostic test mod.
    exit /b 1
)
set "SHCDE_DEVDIAG=1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1"
exit /b %ERRORLEVEL%
