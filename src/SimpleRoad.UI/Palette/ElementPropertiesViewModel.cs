using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// Плитка шаблона элемента (доп. полоса, карман): щелчок — указать точки в чертеже. Неподходящая для выбранной улицы
/// плитка приглушена, причина — в подсказке (<see cref="Reason"/>).
/// </summary>
public sealed class ElementTile : Observable
{
    private string? _reason;

    public ElementTile(ElementTemplate template)
    {
        Template = template;
    }

    public ElementTemplate Template { get; }

    public string Name => Template.Name;

    /// <summary>Почему элемент нельзя добавить на выбранную улицу; <c>null</c> — можно.</summary>
    public string? Reason
    {
        get => _reason;
        set
        {
            if (Set(ref _reason, value))
            {
                Raise(nameof(IsAvailable));
                Raise(nameof(ToolTipText));
            }
        }
    }

    public bool IsAvailable => _reason is null;

    /// <summary>Подсказка плитки: причина недоступности или описание.</summary>
    public string ToolTipText => _reason ?? Tip;

    public string Tip => Template.Kind == AttachKind.Stop && Template.Pocket is { } p && Template.Platform is { } q
        ? string.Format(CultureInfo.InvariantCulture, "{0}: карман {1:0.##} м ({2:0.#} / {3:0.#} / {4:0.#} м) и площадка {5:0.##} × {6:0.#} м на его стоянке — связаны: площадка следует за карманом и удаляется с ним\nЩелчок — точка у кромки: начало заезда", Template.Name, p.Width, p.TaperIn, p.Length ?? 0, p.TaperOut, q.Width, q.Length ?? 0)
        : Template.Kind == AttachKind.BikeCrossing
        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} м, скругления R {2:0.#} м у велодорожки; через проезжую часть и тротуар — пунктир\nЩелчок — начало и конец оси поперёк улицы", Template.Name, Template.Width, Template.CornerRadius)
        : Template.Kind == AttachKind.Arrows
        ? string.Format(CultureInfo.InvariantCulture, "{0}: на каждой полосе стрелка по ходу движения; манёвры — по перекрёстку впереди, правка — в свойствах линии\nЩелчок — начало и конец линии поперёк полос", Template.Name)
        : Template.Kind == AttachKind.CrossSidewalk
        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} м, фаски {2:0.#} м у тротуара; через проезжую часть — переход пунктиром\nЩелчок — начало и конец оси поперёк улицы", Template.Name, Template.Width, Template.Cut)
        : Template.Kind == AttachKind.Driveway
        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} м, {2}\nЩелчок — точка у кромки (место), затем конец или «Граница» — контур участка", Template.Name, Template.Width, Template.Corners == CornerKind.Cut ? string.Format(CultureInfo.InvariantCulture, "срезы {0:0.#} × {0:0.#} м", Template.Cut) : string.Format(CultureInfo.InvariantCulture, "R {0:0.#} м", Template.CornerRadius))
        : Template.Kind == AttachKind.SideRoad
        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} м, островок {2:0.##} м, отворот {3:0}°\nЩелчок — две точки у кромки: начало съезда и конец въезда; тротуар и велодорожка огибают", Template.Name, Template.Width, Template.Island, 180 - Template.TurnoutAngle)
        : Template.Kind == AttachKind.ExtraLane
        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} м, отгоны {2:0.#} / {3:0.#} м (снять — в строке подсказки, пока ставите)\nЩелчок — две точки у кромки: начало и конец; точка на оси другой улицы или бокового проезда — без отгона", Template.Name, Template.Width, Template.TaperIn, Template.TaperOut)
        : Template.Kind == AttachKind.TramPlatform
        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} × {2:0.#} м между трамвайным полотном и проезжей частью; проезжая часть и всё снаружи отгибаются плавно — радиус не меньше минимального радиуса шаблона (не задан — 40 м)\nЩелчок — на полотне со стороны платформы: её начало по ходу движения", Template.Name, Template.Width, Template.Length ?? 0, Template.BendLength)
        : Template.Kind == AttachKind.Platform
        ? string.Format(CultureInfo.InvariantCulture, "{0} остановки: {1:0.##} × {2:0.#} м, тротуар и велодорожка огибают\nЩелчок — точка у кромки: начало площадки (в кармане — встанет на стоянку)", Template.Name, Template.Width, Template.Length ?? 0)
        : string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.##} м, {2:0.#} / {3:0.#} / {4:0.#} м\nЩелчок — точка у кромки: начало заезда", Template.Name, Template.Width, Template.TaperIn, Template.Length ?? 0, Template.TaperOut);
}

