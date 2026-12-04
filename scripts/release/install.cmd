@echo off
rem Installs DwgStreets for the current user (AutoCAD 2021+). Double-click to run.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
pause
