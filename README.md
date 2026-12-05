# DwgStreets

Плагин AutoCAD для быстрой 2D-планировки улиц по модели «ось → шаблон поперечника → участки → узлы»
(стадии ДПТ/ППТ и концепции). Без рельефа, профилей и виражей — только план.

**Статус:** этап 1 — ось + шаблон поперечника, живое перестроение, палитра. Ждёт ручной проверки в AutoCAD. Полная спецификация — [SPEC.md](SPEC.md).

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

## Команды

| Команда | Действие |
|---|---|
| `SF_ROAD` | Сделать полилинию осью улицы: шаблон из библиотеки, название → план |
| `SF_PALETTE` / `SF_TEMPLATE` | Палитра: редактор шаблона поперечника выбранной улицы |
| `SF_REBUILD` | Перестроить выбранные улицы (Enter — все) |
| `SF_HELLO` | Версия плагина и AutoCAD, проверка загрузки |
| `SF_AXIS` | Вписать радиусы кривых в вершины угла полилинии-оси (или изменить существующие) |
| `SF_STATION` | Пикет и смещение точки относительно полилинии-оси; точка по пикету |
| `SF_REGION` | Участок оси с другим шаблоном поперечника и отгонами |
| `SF_WIDEN` | Локальное уширение: полоса у оси / снаружи или шире элемент |
| `SF_STOP` | Остановка: автобусный карман или на полосе (посадочная площадка) |
| `SF_SIDEROAD` | Боковой (местный) проезд с разделительной |
| `SF_DRIVEWAY` | Примыкания проездов с прилегающих территорий: ширина, радиусы, угол, сквозной тротуар |
| `SF_EVENTS` | Список участков и событий дороги, удаление |

## Структура

```
src/DwgStreets.Core/    геометрия, пикетаж, SVG-экспорт — без AutoCAD (netstandard2.0)
src/DwgStreets.Acad/    команды AutoCAD (net48 + net8.0-windows)
src/DwgStreets.UI/      WPF-палитра (редактор шаблона)
tests/                  xUnit + SVG-снапшоты (tests/snapshots); UI.Tests рисует палитру в PNG
data/templates/         примеры шаблонов (ширины условные, не нормы)
data/layers.json        имена, цвета и типы линий слоёв
docs/decisions.md       решения, принятые без согласования
docs/manual-tests.md    ручные проверки в AutoCAD по этапам
```

SVG-снапшоты: при расхождении тест пишет `tests/snapshots/*.received.svg`.
Принять новые эталоны — `DWGSTREETS_ACCEPT=1 dotnet test` (PowerShell: `$env:DWGSTREETS_ACCEPT=1; dotnet test`).

## Лицензия

MIT
