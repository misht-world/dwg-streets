using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Слот поперечника — полоса с шириной, меняющейся по длине оси (кусочно-линейно).
/// Полосы одной проезжей части — отдельные слоты с общей группой <see cref="Group"/>.
/// Слот с нулевой шириной на участке там отсутствует.
/// </summary>
public sealed class Slot
{
    internal Slot(Side side, ElementType type, int group, PiecewiseLinear width, SlotAttr attr)
    {
        Side = side;
        Type = type;
        Group = group;
        Width = width;
        Attr = attr;
    }

    public Side Side { get; }

    /// <summary>Порядок от оси наружу на своей стороне (0 — у оси).</summary>
    public int Order { get; internal set; }

    public ElementType Type { get; }

    /// <summary>Группа: элемент поперечника (полосы одной проезжей части — одна группа).</summary>
    public int Group { get; }

    /// <summary>Ширина, м, как функция расстояния от начала оси.</summary>
    public PiecewiseLinear Width { get; internal set; }

    /// <summary>Знаковое смещение внутренней (ближней к оси) границы.</summary>
    public PiecewiseLinear InnerOffset { get; internal set; } = PiecewiseLinear.Zero;

    /// <summary>Знаковое смещение внешней границы.</summary>
    public PiecewiseLinear OuterOffset { get; internal set; } = PiecewiseLinear.Zero;

    /// <summary>Элемент шаблона и (для проезжей части) полоса.</summary>
    public SlotAttr Attr { get; }

    public override string ToString() => $"{Side} #{Order} {Type} g{Group}";
}

/// <summary>Свойства слота: элемент шаблона и (для проезжей части) полоса.</summary>
public sealed record SlotAttr(TemplateElement Element, Lane? Lane, int ElementIndex);

/// <summary>
/// Поперечник по всей длине оси по шаблону дороги. Все расстояния — от начала оси.
/// Переходная форма прототипа: в SPEC v2 смещения слотов будут строиться из профилей осей элементов.
/// </summary>
public sealed class CrossSection
{
    private readonly List<string> _warnings = new();
    private readonly Dictionary<Side, List<Slot>> _slots = new() { [Side.Left] = new(), [Side.Right] = new() };
    private int _nextGroup;

    private CrossSection(double length)
    {
        Length = length;
    }

    public double Length { get; }

    public IReadOnlyList<Slot> Left => _slots[Side.Left];

    public IReadOnlyList<Slot> Right => _slots[Side.Right];

    public IReadOnlyList<Slot> On(Side side) => _slots[side];

    public IReadOnlyList<string> Warnings => _warnings;

    public static CrossSection Build(Road road, double length)
    {
        var cs = new CrossSection(length);
        cs._warnings.AddRange(road.Template.Validate());
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            cs.BuildSlots(road.Template, side);
            cs.Finish(side);
        }

        return cs;
    }

    /// <summary>
    /// Что находится в точке поперечника: слот и его свойства. <c>null</c> — за пределами улицы.
    /// </summary>
    public (Slot Slot, SlotAttr Attr)? ElementAt(double d, double offset)
    {
        var side = offset >= 0 ? Side.Left : Side.Right;
        var distance = Math.Abs(offset);
        foreach (var slot in On(side))
        {
            var inner = Math.Abs(slot.InnerOffset.At(d));
            var outer = Math.Abs(slot.OuterOffset.At(d));
            if (outer - inner > Tolerance.Eps && distance >= inner - Tolerance.Eps && distance <= outer + Tolerance.Eps)
            {
                return (slot, slot.Attr);
            }
        }

        return null;
    }

    /// <summary>Крайняя (самая дальняя от оси) проезжая часть, присутствующая на <paramref name="d"/>: её слоты.</summary>
    public IReadOnlyList<Slot> OutermostCarriagewayAt(Side side, double d)
    {
        var last = On(side).LastOrDefault(s => s.Type == ElementType.Carriageway && s.Width.At(d) > Tolerance.Eps);
        return last is null ? Array.Empty<Slot>() : On(side).Where(s => s.Group == last.Group).ToList();
    }

    private void BuildSlots(RoadTemplate template, Side side)
    {
        var elements = template.On(side);
        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            var group = _nextGroup++;
            if (element.Type == ElementType.Carriageway)
            {
                foreach (var lane in element.Lanes)
                {
                    _slots[side].Add(new Slot(side, element.Type, group, PiecewiseLinear.Constant(Math.Max(0, lane.Width)), new SlotAttr(element, lane, i)));
                }
            }
            else
            {
                _slots[side].Add(new Slot(side, element.Type, group, PiecewiseLinear.Constant(Math.Max(0, element.Width)), new SlotAttr(element, null, i)));
            }
        }
    }

    private void Finish(Side side)
    {
        var sign = side == Side.Left ? 1.0 : -1.0;
        var cumulative = PiecewiseLinear.Zero;
        var list = _slots[side];
        for (var i = 0; i < list.Count; i++)
        {
            var slot = list[i];
            slot.Order = i;
            slot.InnerOffset = cumulative * sign;
            cumulative += slot.Width;
            slot.OuterOffset = cumulative * sign;
        }
    }
}
