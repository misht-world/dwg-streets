using System;
using System.Collections.Generic;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// То, что палитре нужно от AutoCAD. Реализация — в SimpleRoad.Acad; в тестах — заглушка.
/// Выбор объектов и запись в чертёж идут через команды AutoCAD (контекст документа, Undo).
/// </summary>
public interface IPaletteHost
{
    /// <summary>Попросить пользователя указать улицу; результат придёт в <see cref="PaletteViewModel.LoadRoad"/>.</summary>
    void RequestPickRoad();

    /// <summary>
    /// Шаблон к линиям: пользователь выбирает полилинии, каждая становится улицей по шаблону (уже улица — меняет
    /// шаблон; элементы, сдвинутые осями, сохраняют положение). <paramref name="section"/> — категория улицы.
    /// </summary>
    void RequestApplyToLines(RoadTemplate template, string? section);

    /// <summary>
    /// Применить поперечник и название к выбранной в палитре улице и перестроить (один шаг Undo). Элементы,
    /// сдвинутые пользователем осями, сохраняют свои профили. После — улица перечитывается в палитру
    /// (<see cref="PaletteViewModel.LoadRoad"/>); после Undo/Redo — тоже.
    /// </summary>
    void RequestApply(string roadName, RoadTemplate template);

    /// <summary>Разделы библиотеки и ошибки чтения файлов.</summary>
    (IReadOnlyList<TemplateSection> Sections, IReadOnlyList<string> Errors) LoadLibrary();

    /// <summary>Сохранить шаблон в пользовательскую папку раздела <paramref name="sectionFolder"/>; возвращает путь к файлу.</summary>
    string SaveToLibrary(RoadTemplate template, string sectionFolder);

    /// <summary>Id шаблона, с которым SR_STREET строит новую улицу; <c>null</c> — не задан (берётся первый).</summary>
    string? LoadDefaultTemplateId();

    /// <summary>Запомнить шаблон улицы по умолчанию.</summary>
    void SaveDefaultTemplate(string templateId);

    /// <summary>Шаблоны элементов (доп. полоса, карман) и ошибки чтения файлов.</summary>
    (IReadOnlyList<ElementTemplate> Templates, IReadOnlyList<string> Errors) LoadElements();

    /// <summary>
    /// Добавить элемент: пользователь щёлкает точки у кромки проезжей части (команда SR_ADD). Доп. полоса:
    /// <paramref name="options"/> — отгоны; читаются, когда полоса создаётся (их можно поменять, пока идут щелчки).
    /// Вставка закончилась — <see cref="PaletteViewModel.EndAction"/>.
    /// </summary>
    void RequestAddElement(ElementTemplate template, ElementAddOptions? options = null);

    /// <summary>
    /// Удалить элемент <paramref name="elementId"/> выбранной улицы — как ERASE его оси (связанная площадка кармана —
    /// вместе с ним); один шаг Undo.
    /// </summary>
    void RequestDeleteElement(string elementId);

    /// <summary>Палитра вернулась от элемента к его улице («‹ улица»): дальше показывать улицу без элемента.</summary>
    void ShowStreet();

    /// <summary>Изменить элемент <paramref name="elementId"/> выбранной улицы и перестроить.</summary>
    void RequestEditElement(string elementId, Func<Street, Street> change);

    /// <summary>Изменить узел <paramref name="junctionId"/> (радиусы, повороты трамвая) и перестроить его улицы; один шаг Undo.</summary>
    void RequestJunctionEdit(string junctionId, Func<Junction, Junction> change);

    /// <summary>Добавить поворот трамвая в узле: пользователь щёлкает путь, откуда, и путь, куда (как SR_JUNCTION → Трамвай).</summary>
    void RequestTramTurn(string junctionId);

    /// <summary>Удалить узел; улицы перестраиваются без него. Один шаг Undo.</summary>
    void RequestDeleteJunction(string junctionId);

    /// <summary>Показать угол узла в чертеже (временная подсветка дуги).</summary>
    void HighlightCorner(string junctionId, string cornerKey);

    /// <summary>Показать место на чертеже (проблема из раздела «Проверки»): вид по центру точки, слой проверок включён.</summary>
    void ShowPlace(Vec2 at);
}
