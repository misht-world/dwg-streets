# Устанавливает готовый DwgStreets.bundle (лежит рядом со скриптом) для текущего пользователя.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'DwgStreets.bundle'
if (-not (Test-Path $src)) { throw "DwgStreets.bundle not found next to this script: $src" }

if (Get-Process acad -ErrorAction SilentlyContinue) {
    throw 'AutoCAD is running and keeps the plug-in files locked. Close AutoCAD and run the installer again.'
}

$plugins = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins'
$target = Join-Path $plugins 'DwgStreets.bundle'
New-Item -ItemType Directory -Force $plugins | Out-Null
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
Copy-Item $src $target -Recurse

# Файлы из скачанного архива помечены как полученные из интернета; .NET отказывается загружать такие DLL.
Get-ChildItem $target -Recurse -File | Unblock-File

Write-Host "DwgStreets installed: $target"
Write-Host 'Start AutoCAD and type SF_HELLO.'
Write-Host 'DwgStreets установлен. Запустите AutoCAD и введите SF_HELLO.'
