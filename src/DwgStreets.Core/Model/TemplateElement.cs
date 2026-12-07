using System;
using System.Collections.Generic;
using System.Linq;

namespace DwgStreets.Core.Model;

/// <summary>
/// Элемент шаблона поперечника. Для проезжей части ширина — сумма полос, <see cref="Width"/> не используется.
/// </summary>
public sealed record TemplateElement
{
    public TemplateElement(ElementType type, double width = 0, IReadOnlyList<Lane>? lanes = null, bool bidirectional = false, double trackSpacing = 0)
    {
        Type = type;
        Width = width;
        Lanes = lanes ?? Array.Empty<Lane>();
        Bidirectional = bidirectional;
        TrackSpacing = trackSpacing;
    }

    public ElementType Type { get; init; }

    /// <summary>Ширина, м (кроме проезжей части).</summary>
    public double Width { get; init; }

    /// <summary>Полосы проезжей части — от оси наружу.</summary>
    public IReadOnlyList<Lane> Lanes { get; init; }

    /// <summary>Велодорожка двустороннего движения (рисуется осевая).</summary>
    public bool Bidirectional { get; init; }

    /// <summary>Трамвайное полотно: расстояние между осями путей, м. 0 — один путь по центру.</summary>
    public double TrackSpacing { get; init; }

    /// <summary>Полная ширина элемента, м.</summary>
    public double TotalWidth => Type == ElementType.Carriageway ? Lanes.Sum(l => l.Width) : Width;

    public static TemplateElement Carriageway(params Lane[] lanes) => new(ElementType.Carriageway, lanes: lanes);

    public static TemplateElement Of(ElementType type, double width) => new(type, width);

    /// <summary>
    /// Ширина обособленного трамвайного полотна на два пути, м. ⚠ Предложено Claude, принято пользователем 2026-12-07
    /// («прими что-то»), не сверено с нормами.
    /// </summary>
    public const double TramBedWidth = 7.5;

    /// <summary>Расстояние между осями трамвайных путей, м. ⚠ Как <see cref="TramBedWidth"/>.</summary>
    public const double TramTrackSpacing = 3.2;

    /// <summary>
    /// Трамвайное полотно на два пути: сбоку — во всю ширину; у оси (<paramref name="atAxis"/>) — половина на каждую
    /// сторону, пути по обе стороны оси.
    /// </summary>
    public static TemplateElement TramBed(bool atAxis = false) =>
        new(ElementType.TramBed, atAxis ? TramBedWidth / 2 : TramBedWidth, trackSpacing: TramTrackSpacing);

    /// <summary>Глубокое сравнение (record сравнивает список полос по ссылке).</summary>
    public bool SameAs(TemplateElement other) =>
        Type == other.Type && Width.Equals(other.Width) && Bidirectional == other.Bidirectional
        && TrackSpacing.Equals(other.TrackSpacing) && Lanes.SequenceEqual(other.Lanes);
}
