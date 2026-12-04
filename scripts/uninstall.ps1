# Удаляет плагин DwgStreets текущего пользователя (настройки в %APPDATA%\DwgStreets сохраняются).
$target = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\DwgStreets.bundle'
if (Test-Path $target) {
    Remove-Item $target -Recurse -Force
    Write-Host "Removed: $target"
} else {
    Write-Host 'The plug-in is not installed.'
}
