# DwgStreets

Плагин AutoCAD для быстрой 2D-планировки улиц (стадии ДПТ/ППТ и концепции). Без рельефа, профилей и виражей — только план.

**Статус:** переход на SPEC v2 — модель «каждый элемент улицы — своя вспомогательная ось, газон — заполнение
промежутков», без пикетов в интерфейсе. В `main` идёт этап 0–1; прототип по SPEC v1 (участки и события по ПК,
релиз `0.4.0-beta.2`) — в ветке `v1-prototype`. Ревизия прототипа — [docs/v2-revision.md](docs/v2-revision.md).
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
Версия — в `Directory.Build.props` (`0.4.0-beta.2`; в манифест AutoCAD идёт числовая часть).

## Как запустить для проверки

1. Закрыть AutoCAD (он держит файлы плагина).
2. В папке репозитория: `powershell -ExecutionPolicy Bypass -File scripts\install.ps1` — сборка и установка
   в `%APPDATA%\Autodesk\ApplicationPlugins\DwgStreets.bundle` (автозагрузка, NETLOAD не нужен).
   Без исходников: распаковать `DwgStreets-v<версия>.zip` и запустить `install.cmd`.
3. Запустить AutoCAD, открыть чертёж в метрах. В командной строке — «DwgStreets 0.4.0-beta.2 … загружен»,
   на ленте — вкладка **DwgStreets** (если её нет — `DS_MENU`).
4. Начертить полилинию оси → `DS_RADII` (радиусы) → `DS_STREET` (улица по шаблону по умолчанию) → тянуть оси
   элементов (голубой пунктир). Другой шаблон — из библиотеки в палитре: щелчок по плитке → выбрать линии.
   Что проверять — [docs/manual-tests.md](docs/manual-tests.md), как должно выглядеть — `tests/snapshots/*.svg`.

Удаление: `scripts\uninstall.ps1` (или `uninstall.cmd` из архива).

## Выпуск версии

Поднять `<Version>` в `Directory.Build.props`, дописать [CHANGELOG.md](CHANGELOG.md), `scripts\build-bundle.ps1`,
тег `vX.Y.Z[-beta.N]`, релиз на GitHub с архивом (бета — как pre-release).

## Команды

| Команда | Действие |
|---|---|
| `DS_STREET` | Полилиния → улица по шаблону по умолчанию, без вопросов; оси элементов на слое `DS_AXES` |
| `DS_PALETTE` / `DS_TEMPLATE` | Палитра: библиотека шаблонов по разделам (щелчок — шаблон к линиям, ☆ — по умолчанию), выбранная улица |
| `DS_AXES` | Показать / скрыть оси элементов |
| `DS_ADD` | Доп. полоса (две точки у кромки), остановочный карман (точка начала заезда), площадка остановки (точка начала), боковой проезд (начало съезда и конец въезда) |
| `DS_CROSS` | Въезд с территории (точка у кромки, затем конец или «Граница» — контур участка), поперечный тротуар — переход или велопереезд (начало и конец оси поперёк улицы) |
| `DS_REBUILD` | Перестроить выбранные улицы (Enter — все) |
| `DS_HELLO` | Версия плагина и AutoCAD, проверка загрузки |
| `DS_MENU` | Вернуть и открыть вкладку ленты «DwgStreets» |
| `DS_RADII` | Вписать радиусы кривых в вершины угла полилинии-оси (или изменить существующие) |
| `DS_JUNCTION` | Перекрёсток: создать (улицы + радиус), изменить радиусы (общий / отдельного угла), удалить |

## Структура

```
src/DwgStreets.Core/    геометрия, генерация, SVG-экспорт — без AutoCAD (netstandard2.0)
src/DwgStreets.Acad/    команды AutoCAD (net48 + net8.0-windows)
src/DwgStreets.UI/      WPF-палитра (шаблон), значки ленты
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
