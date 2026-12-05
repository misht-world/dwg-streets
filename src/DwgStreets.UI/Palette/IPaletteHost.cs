using System.Collections.Generic;
using DwgStreets.Core.Model;

namespace DwgStreets.UI.Palette;

/// <summary>
/// То, что палитре нужно от AutoCAD. Реализация — в DwgStreets.Acad; в тестах — заглушка.
/// Выбор оси и применение идут через команды AutoCAD (контекст документа, Undo).
/// </summary>
public interface IPaletteHost
{
    /// <summary>Попросить пользователя указать ось; результат придёт в <see cref="TemplateEditorViewModel.LoadRoad"/>.</summary>
    void RequestPickRoad();

    /// <summary>Применить шаблон к текущей оси (создать дорогу, если её нет) и перестроить.</summary>
    void RequestApply(string roadName, RoadTemplate template);

    /// <summary>Записать участки и события текущей дороги и перестроить (вкладка «Участки и события»).</summary>
    void RequestApplyEvents(IReadOnlyList<Region> regions, IReadOnlyList<RoadEvent> events);

    /// <summary>Показать на плане участок оси между пикетами.</summary>
    void RequestShow(double fromStation, double toStation);

    /// <summary>Шаблоны библиотеки и ошибки чтения файлов.</summary>
    (IReadOnlyList<RoadTemplate> Templates, IReadOnlyList<string> Errors) LoadLibrary();

    /// <summary>Сохранить шаблон в пользовательскую библиотеку; возвращает путь к файлу.</summary>
    string SaveToLibrary(RoadTemplate template);
}
