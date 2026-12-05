# DwgStreets

Плагин AutoCAD для быстрой 2D-планировки улиц по модели «ось → шаблон поперечника → участки → узлы»
(стадии ДПТ/ППТ и концепции). Без рельефа, профилей и виражей — только план.

**Статус:** этап 0 — каркас, геометрия, пикетаж. Полная спецификация — [SPEC.md](SPEC.md).

## Требования

- AutoCAD 2021–2024 (сборка `net48`) или AutoCAD 2025+ (сборка `net8`). LT не поддерживается.
- Для сборки: .NET SDK 8+ (проверено на SDK 10), Windows.

## Сборка и установка

```powershell
dotnet build DwgStreets.sln
dotnet test
powershell -ExecutionPolicy Bypass -File scripts\install.ps1   # сборка bundle + установка для текущего пользователя
```

`scripts\build-bundle.ps1` собирает `dist\DwgStreets.bundle` и архив релиза `dist\DwgStreets-v<версия>.zip`.
Версия — в `Directory.Build.props`.

## Команды (этап 0)

| Команда | Действие |
|---|---|
| `SF_HELLO` | Версия плагина и AutoCAD, проверка загрузки |
| `SF_AXIS` | Вписать радиусы кривых в вершины угла полилинии-оси (или изменить существующие) |
| `SF_STATION` | Пикет и смещение точки относительно полилинии-оси; точка по пикету |

## Структура

```
src/DwgStreets.Core/    геометрия, пикетаж, SVG-экспорт — без AutoCAD (netstandard2.0)
src/DwgStreets.Acad/    команды AutoCAD (net48 + net8.0-windows)
src/DwgStreets.UI/      WPF-палитра (заготовка)
tests/                  xUnit + SVG-снапшоты (tests/snapshots)
docs/manual-tests.md    ручные проверки в AutoCAD по этапам
```

SVG-снапшоты: при расхождении тест пишет `tests/snapshots/*.received.svg`.
Принять новые эталоны — `DWGSTREETS_ACCEPT=1 dotnet test` (PowerShell: `$env:DWGSTREETS_ACCEPT=1; dotnet test`).

## Лицензия

MIT
