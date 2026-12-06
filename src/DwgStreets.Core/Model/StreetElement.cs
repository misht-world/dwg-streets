using DwgStreets.Core.Geometry;

namespace DwgStreets.Core.Model;

/// <summary>Положение оси элемента: по левой кромке, по центру, по правой кромке (лево/право — по ходу основной оси).</summary>
public enum Justification
{
    Left,
    Center,
    Right,
}

/// <summary>Поведение соседей, когда элемент расширяет проезжую часть (SPEC v2 §3.2).</summary>
public enum NeighborMode
{
    /// <summary>Сдвигать внешние элементы.</summary>
    Displace,

    /// <summary>Занимать газон, внешние элементы на месте.</summary>
    FillGreen,
}

/// <summary>
/// Продольный элемент улицы на своей вспомогательной оси (SPEC v2 §2.2). <see cref="Profile"/> — смещение оси элемента
/// от основной кромки проезжей части своей стороны, наружу — плюс.
/// </summary>
public sealed record StreetElement
{
    public StreetElement(string id, Side side, TemplateElement element, OffsetProfile profile)
    {
        Id = id;
        Side = side;
        Element = element;
        Profile = profile;
    }

    /// <summary>Id элемента в пределах улицы.</summary>
    public string Id { get; init; }

    public Side Side { get; init; }

    /// <summary>Тип, ширина и свойства элемента (как в шаблоне).</summary>
    public TemplateElement Element { get; init; }

    /// <summary>Смещение оси от основной кромки проезжей части, наружу — плюс.</summary>
    public OffsetProfile Profile { get; init; }

    public Justification Justification { get; init; } = Justification.Center;

    public NeighborMode Neighbors { get; init; } = NeighborMode.Displace;

    /// <summary>Handle полилинии вспомогательной оси.</summary>
    public string? AxisHandle { get; init; }

    public ElementType Type => Element.Type;

    public double Width => Element.Width;

    /// <summary>
    /// Внутренняя и внешняя кромки элемента от основной кромки наружу при смещении оси <paramref name="axis"/>.
    /// </summary>
    public (double Inner, double Outer) Extent(double axis)
    {
        var w = Width;

        // «Влево по ходу» — наружу слева и к оси справа.
        var leftIsOutward = Side == Side.Left;
        return Justification switch
        {
            Justification.Center => (axis - (w / 2), axis + (w / 2)),
            Justification.Left => leftIsOutward ? (axis - w, axis) : (axis, axis + w),
            _ => leftIsOutward ? (axis, axis + w) : (axis - w, axis),
        };
    }

    /// <summary>Сдвиг оси относительно центра элемента, наружу — плюс.</summary>
    public double AxisFromCenter
    {
        get
        {
            var (inner, outer) = Extent(0);
            return -(inner + outer) / 2;
        }
    }
}
