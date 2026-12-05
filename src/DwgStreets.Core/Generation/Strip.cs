using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Замкнутый контур одного элемента поперечника — основа для штриховок и площадей.
/// Смещения знаковые: слева &gt; 0, справа &lt; 0; <see cref="InnerOffset"/> — ближняя к оси граница.
/// </summary>
public sealed record Strip(
    ElementType Type,
    Side Side,
    int Index,
    double InnerOffset,
    double OuterOffset,
    Path2 Inner,
    Path2 Outer,
    Path2 Contour)
{
    /// <summary>Площадь контура, м².</summary>
    public double Area => System.Math.Abs(Contour.SignedArea);
}

/// <summary>Линия для чертежа: путь и логический слой.</summary>
public sealed record OutputCurve(Path2 Path, OutputLayer Layer, string Role);

/// <summary>Результат генерации дороги.</summary>
public sealed record RoadGeometry(
    System.Collections.Generic.IReadOnlyList<Strip> Strips,
    System.Collections.Generic.IReadOnlyList<OutputCurve> Curves,
    System.Collections.Generic.IReadOnlyList<string> Warnings);
