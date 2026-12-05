using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.UI.Mvvm;

namespace DwgStreets.UI.Palette;

/// <summary>Вид поля свойства.</summary>
public enum FieldKind
{
    /// <summary>Число ≥ 0, м (или градусы).</summary>
    Number,

    /// <summary>Пикет: «1+40» или «140».</summary>
    Station,

    /// <summary>Целое ≥ 0.</summary>
    Integer,

    /// <summary>Ширины полос через «;».</summary>
    Lanes,

    /// <summary>Флажок.</summary>
    Flag,

    /// <summary>Выбор из списка.</summary>
    Choice,

    /// <summary>Только чтение.</summary>
    Info,
}

/// <summary>Одно редактируемое поле участка или события.</summary>
public sealed class FieldViewModel : Observable
{
    private string _text;
    private bool _flag;
    private string? _choice;
    private string? _error;

    public FieldViewModel(string key, string label, FieldKind kind, string text = "", bool flag = false, IReadOnlyList<Choice<string>>? choices = null, string? choice = null)
    {
        Key = key;
        Label = label;
        Kind = kind;
        _text = text;
        _flag = flag;
        Choices = choices ?? Array.Empty<Choice<string>>();
        _choice = choice;
        Validate();
    }

    /// <summary>Значение изменилось (после проверки).</summary>
    public event EventHandler? Changed;

    public string Key { get; }

    public string Label { get; }

    public FieldKind Kind { get; }

    public bool IsText => Kind is FieldKind.Number or FieldKind.Station or FieldKind.Integer or FieldKind.Lanes;

    public bool IsFlag => Kind == FieldKind.Flag;

    public bool IsChoice => Kind == FieldKind.Choice;

    public bool IsInfo => Kind == FieldKind.Info;

