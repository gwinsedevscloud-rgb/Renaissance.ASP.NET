@echo off
REM Double-click this file to start MedReach as an outreach LAN server.
title MedReach LAN server
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-lan.ps1" %*
if errorlevel 1 (
  echo.
  echo MedReach LAN failed to start. See the message above.
  pause
)
