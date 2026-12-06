@echo off
rem Start on the multiplayer test client before paired tests; close the window to stop it.
rem The test host can start SHCDE and stop the game for the same test run.
title SHCDE client start watcher
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Watch-ClientStartRequests.ps1"
pause
