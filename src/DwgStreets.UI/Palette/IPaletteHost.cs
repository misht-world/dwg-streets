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

    /// <summary>
    /// Применить шаблон к текущей оси (создать улицу, если её нет) и перестроить. Элементы, сдвинутые
    /// пользователем осями, сохраняют свои профили.
    /// </summary>
    void RequestApply(string roadName, RoadTemplate template);

    /// <summary>Шаблоны библиотеки и ошибки чтения файлов.</summary>
    (IReadOnlyList<RoadTemplate> Templates, IReadOnlyList<string> Errors) LoadLibrary();

    /// <summary>Сохранить шаблон в пользовательскую библиотеку; возвращает путь к файлу.</summary>
    string SaveToLibrary(RoadTemplate template);

    /// <summary>Id шаблона, с которым DS_STREET строит новую улицу; <c>null</c> — не задан (берётся первый).</summary>
    string? LoadDefaultTemplateId();

    /// <summary>Запомнить шаблон улицы по умолчанию.</summary>
    void SaveDefaultTemplate(string templateId);
}
