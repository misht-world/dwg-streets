# Установка Simple Road (бета)

Нужно: Windows, AutoCAD 2021 или новее (не LT). Права администратора не нужны — плагин ставится для текущего пользователя.

## Установка из релиза (без исходников)

1. Открыть страницу релизов: https://github.com/misht-world/dwg-streets/releases
   и у последней версии (помечена **Pre-release**) в разделе **Assets** скачать `SimpleRoad-v<версия>.zip`.
2. **Закрыть AutoCAD** — он держит файлы плагина, установщик откажется работать при запущенном AutoCAD.
3. Распаковать архив в любую папку (например, «Загрузки»). Внутри: папка `SimpleRoad.bundle`, `install.cmd`,
   `uninstall.cmd`, `README.txt`.
4. Дважды щёлкнуть `install.cmd`. Откроется окно с текстом «Simple Road установлен…» — нажать любую клавишу.
   - Если Windows покажет «Windows защитила ваш компьютер» — «Подробнее» → «Выполнить в любом случае»
     (скрипт только копирует папку плагина в `%APPDATA%\Autodesk\ApplicationPlugins` и снимает пометку «скачано из интернета»).
5. Запустить AutoCAD и открыть (или создать) чертёж **в метрах**.
6. Проверить, что плагин загрузился:
   - в командной строке — «Simple Road 0.5.0-beta.1 (…), бета-версия загружен…»;
   - на ленте — вкладка **SimpleRoad** (если её нет — ввести `SR_MENU`);
   - `SR_HELLO` — версия плагина и AutoCAD.

Обновление до новой версии — те же шаги: установщик заменит старую папку. Чертежи, сделанные прошлой версией,
открываются и при первом перестроении переводятся в новую схему автоматически.

Удаление: закрыть AutoCAD → `uninstall.cmd` из того же архива.

## Если не загрузился

- Нет сообщения и вкладки: проверить, что папка `%APPDATA%\Autodesk\ApplicationPlugins\SimpleRoad.bundle` существует
  (вставить путь в адресную строку Проводника). Если нет — повторить шаг 4.
- Сообщение об ошибке загрузки сборки: файлы помечены как скачанные. Закрыть AutoCAD и запустить `install.cmd` ещё раз
  (он снимает пометку), либо: свойства каждого `.dll` в `SimpleRoad.bundle\Contents\…` → «Разблокировать».
- Переменная AutoCAD `APPAUTOLOAD` должна разрешать загрузку из ApplicationPlugins (по умолчанию так и есть, значение 14).
- AutoCAD может спросить про загрузку из ненадёжного места (`SECURELOAD`) — ответить «Загружать всегда».

## Первый пробный чертёж

1. Нарисовать полилинию будущей оси улицы (в метрах).
2. `SR_RADII` — вписать радиусы в углы оси (по желанию).
3. `SR_STREET` — выбрать ось → сразу появится план улицы по шаблону по умолчанию и оси элементов (голубой пунктир).
4. Вторая улица — так же, чтобы оси пересекались (или вторая ось заканчивалась на первой).
5. `SR_JUNCTION` → «Создать» → первая улица → вторая → Enter → радиус → перекрёсток с закруглениями.
6. Палитра `SR_PALETTE`: библиотека шаблонов по разделам — щелчок по шаблону, выбрать линии; «Изменить поперечник…» у выбранной улицы.

7. Доп. полоса, карман, площадка остановки, боковой проезд: палитра → «Элементы» (или `SR_ADD`) → щелчки у кромки
   проезжей части. Въезд, поперечный тротуар (переход) и велопереезд — `SR_CROSSING` и `SR_DRIVEWAY` (лента «Переходы», «Въезд»).

Что проверить по пунктам — [manual-tests.md](manual-tests.md), разделы «Этап 1» … «Этап 5». Как должно выглядеть —
картинки `tests/snapshots/*.svg` в репозитории (открываются в браузере).

## Установка из исходников (для разработки)

```powershell
git clone https://github.com/misht-world/dwg-streets
cd dwg-streets
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```

Нужен .NET SDK 8+. Скрипт собирает плагин и ставит его так же, в `%APPDATA%\Autodesk\ApplicationPlugins`.

## Проверка локальной сборки (без выкладки на GitHub)

Ставится то, что лежит в рабочей папке репозитория, включая локальные коммиты, ещё не отправленные на GitHub.

1. Закрыть AutoCAD.
2. В папке репозитория: `powershell -ExecutionPolicy Bypass -File scripts\install.ps1` — сборка и установка в
   `%APPDATA%\Autodesk\ApplicationPlugins\SimpleRoad.bundle` (старая версия заменяется).
3. Запустить AutoCAD: в сообщении о загрузке среди команд есть `SR_LANE`, `SR_STOP`, `SR_CROSSING`, `SR_ARROWS`, `SR_DRIVEWAY`, на ленте — панель «Элементы».
4. Пройти [manual-tests.md](manual-tests.md), «Этап 2» … «Этап 5» (и «Этап 1», если ещё не пройден). Замечания — туда же.
5. Как должно выглядеть — `tests/snapshots/*.svg` в браузере: `street_extra_lane`, `street_pocket`,
   `street_stop_platform`, `street_side_road`, `street_driveways`, `street_cross_sidewalk`, `junction_x90`,
   `junction_side_road`, `junction_drawn_crossings`, `junction_turn_lane`, `junction_lane_after_rotation`, `axis_fillet`,
   `street_lane_into_side_road`, заливки — `fills_street`, `fills_junction_x90`, `fills_junction_tee`,
   `fills_junction_l`, `fills_junction_median`; разметка переходов — `street_cross_sidewalk`, `junction_drawn_crossings`; стрелки манёвров — `junction_lane_arrows`; полоса ОТ — `junction_bus_lane`; трамвай — `junction_tram_cross`, `junction_tram_tee`, `junction_tram_turns`, `street_tram_platform`, `street_tram_station`, `street_tram_boulevard`, `street_tram_boulevard_narrow`.
6. Автотесты (без AutoCAD): `dotnet test SimpleRoad.sln`.

Вернуть прежнюю версию: закрыть AutoCAD → `git switch --detach origin/main` → `scripts\install.ps1` →
`git switch main`. Удалить плагин совсем — `scripts\uninstall.ps1`.