/// <summary>
/// Свойства элемента, ось которого выбрана: положение оси (внутренняя кромка / центр / внешняя), соседи и ширина.
/// Каждое изменение сразу уходит в чертёж; элемент стоит на месте, переезжает только ось.
/// </summary>
public sealed class ElementPropertiesViewModel : Observable
{
    private readonly IPaletteHost _host;
    private readonly Action<string> _status;
    private StreetElement _element;
    private string _width;

    public ElementPropertiesViewModel(IPaletteHost host, StreetElement element, Action<string> status, IReadOnlyList<LaneArrow>? lanes = null)
    {
        _host = host;
        _status = status;
        _element = element;
        _width = Format(ElementEdits.WidthOf(element));
        var list = lanes ?? Array.Empty<LaneArrow>();
        var bothSides = list.Select(l => l.Side).Distinct().Count() > 1;
        Lanes = list
            .OrderBy(l => l.Side == Side.Right ? 0 : 1)
            .ThenBy(l => l.Bike ? 1 : 0)
            .ThenBy(l => Math.Abs(l.Index))
            .Select(l => new LaneArrowRow(l, bothSides, SetManeuver))
            .ToList();
        AxisSegments = SwitchOption.List(AxisOptions, () => AxisPosition, v => AxisPosition = v);
        CrossAxisSegments = SwitchOption.List(CrossAxisOptions, () => CrossAxisPosition, v => CrossAxisPosition = v);
        NeighborSegments = SwitchOption.List(NeighborChoices, () => NeighborIndex, v => NeighborIndex = v);
        CornerSegments = SwitchOption.List(CornerChoices, () => CornerIndex, v => CornerIndex = v);
    }

    /// <summary>Id элемента на улице.</summary>
    public string Id => _element.Id;

    /// <summary>Переключатель «положение оси»: все варианты видны.</summary>
    public IReadOnlyList<SwitchOption> AxisSegments { get; }

    /// <summary>Переключатель «соседи».</summary>
    public IReadOnlyList<SwitchOption> NeighborSegments { get; }

    /// <summary>Переключатель «углы въезда».</summary>
    public IReadOnlyList<SwitchOption> CornerSegments { get; }

    private static readonly (string, string)[] AxisOptions =
    {
        ("Внутр. кромка", "Ось — по кромке элемента ближе к оси улицы"),
        ("Центр", "Ось — посередине элемента"),
        ("Внешн. кромка", "Ось — по кромке элемента дальше от оси улицы"),
    };

    /// <summary>Переключатель «ось перехода (велопереезда)»: край к началу улицы / центр / край к концу.</summary>
    public IReadOnlyList<SwitchOption> CrossAxisSegments { get; }

    private static readonly (string, string)[] CrossAxisOptions =
    {
        ("Край к началу", "Ось — по краю ближе к началу улицы (против хода её оси)"),
        ("Центр", "Ось — посередине"),
        ("Край к концу", "Ось — по краю ближе к концу улицы"),
    };

    private static readonly (string, string)[] NeighborChoices =
    {
        ("Сдвигать", "Тротуар, велодорожка и др. отъезжают на ширину элемента"),
        ("Занять газон", "Элемент занимает газон, соседи на месте"),
        ("Огибать", "Соседи огибают элемент, отходя ровно до его внешней кромки"),
    };

    private static readonly (string, string)[] CornerChoices =
    {
        ("Закругления", "Кромки въезда сопрягаются с кромкой проезжей части радиусами"),
        ("Срезы", "Кромки въезда сопрягаются срезами"),
    };

    /// <summary>Стрелки: полосы, пересечённые линией, с манёврами (автоматически или вручную).</summary>
    public IReadOnlyList<LaneArrowRow> Lanes { get; }

    public bool IsArrows => _element.Attach == AttachKind.Arrows;

    /// <summary>Стрелки, а полос под линией нет — подсказка.</summary>
    public bool NoLanes => IsArrows && Lanes.Count == 0;

    /// <summary>Ширина задаётся у всех, кроме линии стрелок.</summary>
    public bool HasWidth => !IsArrows;

    private void SetManeuver(Side side, int index, Maneuver? kinds)
    {
        Edit(s => ElementEdits.SetManeuver(s, _element.Id, side, index, kinds), e => e);
        var lane = $"{(side == Side.Left ? "слева" : "справа")}, полоса {index + 1}";
        _status(kinds is { } k
            ? $"{_element.Id}: {lane} — {(k == Maneuver.None ? "без стрелки" : string.Join(", ", Maneuvers.All.Where(m => (k & m) != 0).Select(Maneuvers.Label)))}."
            : $"{_element.Id}: {lane} — снова автоматически.");
    }

