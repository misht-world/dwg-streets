# Удаляет плагин DwgStreets текущего пользователя (настройки в %APPDATA%\DwgStreets сохраняются).
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\DwgStreets.bundle'
if (-not (Test-Path $target)) {
    Write-Host 'The plug-in is not installed.'
    return
}

# Пока AutoCAD запущен, загруженные DLL заблокированы и удалить их нельзя.
if (Get-Process acad -ErrorAction SilentlyContinue) {
    throw 'AutoCAD is running and keeps the plug-in files locked. Close AutoCAD and run the uninstaller again.'
}

Remove-Item $target -Recurse -Force
Write-Host "Removed: $target"
