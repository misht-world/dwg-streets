using System;
using System.Linq;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using DwgStreets.UI.Icons;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(DwgStreets.Acad.Ribbon.RibbonMenu))]

namespace DwgStreets.Acad.Ribbon;

/// <summary>
/// Вкладка ленты «DwgStreets». Создаётся при загрузке плагина (или когда лента появится)
/// и заново после смены рабочего пространства. SF_MENU — вернуть вкладку и открыть её.
/// </summary>
public sealed class RibbonMenu
{
    private const string TabId = "DWGSTREETS_TAB";

    /// <summary>Панели: заголовок и кнопки (команда, подпись, подсказка).</summary>
    private static readonly (string Title, (string Command, string Text, string Tip)[] Buttons)[] Layout =
    {
        ("Улица", new[]
        {
            ("SF_ROAD", "Улица", "Сделать полилинию осью улицы: шаблон поперечника и название"),
            ("SF_PALETTE", "Шаблон", "Палитра: редактор шаблона поперечника выбранной улицы"),
            ("SF_REBUILD", "Перестроить", "Перестроить выбранные улицы (Enter — все)"),
        }),
        ("Ось", new[]
        {
            ("SF_AXIS", "Радиусы", "Вписать радиусы кривых в вершины полилинии-оси"),
            ("SF_STATION", "Пикет", "Пикет и смещение точки; точка по пикету"),
        }),
        ("По длине", new[]
        {
            ("SF_REGION", "Участок", "Участок оси с другим шаблоном и отгонами"),
            ("SF_WIDEN", "Уширение", "Полоса у оси / снаружи или шире элемент"),
            ("SF_SIDEROAD", "Боковой\nпроезд", "Местный проезд с разделительной полосой"),
        }),
        ("Остановки и въезды", new[]
        {
            ("SF_STOP", "Остановка", "Автобусный карман или остановка на полосе"),
            ("SF_DRIVEWAY", "Примыкание", "Примыкания проездов с прилегающих территорий: щелчок — проезд"),
        }),
        ("Узлы", new[]
        {
            ("SF_JUNCTION", "Перекрёсток", "Узел улиц: сопряжения радиусами, обрезка ветвей, тротуары за углом; изменить радиусы, удалить"),
            ("SF_TURNLANE", "Поворотная\nполоса","Дополнительная полоса правого/левого поворота перед или после перекрёстка (ширина — как у соседней, 70 + 30 м)"),
        }),
        ("Список", new[]
        {
            ("SF_EVENTS", "События", "Участки и события улицы: список, удаление"),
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

    [CommandMethod("DWGSTREETS", "SF_MENU", CommandFlags.Modal)]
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

            var tab = new RibbonTab { Title = "DwgStreets", Id = TabId };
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
            AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\nDwgStreets: вкладка ленты не создана: {ex.Message}");
            return null;
        }
    }

    private static RibbonButton Button(string command, string text, string tip) => new()
    {
        Id = "DWGSTREETS_" + command,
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
