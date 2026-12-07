using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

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
public sealed record OutputCurve(Path2 Path, OutputLayer Layer, string Role)
{
    /// <summary>Ширина линии (полоса зебры, чёрточка велопереезда), м; 0 — обычная линия.</summary>
    public double Width { get; init; }

    /// <summary>Ширина в конце (наконечник стрелки сужается до нуля); <c>null</c> — как <see cref="Width"/>.</summary>
    public double? EndWidth { get; init; }

    /// <summary>Элемент слева от линии (по ходу пути) — для заливок узла; <c>null</c> — не задан.</summary>
    public ElementType? LeftFill { get; init; }

    /// <summary>Элемент справа от линии (по ходу пути).</summary>
    public ElementType? RightFill { get; init; }

    /// <summary>
    /// Та же линия с элементами по сторонам: <paramref name="reference"/> — точка с той стороны, где элемент
    /// <paramref name="here"/>, с другой — <paramref name="there"/>.
    /// </summary>
    public OutputCurve Sided(Vec2 reference, ElementType? here, ElementType? there)
    {
        var s = Path.Length / 2;
        var left = Path.TangentAt(s).PerpLeft.Dot(reference - Path.PointAt(s)) > 0;
        return this with { LeftFill = left ? here : there, RightFill = left ? there : here };
    }
}

/// <summary>Результат генерации дороги.</summary>
public sealed record RoadGeometry(
    System.Collections.Generic.IReadOnlyList<Strip> Strips,
    System.Collections.Generic.IReadOnlyList<OutputCurve> Curves,
    System.Collections.Generic.IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Невидимые замыкания для заливок: торцы поперечных элементов (переход, велопереезд, въезд) за улицей, где их
    /// кромки уходят на территорию и висят.
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<Path2> Closures { get; init; } = System.Array.Empty<Path2>();
}
