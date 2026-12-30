@echo off
setlocal
rem TriNetra one-command setup from Command Prompt (Run as Administrator).
rem setup-windows.cmd DATASCRIP\benny_aziz
rem PowerShell script handles git pull and self-relaunch after updates.
if not exist "%~dp0scripts\setup-windows.ps1" (
  echo ERROR: scripts\setup-windows.ps1 not found in the repository.
  exit /b 1
)
if "%~1"=="" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\setup-windows.ps1"
) else (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\setup-windows.ps1" -ServiceAccount "%~1"
)
set "EXIT_CODE=%ERRORLEVEL%"
if not "%EXIT_CODE%"=="0" echo TriNetra setup gagal. Exit code: %EXIT_CODE%
exit /b %EXIT_CODE%
