using System;
using System.Linq;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using SimpleRoad.UI.Icons;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Ribbon.RibbonMenu))]

namespace SimpleRoad.Acad.Ribbon;

/// <summary>
/// Вкладка ленты «Simple Road». Создаётся при загрузке плагина (или когда лента появится)
/// и заново после смены рабочего пространства. SR_MENU — вернуть вкладку и открыть её.
/// </summary>
public sealed class RibbonMenu
{
    private const string TabId = "SIMPLEROAD_TAB";

    /// <summary>Панели: заголовок и кнопки (команда, подпись, подсказка).</summary>
    private static readonly (string Title, (string Command, string Text, string Tip)[] Buttons)[] Layout =
    {
        ("Улица", new[]
        {
            ("SR_STREET", "Улица", "Нарисовать ось улицы (как полилинию) или выбрать готовую — улица по шаблону по умолчанию"),
            ("SR_PALETTE", "Библиотека", "Палитра: библиотека шаблонов (щелчок — шаблон к линиям) и выбранная улица"),
            ("SR_REBUILD", "Перестроить", "Перестроить выбранные улицы (Enter — все)"),
            ("SR_AXES", "Оси", "Показать / скрыть оси элементов улиц"),
        }),
        ("Элементы", new[]
        {
            ("SR_LANE", "Полосы", "Доп. полоса, боковой проезд, полоса ОТ (начало и конец у кромки), карман (начало заезда)"),
            ("SR_STOP", "Остановки", "Остановка (карман с площадкой), площадка (её начало), платформа трамвая"),
            ("SR_CROSSING", "Переходы", "Поперечный тротуар (переход) или велопереезд: начало и конец оси поперёк улицы"),
            ("SR_ARROWS", "Стрелки", "Стрелки манёвров: линия поперёк полос, стрелки встают хвостом на неё"),
            ("SR_DRIVEWAY", "Въезд", "Въезд с территории: точка у кромки, затем конец или «Граница» — контур участка"),
        }),
        ("Ось", new[]
        {
            ("SR_RADII", "Радиусы", "Вписать радиусы кривых в вершины полилинии-оси"),
        }),
        ("Узлы", new[]
        {
            ("SR_JUNCTION", "Перекрёсток", "Узел улиц: сопряжения радиусами, обрезка ветвей, тротуары за углом; изменить радиусы, удалить"),
            ("SR_AUTOJUNCTION", "Авто", "Автоматические перекрёстки на пересечениях осей улиц: включить / выключить (по умолчанию включены)"),
        }),
        ("Проверки", new[]
        {
            ("SR_CHECK", "Проверить", "Перестроить все улицы и показать проблемы: «!» — предупреждение, «i» — обрыв; номер — показать место"),
            ("SR_CHECKCLEAR", "Скрыть маркеры", "Скрыть маркеры проверок (слой не печатается)"),
        }),
    };

    private static bool _attached;

    /// <summary>Подключить вкладку: сейчас, если лента уже есть, иначе — когда появится.</summary>
    public static void Attach()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        if (ComponentManager.Ribbon is not null)
        {
            Ensure();
        }
        else
        {
            ComponentManager.ItemInitialized += OnItemInitialized;
        }

        // Смена рабочего пространства пересоздаёт ленту без наших вкладок.
        AcApp.SystemVariableChanged += (_, e) =>
        {
            if (string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase))
            {
                Ensure();
            }
        };
    }

    [CommandMethod("SIMPLEROAD", "SR_MENU", CommandFlags.Modal)]
    public void Menu()
    {
        var tab = Ensure();
        if (tab is not null)
        {
            tab.IsActive = true;
        }
        else
        {
            AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nЛента недоступна (включите её командой RIBBON).");
        }
    }

    private static void OnItemInitialized(object? sender, RibbonItemEventArgs e)
    {
        if (ComponentManager.Ribbon is null)
        {
            return;
        }

        ComponentManager.ItemInitialized -= OnItemInitialized;
        Ensure();
    }

    /// <summary>Добавить вкладку, если её нет. Ошибки ленты не мешают работе команд.</summary>
    private static RibbonTab? Ensure()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon is null)
        {
            return null;
        }

        try
        {
            var existing = ribbon.Tabs.FirstOrDefault(t => t.Id == TabId);
            if (existing is not null)
            {
                return existing;
            }

            var tab = new RibbonTab { Title = "Simple Road", Id = TabId };
            foreach (var (title, buttons) in Layout)
            {
                var source = new RibbonPanelSource { Title = title };
                foreach (var (command, text, tip) in buttons)
                {
                    source.Items.Add(Button(command, text, tip));
                }

                tab.Panels.Add(new RibbonPanel { Source = source });
            }

            ribbon.Tabs.Add(tab);
            return tab;
        }
        catch (System.Exception ex)
        {
            AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\nSimple Road: вкладка ленты не создана: {ex.Message}");
            return null;
        }
    }

    private static RibbonButton Button(string command, string text, string tip) => new()
    {
        Id = "SIMPLEROAD_" + command,
        Text = text,
        ShowText = true,
        ShowImage = true,
        Size = RibbonItemSize.Large,
        Orientation = System.Windows.Controls.Orientation.Vertical,
        LargeImage = CommandIcons.Bitmap(command, 32),
        Image = CommandIcons.Bitmap(command, 16),
        CommandParameter = command,
        CommandHandler = Handler.Instance,
        ToolTip = new RibbonToolTip { Title = text.Replace("\n", " "), Content = tip, Command = command },
    };

    /// <summary>Нажатие кнопки: прервать текущую команду и запустить нужную.</summary>
    private sealed class Handler : ICommand
    {
        public static readonly Handler Instance = new();

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
            var command = parameter switch
            {
                RibbonCommandItem item => item.CommandParameter as string,
                string s => s,
                _ => null,
            };
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (command is not null && doc is not null)
            {
                doc.SendStringToExecute("\x1B\x1B_" + command + " ", true, false, true);
            }
        }
    }
}
