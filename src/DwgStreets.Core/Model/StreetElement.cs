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

    /// <summary>
    /// Огибать: внешние элементы отходят ровно настолько, чтобы обойти элемент, с плавными переходами
    /// длиной <see cref="StreetElement.BendLength"/> (площадка остановки).
    /// </summary>
    Wrap,
}

/// <summary>
/// Присоединённый элемент: лежит от кромки проезжей части наружу и расширяет её (SPEC v2 §3.4).
/// </summary>
public enum AttachKind
{
    /// <summary>Дополнительная полоса: отгон — полная ширина — возврат.</summary>
    ExtraLane,

    /// <summary>Остановочный карман: заезд — площадка — выезд.</summary>
    Pocket,

    /// <summary>Посадочная площадка остановки у кромки (за карманом, если он есть): прямоугольник, соседи огибают.</summary>
    Platform,

    /// <summary>
    /// Боковой проезд (SPEC v2 §3.4, §4): съезд под углом от крайней кромки, островок, проезжая часть, въезд.
    /// Профиль — внешняя кромка проезда от кромки (островок + проезжая часть), ширина проезжей части — у элемента.
    /// </summary>
    SideRoad,
}

/// <summary>
/// Продольный элемент улицы на своей вспомогательной оси (SPEC v2 §2.2). <see cref="Profile"/> — смещение оси элемента
/// от основной кромки проезжей части своей стороны, наружу — плюс. У присоединённого элемента (<see cref="Attach"/>)
/// профиль — его ширина по длине: внутренняя кромка — кромка проезжей части в этом месте, внешняя — на ширине.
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

    /// <summary>Длина перехода внешних элементов при огибании (<see cref="NeighborMode.Wrap"/>), м.</summary>
    public double BendLength { get; init; } = ElementTemplate.DefaultBendLength;

    /// <summary>Присоединённый элемент (доп. полоса, карман); <c>null</c> — обычный продольный.</summary>
    public AttachKind? Attach { get; init; }

    public bool IsAttached => Attach is not null;

    /// <summary>
    /// Где ось присоединённого элемента в долях ширины от внутренней кромки: 0 — внутренняя кромка, ½ — центр,
    /// 1 — внешняя (лево/право — по ходу основной оси).
    /// </summary>
    public double OutwardFraction => Attach == AttachKind.SideRoad ? 1 : Justification switch
    {
        Justification.Center => 0.5,
        Justification.Left => Side == Side.Left ? 1 : 0,
        _ => Side == Side.Left ? 0 : 1,
    };

    /// <summary>
    /// Сдвиг оси присоединённого элемента от точки «доля ширины», наружу — плюс: у бокового проезда ось — по центру
    /// его проезжей части, на половину ширины внутрь от внешней кромки.
    /// </summary>
    public double AxisShift => Attach == AttachKind.SideRoad ? -Element.TotalWidth / 2 : 0;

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
