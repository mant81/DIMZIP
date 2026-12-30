@echo off
setlocal
rem PowerShell 7 module paths hide built-in Windows PowerShell commands.
set "PSModulePath="
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build.ps1" -Distribution %*
exit /b %errorlevel%
