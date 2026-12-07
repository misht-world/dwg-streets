# Собирает и устанавливает Simple Road для текущего пользователя (автозагрузка в AutoCAD 2021+).
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -NoBuild   (взять готовый dist\)
param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bundleSrc = Join-Path $root 'dist\SimpleRoad.bundle'

if (-not $NoBuild) {
    & (Join-Path $PSScriptRoot 'build-bundle.ps1')
}
if (-not (Test-Path $bundleSrc)) { throw "Bundle not found: $bundleSrc" }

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
Copy-Item $bundleSrc $target -Recurse
Write-Host "Installed: $target"
Write-Host 'Start AutoCAD and type SR_HELLO.'
