using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Шаблон поперечника: элементы каждой стороны по порядку от оси наружу.
/// Симметричный шаблон использует левую сторону для обеих (правая игнорируется).
/// </summary>
public sealed record RoadTemplate
{
    public RoadTemplate(string id, string name, IReadOnlyList<TemplateElement> left, IReadOnlyList<TemplateElement>? right = null, bool symmetric = true)
    {
        Id = id;
        Name = name;
        Left = left;
        Right = right ?? Array.Empty<TemplateElement>();
        Symmetric = symmetric;
    }

    public string Id { get; init; }

    public string Name { get; init; }

    public IReadOnlyList<TemplateElement> Left { get; init; }

    public IReadOnlyList<TemplateElement> Right { get; init; }

    public bool Symmetric { get; init; }

    /// <summary>
    /// Минимальный радиус кривых оси, м (задаёт пользователь; <c>null</c> — не задан). <c>SR_RADII</c> предлагает его
    /// по умолчанию и предупреждает о радиусах меньше.
    /// </summary>
    public double? MinAxisRadius { get; init; }

    public IReadOnlyList<TemplateElement> On(Side side) => side == Side.Left || Symmetric ? Left : Right;

    /// <summary>Ширина стороны от оси, м.</summary>
    public double WidthOf(Side side) => On(side).Sum(e => e.TotalWidth);

    /// <summary>Полная ширина поперечника, м.</summary>
    public double TotalWidth => WidthOf(Side.Left) + WidthOf(Side.Right);

    /// <summary>Ошибки шаблона (пустой список — шаблон корректен).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
        {
            errors.Add("Не задан id шаблона.");
        }

        foreach (var side in new[] { Side.Left, Side.Right })
        {
            var name = side == Side.Left ? "слева" : "справа";
            var elements = On(side);
            for (var i = 0; i < elements.Count; i++)
            {
                var e = elements[i];
                var where = string.Format(CultureInfo.InvariantCulture, "Элемент {0} {1} ({2})", i + 1, name, e.Type);
                if (e.Type == ElementType.Carriageway)
                {
                    if (e.Lanes.Count == 0)
                    {
                        errors.Add(where + ": нет полос.");
                    }

                    if (e.Lanes.Any(l => !(l.Width > 0)))
                    {
                        errors.Add(where + ": ширина полосы должна быть больше 0.");
                    }
                }
                else if (!(e.Width > 0))
                {
                    errors.Add(where + ": ширина должна быть больше 0.");
                }

                if (e.Type == ElementType.TramBed && (e.TrackSpacing < 0 || e.TrackSpacing >= e.Width))
                {
                    errors.Add(where + ": междупутье должно быть в пределах ширины полотна.");
                }
            }
        }

        if (!(TotalWidth > 0))
        {
            errors.Add("Шаблон без элементов.");
        }

        if (MinAxisRadius is { } r && !(r > 0))
        {
            errors.Add("Минимальный радиус оси должен быть больше 0 (или не задан).");
        }

        return errors;
    }

    /// <summary>Глубокое сравнение.</summary>
    public bool SameAs(RoadTemplate other) =>
        Id == other.Id && Name == other.Name && Symmetric == other.Symmetric && MinAxisRadius == other.MinAxisRadius
        && Same(Left, other.Left) && (Symmetric || Same(Right, other.Right));

    private static bool Same(IReadOnlyList<TemplateElement> a, IReadOnlyList<TemplateElement> b) =>
        a.Count == b.Count && a.Zip(b, (x, y) => x.SameAs(y)).All(v => v);
}
