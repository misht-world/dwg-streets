@echo off
rem Removes DwgStreets for the current user. Settings in %APPDATA%\DwgStreets are kept.
powershell -NoProfile -ExecutionPolicy Bypass -Command "$t = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\DwgStreets.bundle'; if (Test-Path $t) { Remove-Item $t -Recurse -Force; Write-Host ('Removed: ' + $t) } else { Write-Host 'DwgStreets is not installed.' }"
pause
