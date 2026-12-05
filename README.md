# DwgStreets

Плагин AutoCAD для быстрой 2D-планировки улиц по модели «ось → шаблон поперечника → участки → узлы»
(стадии ДПТ/ППТ и концепции). Без рельефа, профилей и виражей — только план.

**Статус:** бета `0.4.0-beta.1` — ось + шаблон поперечника, участки с отгонами, уширения, остановки, боковые проезды,
примыкания проездов, перекрёстки в одном уровне, правка событий в палитре, вкладка ленты. Проверяется в AutoCAD.
**Установка — [docs/install.md](docs/install.md).** Полная спецификация — [SPEC.md](SPEC.md), изменения — [CHANGELOG.md](CHANGELOG.md).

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
Версия — в `Directory.Build.props` (`0.4.0-beta.1`; в манифест AutoCAD идёт числовая часть).

## Как запустить для проверки

1. Закрыть AutoCAD (он держит файлы плагина).
2. В папке репозитория: `powershell -ExecutionPolicy Bypass -File scripts\install.ps1` — сборка и установка
   в `%APPDATA%\Autodesk\ApplicationPlugins\DwgStreets.bundle` (автозагрузка, NETLOAD не нужен).
   Без исходников: распаковать `DwgStreets-v<версия>.zip` и запустить `install.cmd`.
3. Запустить AutoCAD, открыть чертёж в метрах. В командной строке — «DwgStreets 0.4.0-beta.1 … загружен»,
   на ленте — вкладка **DwgStreets** (если её нет — `SF_MENU`).
4. Начертить полилинию оси → `SF_AXIS` (радиусы) → `SF_ROAD` (шаблон) → дальше кнопки вкладки.
   Что проверять — [docs/manual-tests.md](docs/manual-tests.md), как должно выглядеть — `tests/snapshots/*.svg`.

Удаление: `scripts\uninstall.ps1` (или `uninstall.cmd` из архива).

## Выпуск версии

Поднять `<Version>` в `Directory.Build.props`, дописать [CHANGELOG.md](CHANGELOG.md), `scripts\build-bundle.ps1`,
тег `vX.Y.Z[-beta.N]`, релиз на GitHub с архивом (бета — как pre-release).

## Команды

| Команда | Действие |
|---|---|
| `SF_ROAD` | Сделать полилинию осью улицы: шаблон из библиотеки, название → план |
| `SF_PALETTE` / `SF_TEMPLATE` | Палитра: шаблон поперечника; участки и события — правка полей с перестроением |
| `SF_REBUILD` | Перестроить выбранные улицы (Enter — все) |
| `SF_HELLO` | Версия плагина и AutoCAD, проверка загрузки |
| `SF_MENU` | Вернуть и открыть вкладку ленты «DwgStreets» |
| `SF_AXIS` | Вписать радиусы кривых в вершины угла полилинии-оси (или изменить существующие) |
| `SF_STATION` | Пикет и смещение точки относительно полилинии-оси; точка по пикету |
| `SF_REGION` | Участок оси с другим шаблоном поперечника и отгонами |
| `SF_WIDEN` | Локальное уширение: полоса у оси / снаружи или шире элемент |
| `SF_STOP` | Остановка: типовая, автобусный карман или на полосе (посадочная площадка) |
| `SF_TURNLANE` | Поворотная полоса перед или после перекрёстка (типовая 70 + 30 м) |
| `SF_SIDEROAD` | Боковой (местный) проезд: типовой (полоса маневрирования / у перекрёстка) или с отгонами |
| `SF_DRIVEWAY` | Примыкания проездов с прилегающих территорий: ширина, радиусы, угол, сквозной тротуар |
| `SF_EVENTS` | Список участков и событий дороги, удаление |
| `SF_JUNCTION` | Перекрёсток: создать (улицы + радиус), изменить радиусы (общий / отдельного угла), удалить |

## Структура

```
src/DwgStreets.Core/    геометрия, пикетаж, SVG-экспорт — без AutoCAD (netstandard2.0)
src/DwgStreets.Acad/    команды AutoCAD (net48 + net8.0-windows)
src/DwgStreets.UI/      WPF-палитра (шаблон, участки и события), значки ленты
tests/                  xUnit + SVG-снапшоты (tests/snapshots); UI.Tests рисует палитру в PNG
data/templates/         примеры шаблонов (ширины условные, не нормы)
data/layers.json        имена, цвета и типы линий слоёв
data/presets.json       типовые элементы (остановка, поворотная полоса, боковой проезд)
docs/decisions.md       решения, принятые без согласования
docs/manual-tests.md    ручные проверки в AutoCAD по этапам
docs/install.md         установка беты для проверки
```

SVG-снапшоты: при расхождении тест пишет `tests/snapshots/*.received.svg`.
Принять новые эталоны — `DWGSTREETS_ACCEPT=1 dotnet test` (PowerShell: `$env:DWGSTREETS_ACCEPT=1; dotnet test`).

## Лицензия

MIT
