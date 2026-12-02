@echo off
rem Battery Health Recorder for Windows - launcher
rem Double-click to open the menu, or pass a command: record / show / report / install / uninstall
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0BatteryHealthRecorder.ps1" %*
if errorlevel 1 pause
