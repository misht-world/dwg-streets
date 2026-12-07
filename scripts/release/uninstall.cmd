@echo off
rem Removes Simple Road for the current user. Settings in %APPDATA%\SimpleRoad are kept.
powershell -NoProfile -ExecutionPolicy Bypass -Command "$t = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\SimpleRoad.bundle'; if (-not (Test-Path $t)) { Write-Host 'Simple Road is not installed.' } elseif (Get-Process acad -ErrorAction SilentlyContinue) { Write-Host 'Close AutoCAD first: it keeps the plug-in files locked.' } else { Remove-Item $t -Recurse -Force; Write-Host ('Removed: ' + $t) }"
pause