    private static readonly string[] AxisPositionNames = { "Внутренняя кромка", "Центр", "Внешняя кромка" };

    private static readonly string[] NeighborNames = { "Сдвигать соседей", "Занимать газон", "Огибать" };

    private static readonly string[] CornerNames = { "Закругления", "Срезы" };

    public IReadOnlyList<string> CornerOptions => CornerNames;

    public IReadOnlyList<string> AxisPositions => AxisPositionNames;

    public IReadOnlyList<string> NeighborOptions => NeighborNames;

    public string Title => string.Format(
        CultureInfo.InvariantCulture,
        "{0} {1} · {2}",
        _element.Attach switch
        {
            AttachKind.ExtraLane => _element.Element.Lanes.FirstOrDefault()?.Usage == LaneUsage.BusDedicated ? "Полоса ОТ" : "Доп. полоса",
            AttachKind.Pocket => "Карман",
            AttachKind.Platform => _element.HostId is { } host ? $"Площадка (к карману {host})" : "Площадка",
            AttachKind.SideRoad => "Боковой проезд",
            AttachKind.Driveway => "Въезд",
            AttachKind.CrossSidewalk => "Поперечный тротуар",
            AttachKind.BikeCrossing => "Велопереезд",
            AttachKind.Arrows => "Стрелки манёвров",
            AttachKind.TramPlatform => "Платформа трамвая",
            _ => Labels.Of(_element.Type),
        },
        _element.Id,
        _element.Side == Side.Left ? "слева" : "справа");

    /// <summary>Присоединённый элемент с выбором соседей (островной платформе соседи не нужны: отгибается всё).</summary>
    public bool IsAttached => _element.IsAttached && !_element.IsIsland;

    /// <summary>Поперечный элемент (въезд): своя ось по центру, вместо «Ось» и «Соседи» — углы и граница.</summary>
    public bool IsCross => _element.IsCross;

    public bool IsLongitudinal => !IsCross;

    /// <summary>Въезд: выбор закруглений / срезов.</summary>
    public bool IsDriveway => _element.Attach == AttachKind.Driveway;

    /// <summary>0 — закругления, 1 — срезы (порядок <see cref="CornerKind"/>).</summary>
    public int CornerIndex
    {
        get => (int)(_element.Cross?.Corners ?? CornerKind.Radius);
        set
        {
            if (value == CornerIndex || value is < 0 or > 1 || !IsDriveway)
            {
                return;
            }

            var corners = (CornerKind)value;
            Edit(s => ElementEdits.SetCorners(s, _element.Id, corners), e => e with { Cross = e.Cross! with { Corners = corners } });
        }
    }

    /// <summary>Переход или велопереезд: разметка через проезжую часть включается и выключается.</summary>
    public bool IsCrossStrip => _element.IsCrossStrip;

    /// <summary>Переход (поперечный тротуар): ещё и зебра через велодорожку.</summary>
    public bool IsCrossSidewalk => _element.Attach == AttachKind.CrossSidewalk;

    public string ZebraLabel => _element.Attach == AttachKind.BikeCrossing ? "Чёрточки через проезжую часть" : "Зебра через проезжую часть";

    /// <summary>Разметка через проезжую часть: зебра перехода или чёрточки велопереезда.</summary>
    public bool Zebra
    {
        get => _element.Cross?.Zebra ?? true;
        set
        {
            if (value == Zebra || !IsCrossStrip)
            {
                return;
            }

            Edit(s => ElementEdits.SetZebra(s, _element.Id, zebra: value), e => e with { Cross = e.Cross! with { Zebra = value } });
            _status($"{_element.Id}: разметка через проезжую часть {(value ? "включена" : "выключена")}.");
        }
    }

    /// <summary>Зебра перехода через велодорожку.</summary>
    public bool ZebraOnBike
    {
        get => _element.Cross?.ZebraOnBike ?? true;
        set
        {
            if (value == ZebraOnBike || !IsCrossSidewalk)
            {
                return;
            }

            Edit(s => ElementEdits.SetZebra(s, _element.Id, onBike: value), e => e with { Cross = e.Cross! with { ZebraOnBike = value } });
            _status($"{_element.Id}: зебра через велодорожку {(value ? "включена" : "выключена")}.");
        }
    }

