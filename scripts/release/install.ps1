# Устанавливает готовый SimpleRoad.bundle (лежит рядом со скриптом) для текущего пользователя.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'SimpleRoad.bundle'
if (-not (Test-Path $src)) { throw "SimpleRoad.bundle not found next to this script: $src" }

if (Get-Process acad -ErrorAction SilentlyContinue) {
    throw 'AutoCAD is running and keeps the plug-in files locked. Close AutoCAD and run the installer again.'
}

$plugins = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins'
$target = Join-Path $plugins 'SimpleRoad.bundle'
New-Item -ItemType Directory -Force $plugins | Out-Null
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
# Прежнее имя плагина (DwgStreets): старый пакет удаляется, иначе AutoCAD загрузит оба.
$legacy = Join-Path $plugins 'DwgStreets.bundle'
if (Test-Path $legacy) { Remove-Item $legacy -Recurse -Force; Write-Host "Removed the old DwgStreets plug-in: $legacy" }
Copy-Item $src $target -Recurse

# Файлы из скачанного архива помечены как полученные из интернета; .NET отказывается загружать такие DLL.
Get-ChildItem $target -Recurse -File | Unblock-File

Write-Host "Simple Road installed: $target"
Write-Host 'Start AutoCAD and type SR_HELLO.'
Write-Host 'Simple Road установлен. Запустите AutoCAD и введите SR_HELLO.'
