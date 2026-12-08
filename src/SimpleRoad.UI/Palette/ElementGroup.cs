using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>Группа плиток «Добавить» — категории, как кнопки ленты (<see cref="ElementCategories"/>).</summary>
public sealed record ElementGroup(string Name, IReadOnlyList<ElementTile> Tiles)
{
    /// <summary>Группы по порядку показа.</summary>
    public static readonly string[] Order = ElementCategories.Order.Select(ElementCategories.Title).ToArray();

    /// <summary>Группа плитки по виду элемента.</summary>
    public static string Of(AttachKind kind) => ElementCategories.Title(ElementCategories.Of(kind));
}

/// <summary>
/// Параметры вставки, которые можно менять, пока она идёт (строка подсказки): у доп. полосы — отгоны. AutoCAD читает
/// их, когда полоса создаётся (после второго щелчка).
/// </summary>
public sealed class ElementAddOptions : Observable
{
    private bool _taperFirst = true;
    private bool _taperSecond = true;

    /// <summary>Отгон у первой точки (начало). У оси другой улицы или проезда отгона нет и так.</summary>
    public bool TaperFirst
    {
        get => _taperFirst;
        set => Set(ref _taperFirst, value);
    }

    /// <summary>Отгон (возврат) у второй точки (конец).</summary>
    public bool TaperSecond
    {
        get => _taperSecond;
        set => Set(ref _taperSecond, value);
    }
}
