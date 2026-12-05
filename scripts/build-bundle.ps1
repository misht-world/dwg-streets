# Собирает плагин, пакет dist\DwgStreets.bundle и архив релиза dist\DwgStreets-v<версия>.zip.
# Версия берётся из <Version> в Directory.Build.props.
#   powershell -ExecutionPolicy Bypass -File scripts\build-bundle.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'src\DwgStreets.Acad\DwgStreets.Acad.csproj'

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^(\d+\.\d+\.\d+)(-[0-9A-Za-z.]+)?$') { throw "Version in Directory.Build.props must be MAJOR.MINOR.PATCH[-beta.N], got '$version'" }
# В манифест AutoCAD — только числа (0.2.0), в имя архива — полная версия (0.2.0-beta.1).
$appVersion = $Matches[1]

dotnet build $proj -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

$bin = Join-Path $root 'src\DwgStreets.Acad\bin\Release'
$dist = Join-Path $root 'dist'
$bundle = Join-Path $dist 'DwgStreets.bundle'
if (Test-Path $bundle) { Remove-Item $bundle -Recurse -Force }

# Две сборки: net48 (AutoCAD 2021–2024) и net8 (AutoCAD 2025+)
$targets = @{ 'net48' = 'net48'; 'net8' = 'net8.0-windows' }
foreach ($name in $targets.Keys) {
    $contents = Join-Path $bundle "Contents\Win64\$name"
    New-Item -ItemType Directory -Force $contents | Out-Null
    $out = Join-Path $bin $targets[$name]
    Copy-Item (Join-Path $out 'DwgStreets.Acad.dll'), (Join-Path $out 'DwgStreets.Core.dll'), (Join-Path $out 'DwgStreets.UI.dll') $contents
    Copy-Item (Join-Path $out 'data') $contents -Recurse
}

# Манифест с версией проекта
$manifest = Get-Content (Join-Path $root 'bundle\PackageContents.xml') -Raw -Encoding UTF8
$manifest = $manifest -replace 'AppVersion="[^"]*"', "AppVersion=`"$appVersion`""
[IO.File]::WriteAllText((Join-Path $bundle 'PackageContents.xml'), $manifest, (New-Object Text.UTF8Encoding($false)))

# Архив релиза: bundle + скрипты установки + readme + лицензия
$stage = Join-Path $dist "DwgStreets-v$version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $bundle $stage -Recurse
Copy-Item (Join-Path $PSScriptRoot 'release\*') $stage
Copy-Item (Join-Path $root 'LICENSE') $stage
$zip = Join-Path $dist "DwgStreets-v$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
# Не Compress-Archive: в Windows PowerShell 5.1 он пишет пути с '\', которые другие распаковщики
# превращают в плоские имена файлов. Здесь записи идут с '/', как требует формат zip.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem $stage -Recurse -File) {
        $entry = $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }

Write-Host "Version: $version"
Write-Host "Bundle:  $bundle"
Write-Host "Release: $zip"