    /// <summary>Въезд дотягивается до границы; снять — длина остаётся последней, конец оси снова свободен.</summary>
    public bool HasBoundary
    {
        get => _element.Cross?.Boundary is not null;
        set
        {
            if (value || !HasBoundary)
            {
                Raise(nameof(HasBoundary));
                return;
            }

            Edit(s => ElementEdits.ClearBoundary(s, _element.Id), e => e with { Cross = e.Cross! with { Boundary = null } });
            Raise(nameof(HasBoundary));
            _status($"Въезд {_element.Id}: граница снята — длина по оси.");
        }
    }

    /// <summary>0 — внутренняя кромка, 1 — центр, 2 — внешняя (по отношению к оси улицы).</summary>
    public int AxisPosition
    {
        get => _element.Justification == Justification.Center ? 1 : IsOuter(_element.Side, _element.Justification) ? 2 : 0;
        set
        {
            if (value == AxisPosition || value is < 0 or > 2)
            {
                return;
            }

            var justification = ToJustification(_element.Side, value);
            Edit(s => ElementEdits.SetJustification(s, _element.Id, justification), e => ElementEdits.Justified(e, justification));
            _status($"Ось {_element.Id}: {AxisPositionNames[value].ToLowerInvariant()}.");
        }
    }

    /// <summary>
    /// Переход, велопереезд: 0 — ось по краю к началу улицы, 1 — по центру, 2 — по краю к концу. Полоса на месте,
    /// переезжает ось (<see cref="CrossSidewalks.AxisShift"/>).
    /// </summary>
    public int CrossAxisPosition
    {
        get => _element.Justification switch { Justification.Left => 0, Justification.Right => 2, _ => 1 };
        set
        {
            if (value == CrossAxisPosition || value is < 0 or > 2 || !IsCrossStrip)
            {
                return;
            }

            var justification = value switch { 0 => Justification.Left, 2 => Justification.Right, _ => Justification.Center };
            Edit(s => ElementEdits.SetJustification(s, _element.Id, justification), e => ElementEdits.Justified(e, justification));
            _status($"Ось {_element.Id}: {(value == 1 ? "по центру" : value == 0 ? "по краю к началу улицы" : "по краю к концу улицы")}.");
        }
    }

    /// <summary>0 — сдвигать соседей, 1 — занимать газон, 2 — огибать (порядок <see cref="NeighborMode"/>).</summary>
    public int NeighborIndex
    {
        get => (int)_element.Neighbors;
        set
        {
            if (value == NeighborIndex || value is < 0 or > 2 || !IsAttached)
            {
                return;
            }

            var mode = (NeighborMode)value;
            Edit(s => ElementEdits.SetNeighbors(s, _element.Id, mode), e => e with { Neighbors = mode });
        }
    }

    /// <summary>Ширина, м; применяется по Enter или при уходе из поля (<see cref="FieldCommit"/>).</summary>
    public string Width
    {
        get => _width;
        set
        {
            if (!double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || w <= 0 || w > 100)
            {
                _status("Ширина — положительное число, м.");
                Raise(nameof(Width));
                return;
            }

            if (Math.Abs(w - ElementEdits.WidthOf(_element)) <= Tolerance.Eps)
            {
                return;
            }

            try
            {
                var changed = ElementEdits.Resized(_element, w);
                Edit(s => ElementEdits.SetWidth(s, _element.Id, w), _ => changed);
                _width = Format(w);
                Raise(nameof(Width));
            }
            catch (GeometryException ex)
            {
                _status(ex.Message);
                _width = Format(ElementEdits.WidthOf(_element));
                Raise(nameof(Width));
            }
        }
    }

    /// <summary>Положение «внутр. / центр / внешн.» → лево / право по ходу основной оси.</summary>
    public static Justification ToJustification(Side side, int position) => position switch
    {
        1 => Justification.Center,
        2 => side == Side.Left ? Justification.Left : Justification.Right,
        _ => side == Side.Left ? Justification.Right : Justification.Left,
    };

    private static bool IsOuter(Side side, Justification j) => side == Side.Left ? j == Justification.Left : j == Justification.Right;

    private static string Format(double w) => w.ToString("0.###", CultureInfo.InvariantCulture);

    private void Edit(Func<Street, Street> change, Func<StreetElement, StreetElement> local)
    {
        _host.RequestEditElement(_element.Id, change);
        _element = local(_element);
        Raise(nameof(AxisPosition));
        Raise(nameof(NeighborIndex));
        Raise(nameof(CornerIndex));
        foreach (var segment in AxisSegments.Concat(CrossAxisSegments).Concat(NeighborSegments).Concat(CornerSegments))
        {
            segment.Refresh();
        }

        Raise(nameof(Zebra));
        Raise(nameof(ZebraOnBike));
    }
}
