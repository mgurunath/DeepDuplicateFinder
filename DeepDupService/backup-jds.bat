@echo off
powershell -ExecutionPolicy Bypass -File "%~dp0backup-jds.ps1" -Mode backup
pause