    public IReadOnlyList<Choice<string>> Choices { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                Validate();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool Flag
    {
        get => _flag;
        set
        {
            if (Set(ref _flag, value))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string? Choice
    {
        get => _choice;
        set
        {
            if (Set(ref _choice, value))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
            {
                Raise(nameof(HasError));
            }
        }
    }

    public bool HasError => Error is not null;

    public double Number => Kind == FieldKind.Station
        ? (StationFormat.TryParse(_text, out var s) ? s : double.NaN)
        : ParseNumber(_text) ?? double.NaN;

    public int Integer => (int)Math.Round(Number);

    public IReadOnlyList<double> Widths => SplitLanes(_text).Select(t => ParseNumber(t) ?? double.NaN).ToList();

    public static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string FormatStation(double station) => StationFormat.Format(station).Replace("ПК ", string.Empty);

    private void Validate()
    {
        Error = Kind switch
        {
            FieldKind.Station => StationFormat.TryParse(_text, out _) ? null : "пикет: 1+40 или 140",
            FieldKind.Number => ParseNumber(_text) is >= 0 ? null : "число ≥ 0",
            FieldKind.Integer => ParseNumber(_text) is { } n && n >= 0 && Math.Abs(n - Math.Round(n)) < 1e-9 ? null : "целое ≥ 0",
            FieldKind.Lanes => SplitLanes(_text) is { Count: > 0 } parts && parts.All(p => ParseNumber(p) is > 0) ? null : "ширины через «;», > 0",
            _ => null,
        };
    }

    private static List<string> SplitLanes(string text) =>
        text.Split(new[] { ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();

    private static double? ParseNumber(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !double.IsNaN(d) && !double.IsInfinity(d)
            ? d
            : null;
}

/// <summary>
/// Участок или событие в списке палитры: поля для правки и обратная сборка модели.
/// Шаблон участка в палитре не меняется (для этого — SF_REGION), остальное — правится.
/// </summary>
public sealed class EventItemViewModel : Observable
{
    private static readonly IReadOnlyList<Choice<string>> Sides = new[]
    {
        new Choice<string>(nameof(Side.Left), "слева"),
        new Choice<string>(nameof(Side.Right), "справа"),
    };

    private static readonly IReadOnlyList<Choice<string>> Ends = new[]
    {
        new Choice<string>(nameof(SideRoadEnd.Lane), "полосой маневрирования"),
        new Choice<string>(nameof(SideRoadEnd.Plain), "сразу (перекрёсток)"),
        new Choice<string>(nameof(SideRoadEnd.Taper), "отгоном"),
    };

    private static readonly IReadOnlyList<Choice<string>> Modes = new[]
    {
        new Choice<string>(nameof(WideningMode.LaneInner), "полоса у оси"),
        new Choice<string>(nameof(WideningMode.LaneOuter), "полоса снаружи"),
        new Choice<string>(nameof(WideningMode.Element), "шире элемент"),
    };

    private readonly object _original;

    private EventItemViewModel(object original, string kind, IEnumerable<FieldViewModel> fields)
    {
        _original = original;
        Kind = kind;
        Fields = fields.ToList();
        foreach (var f in Fields)
        {
            f.Changed += (_, _) =>
            {
                Raise(nameof(Title));
                Raise(nameof(HasErrors));
                Changed?.Invoke(this, EventArgs.Empty);
            };
        }
    }

    /// <summary>Поле изменилось.</summary>
    public event EventHandler? Changed;

    /// <summary>Вид: «Участок», «Уширение…», «Карман»…</summary>
    public string Kind { get; }

    public IReadOnlyList<FieldViewModel> Fields { get; }

    public bool IsRegion => _original is Region;

    public bool HasErrors => Fields.Any(f => f.HasError);

    /// <summary>Строка списка: вид, сторона, пикеты.</summary>
    public string Title
    {
        get
        {
            var side = Field("side") is { } s ? (s.Choice == nameof(Side.Left) ? " · слева" : " · справа") : string.Empty;
            var from = Field("from") ?? Field("station");
            var to = Field("to");
            var where = from is null ? string.Empty
                : " · " + from.Text + (to is null ? string.Empty : " — " + to.Text);
            return Kind + side + where;
        }
    }

    /// <summary>Пикеты начала и конца (для показа на плане); <c>null</c> — поле с ошибкой.</summary>
    public (double From, double To)? Extent
    {
        get
        {
            if (ToModel() is Region r)
            {
                return (r.From, r.To);
            }

            return ToModel() is RoadEvent e ? (e.StartStation, e.EndStation) : null;
        }
    }

    public FieldViewModel? Field(string key) => Fields.FirstOrDefault(f => f.Key == key);

    public static EventItemViewModel From(Region r) => new(r, "Участок «" + r.Template.Name + "»", new[]
    {
        Station("from", "Начало", r.From),
        Station("to", "Конец", r.To),
        Num("in", "Отгон в начале, м", r.TransitionIn),
        Num("out", "Отгон в конце, м", r.TransitionOut),
        new FieldViewModel("template", "Шаблон", FieldKind.Info, r.Template.Name),
    });

    public static EventItemViewModel From(RoadEvent e) => e switch
    {
        Widening w => new(w, "Уширение", new[]
        {
            Station("from", "Начало", w.From),
            Station("to", "Конец", w.To),
            SideField(w.Side),
            new FieldViewModel("mode", "Что", FieldKind.Choice, choices: Modes, choice: w.Mode.ToString()),
            Num("width", "Ширина, м", w.Width),
            new FieldViewModel("element", "Элемент №", FieldKind.Integer, w.ElementIndex.ToString(CultureInfo.InvariantCulture)),
            Num("in", "Отгон в начале, м", w.TransitionIn),
            Num("out", "Отгон в конце, м", w.TransitionOut),
            Num("radius", "Радиус скругления кромки, м", w.Radius),
        }),
        BusPocket p => new(p, "Карман", new[]
        {
            Station("station", "Пикет начала", p.Station),
            SideField(p.Side),
            Num("approach", "Въезд, м", p.Approach),
            Num("platform", "Посадка, м", p.Platform),
            Num("exit", "Выезд, м", p.Exit),
            Num("width", "Ширина кармана, м", p.Width),
            Num("platformWidth", "Ширина площадки, м", p.PlatformWidth),
        }),
        BusStopOnLane s => new(s, "Остановка на полосе", new[]
        {
            Station("station", "Пикет начала", s.Station),
            SideField(s.Side),
            Num("length", "Длина, м", s.Length),
            Num("platformWidth", "Ширина площадки, м", s.PlatformWidth),
        }),
        SideRoad r => new(r, "Боковой проезд", new[]
        {
            Station("from", "Начало", r.From),
            Station("to", "Конец", r.To),
            SideField(r.Side),
            Num("separator", "Разделительная, м", r.SeparatorWidth),
            new FieldViewModel("lanes", "Полосы, м", FieldKind.Lanes, string.Join("; ", r.Lanes.Select(l => FieldViewModel.Format(l.Width)))),
            new FieldViewModel("startEnd", "Начало", FieldKind.Choice, choices: Ends, choice: r.StartEnd.ToString()),
            new FieldViewModel("endEnd", "Конец", FieldKind.Choice, choices: Ends, choice: r.EndEnd.ToString()),
            Num("in", "Отгон в начале, м", r.TransitionIn),
            Num("out", "Отгон в конце, м", r.TransitionOut),
            Num("laneLength", "Полоса маневрирования, м", r.LaneLength),
            Num("laneTaper", "Сужение полосы, м", r.LaneTaper),
            Num("entryAngle", "Угол косого заезда, °", r.EntryAngle),
            Num("entryRadius", "Радиус заезда, м", r.EntryRadius),
            Num("islandRadius", "Радиус торца островка, м", r.IslandRadius),
            Num("bikeGap", "Отступ от велодорожки, м", r.BikeGap),
        }),
        Driveway d => new(d, "Примыкание", new[]
        {
            Station("station", "Пикет оси проезда", d.Station),
            SideField(d.Side),
            Num("width", "Ширина, м", d.Width),
            Num("radius", "Радиус, м", d.Radius),
            Num("angle", "Угол, °", d.Angle),
            Num("extension", "Продление, м", d.Extension),
            new FieldViewModel("through", "Сквозной тротуар", FieldKind.Flag, flag: d.ThroughSidewalk),
            new FieldViewModel("curb", "Борт в створе", FieldKind.Flag, flag: d.Curb),
        }),
        _ => new(e, e.Title, new[] { new FieldViewModel("info", "Тип", FieldKind.Info, e.GetType().Name) }),
    };

    /// <summary>Модель по полям; <c>null</c> — есть ошибки.</summary>
    public object? ToModel()
    {
        if (HasErrors)
        {
            return null;
        }

        double N(string key) => Field(key)!.Number;
        var side = Field("side")?.Choice == nameof(Side.Left) ? Side.Left : Side.Right;
        return _original switch
        {
            Region r => r with { From = N("from"), To = N("to"), TransitionIn = N("in"), TransitionOut = N("out") },
            Widening w => w with
            {
                From = N("from"), To = N("to"), Side = side, Width = N("width"), ElementIndex = Field("element")!.Integer,
                TransitionIn = N("in"), TransitionOut = N("out"), Radius = N("radius"),
                Mode = (WideningMode)Enum.Parse(typeof(WideningMode), Field("mode")!.Choice ?? nameof(WideningMode.LaneOuter)),
            },
            BusPocket p => p with
            {
                Station = N("station"), Side = side, Approach = N("approach"), Platform = N("platform"), Exit = N("exit"),
                Width = N("width"), PlatformWidth = N("platformWidth"),
            },
            BusStopOnLane s => s with { Station = N("station"), Side = side, Length = N("length"), PlatformWidth = N("platformWidth") },
            SideRoad r => r with
            {
                From = N("from"), To = N("to"), Side = side, SeparatorWidth = N("separator"),
                Lanes = Lanes(r.Lanes, Field("lanes")!.Widths), TransitionIn = N("in"), TransitionOut = N("out"),
                StartEnd = (SideRoadEnd)Enum.Parse(typeof(SideRoadEnd), Field("startEnd")!.Choice ?? nameof(SideRoadEnd.Taper)),
                EndEnd = (SideRoadEnd)Enum.Parse(typeof(SideRoadEnd), Field("endEnd")!.Choice ?? nameof(SideRoadEnd.Taper)),
                LaneLength = N("laneLength"), LaneTaper = N("laneTaper"), EntryAngle = N("entryAngle"),
                EntryRadius = N("entryRadius"), IslandRadius = N("islandRadius"), BikeGap = N("bikeGap"),
            },
            Driveway d => d with
            {
                Station = N("station"), Side = side, Width = N("width"), Radius = N("radius"), Angle = N("angle"),
                Extension = N("extension"), ThroughSidewalk = Field("through")!.Flag, Curb = Field("curb")!.Flag,
            },
            _ => _original,
        };
    }

    /// <summary>Новые ширины полос; назначение полос сохраняется по порядку, новые — общие.</summary>
    private static IReadOnlyList<Lane> Lanes(IReadOnlyList<Lane> old, IReadOnlyList<double> widths) =>
        widths.Select((w, i) => i < old.Count ? old[i] with { Width = w } : new Lane(w)).ToList();

    private static FieldViewModel Station(string key, string label, double value) => new(key, label, FieldKind.Station, FieldViewModel.FormatStation(value));

    private static FieldViewModel Num(string key, string label, double value) => new(key, label, FieldKind.Number, FieldViewModel.Format(value));

    private static FieldViewModel SideField(Side side) => new("side", "Сторона", FieldKind.Choice, choices: Sides, choice: side.ToString());
}
